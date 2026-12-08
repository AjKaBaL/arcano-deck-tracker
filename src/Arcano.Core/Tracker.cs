using System.Text.Json;
using Arcano.Core.Analysis;
using Arcano.Core.Cards;
using Arcano.Core.Decks;
using Arcano.Core.Game;
using Arcano.Core.Logs;
using Arcano.Core.Settings;
using Arcano.Core.Tracking;
using Arcano.Core.Updates;

namespace Arcano.Core;

/// <summary>Everything the screens need about the current match, computed on the log thread and never changed after.</summary>
public sealed record MatchSnapshot
{
    public bool InGame { get; init; }
    public int Turn { get; init; }
    public bool MyTurn { get; init; }
    public bool Mulligan { get; init; }
    public string GameType { get; init; } = "";
    public string MyClass { get; init; } = "";
    public string OpponentClass { get; init; } = "";
    public string OpponentName { get; init; } = "";
    public int MyHealth { get; init; }
    public int OpponentHealth { get; init; }
    public int Mana { get; init; }
    public int MaxMana { get; init; }
    public string DeckName { get; init; } = "";
    public int DeckSize { get; init; }
    /// <summary>Cards added to your deck this game that you can't see.</summary>
    public int UnknownAddedToDeck { get; init; }
    public int MyHandCount { get; init; }
    public List<TrackedCard> MyDeck { get; init; } = [];
    public int OpponentDeckSize { get; init; }
    public List<OpponentHandCard> OpponentHand { get; init; } = [];
    public List<PlayedEntry> OpponentPlayed { get; init; } = [];
    public List<SecretView> OpponentSecrets { get; init; } = [];
    public DeckPrediction? OpponentPrediction { get; init; }
    public int OpponentSecretCount { get; init; }
    public DamageReport? Damage { get; init; }
    public List<Suggestion> Suggestions { get; init; } = [];

    public static readonly MatchSnapshot Empty = new();
}

public sealed record NewsItem(DateTimeOffset When, string Source, string Title, List<CardChange> Cards, string Notes, string Url);

/// <summary>Wires the log watcher, card data, decks, stats and the assistant together.</summary>
public sealed class Tracker : IDisposable
{
    public static string DefaultDataDir =>
        Environment.GetEnvironmentVariable("ARCANO_DATA_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Arcano");

    public string DataDir { get; }
    public string SettingsPath => Path.Combine(DataDir, "settings.json");
    public AppSettings Settings { get; }
    public CardDatabase Cards { get; }
    public DeckStore Decks { get; }
    public StatsStore Stats { get; }
    public LogWatcher Logs { get; }
    public List<NewsItem> News { get; private set; } = [];
    public Deck? ActiveDeck { get; private set; }
    public MatchSnapshot Snapshot { get; private set; } = MatchSnapshot.Empty;
    public string? InstallDir { get; private set; }
    public bool LogConfigChanged { get; private set; }

