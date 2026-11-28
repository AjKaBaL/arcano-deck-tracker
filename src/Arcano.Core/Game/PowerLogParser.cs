using System.Text.RegularExpressions;

namespace Arcano.Core.Game;

/// <summary>
/// Turns Power.log lines into a <see cref="GameState"/>. Only the "GameState." lines are read: they are the server's
/// updates in arrival order (the "PowerTaskList." lines repeat them for the animations).
/// </summary>
public sealed partial class PowerLogParser
{
    public GameState? Game { get; private set; }

    public event Action<GameState>? GameStarted;
    public event Action<GameState>? GameEnded;
    /// <summary>Fired after a batch of changes (callers should throttle UI work).</summary>
    public event Action<GameState>? Updated;

    Entity? _current;              // entity whose "tag=X value=Y" lines follow
    readonly Stack<int> _blocks = new();
    bool _localLocked;
    bool _endReported;
    GameOption? _lastOption;
    int _pendingChanges;

    [GeneratedRegex(@"^[A-Z] [\d:.]+ GameState\.(\w+)\(\) - (.*)$")] private static partial Regex LineRx();
    [GeneratedRegex(@"^GameEntity EntityID=(\d+)")] private static partial Regex GameEntityRx();
    [GeneratedRegex(@"^Player EntityID=(\d+) PlayerID=(\d+)")] private static partial Regex PlayerRx();
    [GeneratedRegex(@"^FULL_ENTITY - Creating ID=(\d+) CardID=(\S*)")] private static partial Regex FullCreateRx();
    [GeneratedRegex(@"^FULL_ENTITY - Updating (.+) CardID=(\S*)$")] private static partial Regex FullUpdateRx();
    [GeneratedRegex(@"^SHOW_ENTITY - Updating Entity=(.+) CardID=(\S*)$")] private static partial Regex ShowRx();
    [GeneratedRegex(@"^CHANGE_ENTITY - Updating Entity=(.+) CardID=(\S*)$")] private static partial Regex ChangeRx();
    [GeneratedRegex(@"^HIDE_ENTITY - Entity=(.+) tag=(\S+) value=(\S+)")] private static partial Regex HideRx();
    [GeneratedRegex(@"^TAG_CHANGE Entity=(.+) tag=(\S+) value=(\S+)")] private static partial Regex TagChangeRx();
    [GeneratedRegex(@"^tag=(\S+) value=(\S*)")] private static partial Regex TagRx();
    [GeneratedRegex(@"^BLOCK_START BlockType=(\S+) Entity=(.+?) EffectCardId=")] private static partial Regex BlockRx();
    [GeneratedRegex(@"\bid=(\d+)")] private static partial Regex IdInBracketRx();
    [GeneratedRegex(@" Target=(.+?) SubOption=")] private static partial Regex BlockTargetRx();
    [GeneratedRegex(@"\bcardId=(\S*)")] private static partial Regex CardIdInBracketRx();
    [GeneratedRegex(@"^PlayerID=(\d+), PlayerName=(.+)$")] private static partial Regex PlayerNameRx();
    [GeneratedRegex(@"^id=(\d+)")] private static partial Regex OptionsIdRx();
    [GeneratedRegex(@"^option (\d+) type=(\S+) mainEntity=(.*?) error=(\S+)")] private static partial Regex OptionRx();
    [GeneratedRegex(@"^target (\d+) entity=(.*?) error=(\S+)")] private static partial Regex TargetRx();

    public void Feed(string line)
    {
        var m = LineRx().Match(line);
        if (!m.Success) return;
        var method = m.Groups[1].Value;
        var body = m.Groups[2].Value.Trim();
        switch (method)
        {
            case "DebugPrintPower": Power(body); break;
            case "DebugPrintGame": GameInfo(body); break;
            case "DebugPrintOptions": Options(body); break;
        }
    }

    /// <summary>Call when a read batch ends so listeners see the final state of the batch.</summary>
    public void FlushUpdate()
    {
        if (_pendingChanges == 0 || Game == null) return;
        _pendingChanges = 0;
        Updated?.Invoke(Game);
    }

