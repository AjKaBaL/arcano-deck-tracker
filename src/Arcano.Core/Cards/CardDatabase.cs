using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Arcano.Core.Cards;

/// <summary>
/// Card definitions from HearthstoneJSON (the community export of the game's own card data, refreshed on every
/// patch). Cached on disk; <see cref="UpdateAsync"/> downloads a new copy when the server has one and returns
/// what changed (new cards, buffs, nerfs, text changes), so the app follows the game without a new release.
/// </summary>
public sealed class CardDatabase
{
    public const string ApiBase = "https://api.hearthstonejson.com/v1/latest/";
    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    readonly string _dir;
    Dictionary<string, CardInfo> _byId = new(StringComparer.Ordinal);
    Dictionary<int, CardInfo> _byDbf = new();

    public CardDatabase(string cacheDir) { _dir = cacheDir; Directory.CreateDirectory(_dir); }

    public int Count => _byId.Count;
    public string Language { get; private set; } = "ptBR";
    public DateTimeOffset? LastUpdated { get; private set; }
    public string? Version { get; private set; }
    public IEnumerable<CardInfo> All => _byId.Values;

    public event Action? Changed;

    public CardInfo? Get(string? id) => id != null && _byId.TryGetValue(id, out var c) ? c : null;
    public CardInfo? GetByDbf(int dbf) => _byDbf.TryGetValue(dbf, out var c) ? c : null;

    string CachePath => Path.Combine(_dir, $"cards.{Language}.json");
    string MetaPath => Path.Combine(_dir, $"cards.{Language}.meta.json");

    /// <summary>Loads the cached copy. Returns false when there is none yet.</summary>
    public bool LoadCache(string language = "ptBR")
    {
        Language = language;
        if (!File.Exists(CachePath)) return false;
        var cards = JsonSerializer.Deserialize<List<CardInfo>>(File.ReadAllText(CachePath), Json) ?? [];
        SetCards(cards);
        if (File.Exists(MetaPath))
        {
            var meta = JsonSerializer.Deserialize<CacheMeta>(File.ReadAllText(MetaPath), Json);
            Version = meta?.Version; LastUpdated = meta?.Updated;
        }
        return true;
    }

    /// <summary>Replaces the cards (used by tests and by the loader).</summary>
    public void SetCards(IEnumerable<CardInfo> cards)
    {
        _byId = new(StringComparer.Ordinal);
        _byDbf = new();
        foreach (var c in cards) { _byId[c.Id] = c; if (c.DbfId != 0) _byDbf[c.DbfId] = c; }
        Changed?.Invoke();
    }