    public event Action<MatchSnapshot>? SnapshotChanged;
    public event Action? NewsChanged;
    public event Action<string>? Status;

    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };
    readonly object _gate = new();
    CancellationTokenSource? _cts;
    readonly List<DecksLogParser.DeckEntry> _pendingDecks = new();
    DecksLogParser.DeckEntry? _selectedEntry;

    public Tracker(string? dataDir = null)
    {
        DataDir = dataDir ?? DefaultDataDir;
        Directory.CreateDirectory(DataDir);
        Settings = AppSettings.Load(SettingsPath);
        Cards = new CardDatabase(Path.Combine(DataDir, "cards"));
        Cards.LoadCache(Settings.CardLanguage);
        Decks = new DeckStore(Path.Combine(DataDir, "decks.json"));
        Stats = new StatsStore(Path.Combine(DataDir, "games.json"));
        LoadNews();
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Arcano-Deck-Tracker/1.0");

        Logs = new LogWatcher(() => InstallDir ??= HearthstonePaths.FindInstallDir(Settings.HearthstoneDir));
        Logs.Power.Updated += _ => Recompute();
        Logs.Power.GameEnded += OnGameEnded;
        Logs.Power.GameStarted += _ => Status?.Invoke("Partida começou");
        Logs.Decks.DeckSeen += e =>
        {
            if (!Settings.AutoImportDecks) return;
            if (Cards.Count > 0) Decks.ImportFromGame([e], Cards);
            else lock (_pendingDecks) _pendingDecks.Add(e);   // card data not downloaded yet
        };
        Logs.Decks.GameDeckSelected += e =>
        {
            _selectedEntry = e;
            ActiveDeck = Decks.FindByHearthstoneId(e.Id) ?? (Cards.Count > 0 ? Decks.AddOrUpdate(Deck.FromCode(e.Code, e.Name, Cards, e.Id)) : null);
        };
    }

    public void SaveSettings() { Settings.Save(SettingsPath); Recompute(); }

    public void Start()
    {
        try { LogConfigChanged = HearthstonePaths.EnsureLogConfig(); } catch { }
        InstallDir = HearthstonePaths.FindInstallDir(Settings.HearthstoneDir);
        Logs.Start();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                await CheckUpdatesAsync(false, ct);
                try { await Task.Delay(TimeSpan.FromHours(Math.Max(1, Settings.UpdateCheckHours)), ct); } catch { }
            }
        }, ct);
    }

    /// <summary>Lets the user pick a deck by hand when the game didn't report one (e.g. the tracker started mid-game).</summary>
    public void SetActiveDeck(Deck? deck) { ActiveDeck = deck; Recompute(); }

    public async Task CheckUpdatesAsync(bool force, CancellationToken ct = default)
    {
        if (Cards.Count == 0 || Settings.AutoUpdateCards || force)
        {
            try
            {
                Status?.Invoke("Verificando dados de cartas…");
                var r = await Cards.UpdateAsync(_http, Settings.CardLanguage, force && Cards.Count == 0, ct);
                if (r.Downloaded)
                {
                    CardEffects.ClearCache();
                    List<DecksLogParser.DeckEntry> pending;
                    lock (_pendingDecks) { pending = _pendingDecks.ToList(); _pendingDecks.Clear(); }
                    if (pending.Count > 0) Decks.ImportFromGame(pending, Cards);
                    if (ActiveDeck == null && _selectedEntry is { } sel)
                        ActiveDeck = Decks.FindByHearthstoneId(sel.Id) ?? Decks.AddOrUpdate(Deck.FromCode(sel.Code, sel.Name, Cards, sel.Id));
                    if (r.Changes.Count > 0)
                        AddNews(new NewsItem(DateTimeOffset.Now, "Cartas", $"Atualização de cartas ({r.Changes.Count} mudanças)", r.Changes, "", ""));
                    Status?.Invoke($"Cartas atualizadas: {Cards.Count} cartas");
                }
                else Status?.Invoke("Cartas em dia");
            }
            catch (Exception ex) { Status?.Invoke("Sem conexão para atualizar cartas: " + ex.Message); }
        }
        if (Settings.WatchOriginalTracker)
        {
            try
            {
                var installed = UpstreamWatcher.InstalledVersion();
                var releases = await UpstreamWatcher.RecentReleasesAsync(_http, 5, ct);
                var latest = releases.OrderByDescending(r => Version.TryParse(r.Version, out var v) ? v : new Version(0, 0)).FirstOrDefault();
                if (latest != null && latest.Version != Settings.LastSeenTrackerRelease)
                {
                    if (Settings.LastSeenTrackerRelease != null)
                        AddNews(new NewsItem(latest.Published, "Tracker original", $"Hearthstone Deck Tracker {latest.Version}", [], latest.Notes, latest.Url));
                    Settings.LastSeenTrackerRelease = latest.Version;
                    Settings.Save(SettingsPath);
                }
                if (installed != null && installed != Settings.LastSeenTrackerVersion)
                {
                    if (Settings.LastSeenTrackerVersion != null)
                        AddNews(new NewsItem(DateTimeOffset.Now, "Tracker original", $"O HDT instalado atualizou para {installed}", [],
                            "As cartas novas e mudanças de balanceamento já chegam aqui pelos dados de cartas.", ""));
                    Settings.LastSeenTrackerVersion = installed;
                    Settings.Save(SettingsPath);
                }
            }
            catch { /* offline or rate limited: try later */ }
        }
        Recompute();
    }

    void AddNews(NewsItem item)
    {
        lock (_gate)
        {
            News.Insert(0, item);
            if (News.Count > 50) News.RemoveRange(50, News.Count - 50);
            File.WriteAllText(Path.Combine(DataDir, "news.json"), JsonSerializer.Serialize(News));
        }
        NewsChanged?.Invoke();
    }

    void LoadNews()
    {
        var p = Path.Combine(DataDir, "news.json");
        try { if (File.Exists(p)) News = JsonSerializer.Deserialize<List<NewsItem>>(File.ReadAllText(p)) ?? []; } catch { News = []; }
    }

    void OnGameEnded(GameState g)
    {
        if (Logs.CatchingUp || !Settings.RecordGames || !g.IsSupported || g.LocalPlayerId == 0) return;
        var me = g.Me.PlayerEntity;
        var result = me?.GetStr("PLAYSTATE") switch
        {
            "WON" => GameResult.Win, "LOST" or "CONCEDED" => GameResult.Loss, "TIED" => GameResult.Tie, _ => GameResult.Unknown,
        };
        Stats.Add(new GameRecord
        {
            Start = g.StartedAt, End = DateTimeOffset.Now,
            DeckName = ActiveDeck?.Name ?? "", DeckId = ActiveDeck?.HearthstoneId ?? 0,
            MyClass = g.Me.HeroClass(Cards), OpponentClass = g.Opponent.HeroClass(Cards), OpponentName = g.Opponent.Name,
            Result = result, Turns = g.PlayerTurn, GameType = g.GameType, Format = g.FormatType,
            WentFirst = me?.GetInt("FIRST_PLAYER") == 1,
            OpponentCards = DeckTracking.OpponentPlayed(g, Cards).Select(p => p.Card.Id).Distinct().ToList(),
            OpponentDeck = OpponentDecks.Seen(g, Cards),
        });
    }

    /// <summary>Rebuilds the snapshot from the live game (runs on the log thread).</summary>
    public void Recompute()
    {
        var g = Logs.Power.Game;
        MatchSnapshot snap;
        lock (_gate)
        {
            try { snap = Build(g); }
            catch (Exception ex) { Status?.Invoke("Erro ao analisar a partida: " + ex.Message); return; }
            Snapshot = snap;
        }
        SnapshotChanged?.Invoke(snap);
    }

    MatchSnapshot Build(GameState? g)
    {
        if (g == null || !g.IsSupported || g.LocalPlayerId == 0 || Cards.Count == 0) return MatchSnapshot.Empty;
        if (g.IsOver) return MatchSnapshot.Empty with { GameType = g.GameType };
        var s = Settings;
        DamageReport? dmg = s.DamagePrediction || s.PlaySuggestions || s.ShowOpponentThreat ? DamageCalculator.Compute(g, Cards) : null;
        var sugg = s.PlaySuggestions ? PlayAdvisor.Advise(g, Cards, s.DamagePrediction ? dmg : dmg == null ? null : dmg with { Guaranteed = 0, Potential = 0 }) : [];
        if (!s.MulliganAdvice) sugg = sugg.Where(x => x.Kind != SuggestionKind.Mulligan).ToList();
        if (!s.ShowOpponentThreat) sugg = sugg.Where(x => x.Kind != SuggestionKind.Danger).ToList();
        var (deck, size) = DeckTracking.MyDeck(g, ActiveDeck, Cards);
        var me = g.Me; var opp = g.Opponent;
        return new MatchSnapshot
        {
            InGame = true,
            Turn = g.PlayerTurn,
            MyTurn = me.IsCurrentPlayer,
            Mulligan = g.IsMulligan,
            GameType = g.GameType,
            MyClass = me.HeroClass(Cards),
            OpponentClass = opp.HeroClass(Cards),
            OpponentName = opp.Name,
            MyHealth = me.EffectiveHealth,
            OpponentHealth = opp.EffectiveHealth,
            Mana = me.AvailableMana,
            MaxMana = me.MaxMana,
            DeckName = ActiveDeck?.Name ?? "",
            DeckSize = size,
            UnknownAddedToDeck = DeckTracking.UnknownAddedToDeck(g),
            MyHandCount = me.Hand.Count,
            MyDeck = deck,
            OpponentDeckSize = opp.Deck.Count,
            OpponentHand = DeckTracking.OpponentHand(g, Cards),
            OpponentPlayed = DeckTracking.OpponentPlayed(g, Cards),
            OpponentSecrets = DeckTracking.Secrets(g, Cards),
            OpponentPrediction = s.PredictOpponentDeck ? DeckPredictor.Predict(g, Cards, Stats.Games.ToList()) : null,
            OpponentSecretCount = opp.Secrets.Count,
            Damage = s.DamagePrediction || s.ShowOpponentThreat ? dmg : null,
            Suggestions = sugg,
        };
    }

    public void Dispose() { _cts?.Cancel(); Logs.Dispose(); _http.Dispose(); }
}