    void Touch() { if (Game != null) { Game.Version++; _pendingChanges++; } }

    void Power(string body)
    {
        if (body == "CREATE_GAME")
        {
            if (Game != null && !_endReported && !Game.IsOver) { /* abandoned game (reconnect/restart) */ }
            Game = new GameState();
            _current = null; _blocks.Clear(); _localLocked = false; _endReported = false; _lastOption = null;
            Touch();
            return;
        }
        var g = Game;
        if (g == null) return;

        Match m;
        if ((m = TagRx().Match(body)).Success)
        {
            if (_current != null) SetTag(_current, m.Groups[1].Value, m.Groups[2].Value);
            return;
        }
        _current = null;
        Touch();

        if ((m = TagChangeRx().Match(body)).Success)
        {
            var e = Resolve(m.Groups[1].Value.Trim());
            if (e != null) SetTag(e, m.Groups[2].Value, m.Groups[3].Value);
            return;
        }
        if ((m = FullCreateRx().Match(body)).Success)
        {
            var e = GetOrAdd(int.Parse(m.Groups[1].Value));
            SetCard(e, m.Groups[2].Value);
            _current = e;
            return;
        }
        if ((m = ShowRx().Match(body)).Success || (m = FullUpdateRx().Match(body)).Success || (m = ChangeRx().Match(body)).Success)
        {
            var e = Resolve(m.Groups[1].Value.Trim());
            if (e != null) { SetCard(e, m.Groups[2].Value); _current = e; }
            return;
        }
        if ((m = HideRx().Match(body)).Success)
        {
            var e = Resolve(m.Groups[1].Value.Trim());
            if (e != null)
            {
                if (m.Groups[2].Value == "ZONE" && m.Groups[3].Value == "DECK" && e.InHand && g.IsMulligan) e.Mulliganed = true;
                SetTag(e, m.Groups[2].Value, m.Groups[3].Value);
                if (!string.IsNullOrEmpty(e.CardId)) e.LastKnownCardId = e.CardId;
                e.CardId = "";
            }
            return;
        }
        if ((m = GameEntityRx().Match(body)).Success)
        {
            g.GameEntityId = int.Parse(m.Groups[1].Value);
            _current = GetOrAdd(g.GameEntityId);
            return;
        }
        if ((m = PlayerRx().Match(body)).Success)
        {
            var id = int.Parse(m.Groups[1].Value);
            g.PlayerEntityByPlayerId[int.Parse(m.Groups[2].Value)] = id;
            _current = GetOrAdd(id);
            return;
        }
        if ((m = BlockRx().Match(body)).Success)
        {
            var e = Resolve(m.Groups[2].Value.Trim());
            _blocks.Push(e?.Id ?? 0);
            if (m.Groups[1].Value == "PLAY" && e != null)
                g.Plays.Add(new PlayedCard(g.Turn, e.Id, e.Controller));
            var tm = BlockTargetRx().Match(body);
            var target = tm.Success && tm.Groups[1].Value.Trim() != "0" ? Resolve(tm.Groups[1].Value.Trim()) : null;
            g.SecretInfo.BlockStarted(g, m.Groups[1].Value, e, target);
            return;
        }
        if (body.StartsWith("BLOCK_END"))
        {
            if (_blocks.Count > 0) _blocks.Pop();
            g.SecretInfo.BlockEnded(g);
            return;
        }
    }

    void GameInfo(string body)
    {
        var g = Game;
        if (g == null) return;
        if (body.StartsWith("GameType=")) g.GameType = body[9..].Trim();
        else if (body.StartsWith("FormatType=")) g.FormatType = body[11..].Trim();
        else
        {
            var m = PlayerNameRx().Match(body);
            if (m.Success) g.PlayerNames[int.Parse(m.Groups[1].Value)] = m.Groups[2].Value.Trim();
            // In ranked the opponent's name is hidden: the named player is us.
            if (!_localLocked && g.PlayerNames.Count == 2)
            {
                var unknown = g.PlayerNames.Where(p => p.Value.StartsWith("UNKNOWN", StringComparison.Ordinal)).ToList();
                if (unknown.Count == 1) { g.LocalPlayerId = 3 - unknown[0].Key; _localLocked = true; }
            }
        }
    }

