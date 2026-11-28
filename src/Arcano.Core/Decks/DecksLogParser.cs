using System.Text.RegularExpressions;

namespace Arcano.Core.Decks;

/// <summary>
/// Reads Decks.log: the game lists every deck when the collection opens ("Deck Contents Received"), after an edit
/// ("Finished Editing Deck") and when a match is searched ("Finding Game With Deck").
/// </summary>
public sealed partial class DecksLogParser
{
    public sealed record DeckEntry(string Name, long Id, string Code);

    enum Mode { None, Contents, Edited, Finding }
    Mode _mode;
    string? _name;
    long _id;

    public event Action<DeckEntry>? DeckSeen;
    /// <summary>The deck the player queued with.</summary>
    public event Action<DeckEntry>? GameDeckSelected;

    [GeneratedRegex(@"^[A-Z] [\d:.]+ (.*)$")] private static partial Regex LineRx();

    public void Feed(string line)
    {
        var m = LineRx().Match(line);
        var body = m.Success ? m.Groups[1].Value.Trim() : line.Trim();
        if (body.StartsWith("Deck Contents Received")) { _mode = Mode.Contents; return; }
        if (body.StartsWith("Finished Editing Deck")) { _mode = Mode.Edited; return; }
        if (body.StartsWith("Finding Game With Deck")) { _mode = Mode.Finding; return; }
        if (_mode == Mode.None) return;
        if (body.StartsWith("### ")) { _name = body[4..].Trim(); _id = 0; return; }
        if (body.StartsWith("# Deck ID:")) { long.TryParse(body[10..].Trim(), out _id); return; }
        if (body.StartsWith("AAE") && _name != null)
        {
            var e = new DeckEntry(_name, _id, body);
            DeckSeen?.Invoke(e);
            if (_mode == Mode.Finding) { GameDeckSelected?.Invoke(e); _mode = Mode.None; }
            _name = null;
            return;
        }
        if (body.Length > 0 && !body.StartsWith('#')) _mode = Mode.None;
    }
}
