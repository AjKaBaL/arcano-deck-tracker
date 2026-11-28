using Arcano.Core.Cards;

namespace Arcano.Core.Game;

public enum LockKind
{
    /// <summary>Not locked.</summary>
    None,
    /// <summary>Unlocks as soon as you play another card this turn (e.g. Low Security Wing).</summary>
    AfterAnotherCard,
    /// <summary>Locked by a condition we can't meet within this turn's plan.</summary>
    Other,
}

/// <summary>
/// Cards in hand the game marks as unplayable (tag LITERALLY_UNPLAYABLE, drawn in chains). The unlock condition is read
/// from the text of the card that locked it.
/// </summary>
public static class CardLocks
{
    public static bool IsLocked(Entity e) => e.Has("LITERALLY_UNPLAYABLE");

    public static LockKind Kind(GameState g, Entity e, CardDatabase db)
    {
        if (!IsLocked(e)) return LockKind.None;
        foreach (var text in SourceTexts(g, e, db))
        {
            // Card text has layout line breaks and markup in the middle of sentences.
            var t = System.Text.RegularExpressions.Regex.Replace(CardText.Clean(text), @"\s+", " ").ToLowerInvariant();
            // Only "another card" can be met by this turn's plan ("a card from each Rune" usually can't).
            if (t.Contains("until you play another card")) return LockKind.AfterAnotherCard;
        }
        return LockKind.Other;
    }

    /// <summary>Short Portuguese explanation shown to the player.</summary>
    public static string Hint(GameState g, Entity e, CardDatabase db) => Kind(g, e, db) switch
    {
        LockKind.AfterAnotherCard => "destrava quando você jogar outra carta",
        LockKind.Other => LockText(g, e, db) ?? "travada por um efeito",
        _ => "",
    };

    static string? LockText(GameState g, Entity e, CardDatabase db)
    {
        // "Locked until you play a card from each Rune." → keep the condition as written on the card.
        foreach (var src in new[] { db.Get(e.KnownCardId) }.Concat(Sources(g, e).Select(s => db.Get(s.KnownCardId))))
        {
            var text = src?.PlainText;
            if (string.IsNullOrEmpty(text)) continue;
            var i = text.IndexOf("Travad", StringComparison.OrdinalIgnoreCase);
            if (i < 0) i = text.IndexOf("Locked", StringComparison.OrdinalIgnoreCase);
            if (i >= 0)
            {
                var end = text.IndexOf('.', i);
                return text[i..(end > i ? end : text.Length)].Trim();
            }
        }
        return null;
    }

    static IEnumerable<Entity> Sources(GameState g, Entity e)
    {
        foreach (var tag in new[] { "DISPLAYED_CREATOR", "CREATOR", "LAST_AFFECTED_BY" })
        {
            var id = e[tag];
            if (id != 0 && g.Get(id) is { } src) yield return src;
        }
    }

    static IEnumerable<string> SourceTexts(GameState g, Entity e, CardDatabase db)
    {
        foreach (var src in Sources(g, e))
            if (db.Get(src.KnownCardId) is { } c) yield return c.TextEn;
        if (db.Get(e.KnownCardId) is { } own) yield return own.TextEn;
    }
}
