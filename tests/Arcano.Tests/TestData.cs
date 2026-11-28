using Arcano.Core.Cards;

namespace Arcano.Tests;

/// <summary>Shared card data (downloaded once into Fixtures/cards) and the local Power.log samples.</summary>
public static class TestData
{
    static readonly Lazy<CardDatabase> _cards = new(() =>
    {
        var dir = Path.Combine(FixturesDir, "cards");
        var db = new CardDatabase(dir);
        if (!db.LoadCache("ptBR"))
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Arcano-Tests");
            db.UpdateAsync(http, "ptBR", force: true).GetAwaiter().GetResult();
        }
        return db;
    });

    public static CardDatabase Cards => _cards.Value;

    public static string FixturesDir
    {
        get
        {
            var dir = AppContext.BaseDirectory;
            while (dir != null && !Directory.Exists(Path.Combine(dir, "Fixtures")) || dir != null && !File.Exists(Path.Combine(dir, "Arcano.Tests.csproj")))
                dir = Path.GetDirectoryName(dir);
            var f = Path.Combine(dir ?? AppContext.BaseDirectory, "Fixtures");
            Directory.CreateDirectory(f);
            return f;
        }
    }

    public static IEnumerable<string> PowerLogs() => Directory.GetFiles(FixturesDir, "*Power*.log").OrderBy(x => x);
    public static IEnumerable<string> DecksLogs() => Directory.GetFiles(FixturesDir, "*Decks*.log").OrderBy(x => x);
}
