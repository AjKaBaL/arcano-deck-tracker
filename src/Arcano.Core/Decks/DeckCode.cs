namespace Arcano.Core.Decks;

public enum DeckFormat { Unknown = 0, Wild = 1, Standard = 2, Classic = 3, Twist = 4 }

/// <summary>Reads and writes Hearthstone deck codes (base64 of unsigned varints, the public "deckstring" format).</summary>
public static class DeckCode
{
    public sealed record Entry(int DbfId, int Count);
    public sealed record Decoded(DeckFormat Format, List<int> Heroes, List<Entry> Cards, List<(int DbfId, int Count, int Owner)> Sideboard);

    public static Decoded Decode(string code)
    {
        code = ExtractCode(code) ?? throw new FormatException("Nenhum código de deck encontrado.");
        var bytes = Convert.FromBase64String(code);
        int pos = 0;
        int Read()
        {
            int result = 0, shift = 0;
            while (true)
            {
                if (pos >= bytes.Length) throw new FormatException("Código de deck incompleto.");
                byte b = bytes[pos++];
                result |= (b & 0x7f) << shift;
                if ((b & 0x80) == 0) return result;
                shift += 7;
            }
        }
        if (Read() != 0) throw new FormatException("Código de deck inválido.");
        Read(); // version
        var format = (DeckFormat)Read();
        var heroes = new List<int>();
        for (int n = Read(); n > 0; n--) heroes.Add(Read());
        var cards = new List<Entry>();
        for (int n = Read(); n > 0; n--) cards.Add(new(Read(), 1));
        for (int n = Read(); n > 0; n--) cards.Add(new(Read(), 2));
        for (int n = Read(); n > 0; n--) { var id = Read(); cards.Add(new(id, Read())); }
        var side = new List<(int, int, int)>();
        if (pos < bytes.Length && Read() == 1)
        {
            for (int n = Read(); n > 0; n--) side.Add((Read(), 1, Read()));
            for (int n = Read(); n > 0; n--) side.Add((Read(), 2, Read()));
            for (int n = Read(); n > 0; n--) { var id = Read(); var c = Read(); side.Add((id, c, Read())); }
        }
        return new(format, heroes, cards, side);
    }

    public static string Encode(DeckFormat format, int heroDbf, IReadOnlyDictionary<int, int> cards)
    {
        var o = new List<byte>();
        void W(int v) { do { byte b = (byte)(v & 0x7f); v >>= 7; if (v != 0) b |= 0x80; o.Add(b); } while (v != 0); }
        W(0); W(1); W((int)format); W(1); W(heroDbf);
        var ones = cards.Where(c => c.Value == 1).Select(c => c.Key).OrderBy(x => x).ToList();
        var twos = cards.Where(c => c.Value == 2).Select(c => c.Key).OrderBy(x => x).ToList();
        var many = cards.Where(c => c.Value > 2).OrderBy(c => c.Key).ToList();
        W(ones.Count); ones.ForEach(W);
        W(twos.Count); twos.ForEach(W);
        W(many.Count); foreach (var m in many) { W(m.Key); W(m.Value); }
        return Convert.ToBase64String(o.ToArray());
    }

    /// <summary>Finds the deck code inside pasted text (the game copies name lines and comments around it).</summary>
    public static string? ExtractCode(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length < 12 || line.StartsWith('#')) continue;
            if (line.StartsWith("AAE") && line.All(ch => char.IsLetterOrDigit(ch) || ch is '+' or '/' or '=')) return line;
        }
        return null;
    }
}