    void Options(string body)
    {
        var g = Game;
        if (g == null) return;
        Match m;
        if ((m = OptionsIdRx().Match(body)).Success)
        {
            g.Options.Clear();
            g.OptionsVersion = g.Version;
            _lastOption = null;
            return;
        }
        if ((m = OptionRx().Match(body)).Success)
        {
            var id = IdOf(m.Groups[3].Value);
            _lastOption = new GameOption(int.Parse(m.Groups[1].Value), m.Groups[2].Value, id, m.Groups[4].Value, new());
            // Only the local player gets a list of moves: a card in hand listed here is ours.
            if (m.Groups[3].Value.Contains("zone=HAND") && PlayerOf(m.Groups[3].Value) is int owner and > 0 && g.LocalPlayerId != owner)
            {
                g.LocalPlayerId = owner;
                _localLocked = true;
            }
            g.Options.Add(_lastOption);
            return;
        }
        if ((m = TargetRx().Match(body)).Success && _lastOption != null)
            _lastOption.Targets.Add((IdOf(m.Groups[2].Value), m.Groups[3].Value));
    }

    [GeneratedRegex(@"\bplayer=(\d+)")] private static partial Regex PlayerInBracketRx();
    static int PlayerOf(string s) { var m = PlayerInBracketRx().Match(s); return m.Success ? int.Parse(m.Groups[1].Value) : 0; }

    static int IdOf(string s)
    {
        var m = IdInBracketRx().Match(s);
        return m.Success ? int.Parse(m.Groups[1].Value) : int.TryParse(s, out var n) ? n : 0;
    }

    Entity GetOrAdd(int id)
    {
        var g = Game!;
        if (!g.Entities.TryGetValue(id, out var e)) g.Entities[id] = e = new Entity(id);
        return e;
    }

    Entity? Resolve(string s)
    {
        var g = Game!;
        if (int.TryParse(s, out var id)) return GetOrAdd(id);
        if (s == "GameEntity") return GetOrAdd(g.GameEntityId);
        if (s.StartsWith('['))
        {
            var m = IdInBracketRx().Match(s);
            if (!m.Success) return null;
            var e = GetOrAdd(int.Parse(m.Groups[1].Value));
            var c = CardIdInBracketRx().Match(s);
            if (c.Success && c.Groups[1].Value.Length > 0 && string.IsNullOrEmpty(e.CardId)) SetCard(e, c.Groups[1].Value.TrimEnd(']'));
            return e;
        }
        // Player by name.
        foreach (var (pid, name) in g.PlayerNames)
            if (name == s && g.PlayerNames.Count(p => p.Value == s) == 1 && g.PlayerEntityByPlayerId.TryGetValue(pid, out var pe))
                return GetOrAdd(pe);
        return null;
    }

    void SetCard(Entity e, string cardId)
    {
        if (string.IsNullOrEmpty(cardId)) return;
        e.CardId = cardId;
        e.LastKnownCardId = cardId;
    }

    void SetTag(Entity e, string tag, string value)
    {
        var g = Game!;
        if (tag == "ZONE" && value == "GRAVEYARD" && e.InPlay && e.IsMinion && e.Controller == g.OpponentPlayerId && g.OpponentPlayerId != 0)
            g.SecretInfo.MinionDied();
        e.SetTag(tag, value, g.Turn);

        // Our own hand is revealed to us from the start; the opponent's is not.
        if (!_localLocked && tag is "ZONE" or "CONTROLLER" && e.InHand && !string.IsNullOrEmpty(e.CardId) && e.Controller != 0
            && !e.CardId.Contains("COIN") && g.Turn <= 1)
        {
            g.LocalPlayerId = e.Controller;
            _localLocked = true;
        }
        if (tag == "STATE" && value == "COMPLETE" && e.Id == g.GameEntityId && !_endReported)
        {
            _endReported = true;
            FlushUpdate();
            GameEnded?.Invoke(g);
        }
        if (tag == "STEP" && value == "BEGIN_MULLIGAN" && e.Id == g.GameEntityId) GameStarted?.Invoke(g);
    }
}
