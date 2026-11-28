using System.Text.Json;
using Arcano.Core.Cards;

namespace Arcano.Core.Decks;

/// <summary>Saved decks. Decks the game reports in Decks.log are added and refreshed automatically.</summary>
public sealed class DeckStore
{
    readonly string _path;
    readonly object _lock = new();
    public List<Deck> Decks { get; private set; } = [];
    public event Action? Changed;

    public DeckStore(string path)
    {
        _path = path;
        if (File.Exists(path))
        {
            try { Decks = JsonSerializer.Deserialize<List<Deck>>(File.ReadAllText(path)) ?? []; } catch { Decks = []; }
        }
    }

    public Deck AddOrUpdate(Deck deck)
    {
        lock (_lock)
        {
            var existing = deck.HearthstoneId != 0
                ? Decks.FirstOrDefault(d => d.HearthstoneId == deck.HearthstoneId)
                : Decks.FirstOrDefault(d => d.Code == deck.Code);
            if (existing != null)
            {
                existing.Name = deck.Name; existing.Code = deck.Code; existing.Cards = deck.Cards;
                existing.HeroClass = deck.HeroClass; existing.Format = deck.Format; existing.LastSeen = deck.LastSeen;
                deck = existing;
            }
            else Decks.Add(deck);
            Save();
        }
        Changed?.Invoke();
        return deck;
    }

    public void Remove(Deck deck) { lock (_lock) { Decks.Remove(deck); Save(); } Changed?.Invoke(); }

    public Deck? FindByHearthstoneId(long id) => id == 0 ? null : Decks.FirstOrDefault(d => d.HearthstoneId == id);

    public void Save()
    {
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(Decks, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    public void ImportFromGame(IEnumerable<DecksLogParser.DeckEntry> entries, CardDatabase db)
    {
        foreach (var e in entries)
        {
            try { AddOrUpdate(Deck.FromCode(e.Code, e.Name, db, e.Id)); } catch { /* unreadable code: skip */ }
        }
    }
}