    /// <summary>
    /// Asks HearthstoneJSON whether its data changed (by ETag/Last-Modified) and, if so, downloads it, compares it
    /// with the cached copy and saves it. Returns the changes, empty when nothing changed.
    /// </summary>
    public async Task<UpdateResult> UpdateAsync(HttpClient http, string? language = null, bool force = false, CancellationToken ct = default)
    {
        if (language != null && language != Language) { Language = language; force = true; LoadCache(language); }
        var meta = File.Exists(MetaPath) ? JsonSerializer.Deserialize<CacheMeta>(File.ReadAllText(MetaPath), Json) : null;

        var enUrl = ApiBase + "enUS/cards.json";
        using var req = new HttpRequestMessage(HttpMethod.Get, enUrl);
        if (!force && meta?.ETag != null && Count > 0) req.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(meta.ETag));
        using var resp = await http.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotModified)
        {
            LastUpdated = DateTimeOffset.Now;
            return new UpdateResult(false, Version, []);
        }
        resp.EnsureSuccessStatusCode();
        var etag = resp.Headers.ETag?.Tag;
        var lastMod = resp.Content.Headers.LastModified;
        var en = JsonSerializer.Deserialize<List<RawCard>>(await resp.Content.ReadAsStringAsync(ct), Json) ?? [];

        Dictionary<string, RawCard>? loc = null;
        if (Language != "enUS")
        {
            var locJson = await http.GetStringAsync(ApiBase + Language + "/cards.json", ct);
            loc = (JsonSerializer.Deserialize<List<RawCard>>(locJson, Json) ?? []).ToDictionary(c => c.Id, StringComparer.Ordinal);
        }

        var cards = en.Where(c => !string.IsNullOrEmpty(c.Id)).Select(e =>
        {
            RawCard? l = null; loc?.TryGetValue(e.Id, out l);
            return new CardInfo
            {
                Id = e.Id, DbfId = e.DbfId,
                Name = l?.Name ?? e.Name ?? e.Id, NameEn = e.Name ?? e.Id,
                Text = l?.Text ?? e.Text ?? "", TextEn = e.Text ?? "",
                Type = e.Type ?? "", CardClass = e.CardClass ?? "NEUTRAL", Rarity = e.Rarity ?? "", Set = e.Set ?? "",
                Cost = e.Cost ?? 0, Attack = e.Attack, Health = e.Health, Durability = e.Durability, Armor = e.Armor,
                Collectible = e.Collectible ?? false, Mechanics = e.Mechanics ?? [], Races = e.Races ?? (e.Race != null ? [e.Race] : []),
                SpellSchool = e.SpellSchool ?? "",
            };
        }).ToList();

        var changes = Count > 0 ? Diff(_byId, cards) : [];
        var version = lastMod?.ToString("yyyy-MM-dd HH:mm") ?? DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        File.WriteAllText(CachePath, JsonSerializer.Serialize(cards, Json));
        File.WriteAllText(MetaPath, JsonSerializer.Serialize(new CacheMeta(etag, version, DateTimeOffset.Now), Json));
        Version = version; LastUpdated = DateTimeOffset.Now;
        SetCards(cards);
        return new UpdateResult(true, version, changes);
    }

    /// <summary>Compares collectible cards of two versions.</summary>
    public static List<CardChange> Diff(IReadOnlyDictionary<string, CardInfo> old, IEnumerable<CardInfo> fresh)
    {
        var list = new List<CardChange>();
        var freshList = fresh as IList<CardInfo> ?? fresh.ToList();
        var seen = new HashSet<string>(freshList.Select(f => f.Id));
        foreach (var n in freshList)
        {
            if (!n.Collectible) continue;
            if (!old.TryGetValue(n.Id, out var o)) { list.Add(new(n.Id, n.Name, CardChangeKind.Added, Describe(n))); continue; }
            var parts = new List<string>();
            int score = 0;
            void Cmp(string label, int? a, int? b, bool higherIsBetter)
            {
                if (a == b) return;
                parts.Add($"{label} {a?.ToString() ?? "-"} → {b?.ToString() ?? "-"}");
                if (a.HasValue && b.HasValue) score += (b > a) == higherIsBetter ? 1 : -1;
            }
            Cmp("Custo", o.Cost, n.Cost, false);
            Cmp("Ataque", o.Attack, n.Attack, true);
            Cmp("Vida", o.Health, n.Health, true);
            Cmp("Durabilidade", o.Durability, n.Durability, true);
            if (CardText.Clean(o.TextEn) != CardText.Clean(n.TextEn)) parts.Add("Texto alterado: " + n.PlainText);
            if (parts.Count == 0) continue;
            var kind = score > 0 ? CardChangeKind.Buffed : score < 0 ? CardChangeKind.Nerfed : CardChangeKind.Changed;
            list.Add(new(n.Id, n.Name, kind, string.Join("; ", parts)));
        }
        foreach (var o in old.Values)
            if (o.Collectible && !seen.Contains(o.Id))
                list.Add(new(o.Id, o.Name, CardChangeKind.Removed, "Saiu dos dados do jogo"));
        return list;
    }

    static string Describe(CardInfo c)
    {
        var stats = c.Type switch
        {
            "MINION" => $" {c.Attack}/{c.Health}",
            "WEAPON" => $" {c.Attack}/{c.Durability}",
            _ => "",
        };
        return $"{c.Cost} mana{stats} · {c.PlainText}";
    }

    public sealed record UpdateResult(bool Downloaded, string? Version, List<CardChange> Changes);
    sealed record CacheMeta(string? ETag, string? Version, DateTimeOffset Updated);

    sealed class RawCard
    {
        public string Id { get; set; } = "";
        public int DbfId { get; set; }
        public string? Name { get; set; }
        public string? Text { get; set; }
        public string? Type { get; set; }
        public string? CardClass { get; set; }
        public string? Rarity { get; set; }
        public string? Set { get; set; }
        public int? Cost { get; set; }
        public int? Attack { get; set; }
        public int? Health { get; set; }
        public int? Durability { get; set; }
        public int? Armor { get; set; }
        public bool? Collectible { get; set; }
        public string[]? Mechanics { get; set; }
        public string[]? Races { get; set; }
        public string? Race { get; set; }
        public string? SpellSchool { get; set; }
    }
}
