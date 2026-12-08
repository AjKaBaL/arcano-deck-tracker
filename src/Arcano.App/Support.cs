using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Arcano.Core.Cards;

namespace Arcano.App;

public static class ClassInfo
{
    static readonly Dictionary<string, (string Name, string Color)> Map = new()
    {
        ["DEATHKNIGHT"] = ("Cavaleiro da Morte", "#E0445E"),
        ["DEMONHUNTER"] = ("Caçador de Demônios", "#B65CD9"),
        ["DRUID"] = ("Druida", "#FF8A2A"),
        ["HUNTER"] = ("Caçador", "#9ED36A"),
        ["MAGE"] = ("Mago", "#4FC9EE"),
        ["PALADIN"] = ("Paladino", "#F48CBA"),
        ["PRIEST"] = ("Sacerdote", "#E6E6EE"),
        ["ROGUE"] = ("Ladino", "#FFE45C"),
        ["SHAMAN"] = ("Xamã", "#3D8BFF"),
        ["WARLOCK"] = ("Bruxo", "#9A8CFF"),
        ["WARRIOR"] = ("Guerreiro", "#D2A06E"),
        ["NEUTRAL"] = ("Neutro", "#8D96AC"),
    };

    public static string Name(string? cls) => cls != null && Map.TryGetValue(cls, out var v) ? v.Name : string.IsNullOrEmpty(cls) ? "—" : cls;
    public static Color Color(string? cls) => (Color)ColorConverter.ConvertFromString(cls != null && Map.TryGetValue(cls, out var v) ? v.Color : "#8D96AC");
    public static SolidColorBrush Brush(string? cls) { var b = new SolidColorBrush(Color(cls)); b.Freeze(); return b; }
    public static IEnumerable<string> All => Map.Keys.Where(k => k != "NEUTRAL");
}

/// <summary>Card art strips (tiles) from HearthstoneJSON, cached on disk after the first download.</summary>
public static class ImageCache
{
    static readonly ConcurrentDictionary<string, ImageSource?> Mem = new();
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static readonly SemaphoreSlim Gate = new(4);
    public static string Dir { get; set; } = Path.Combine(Path.GetTempPath(), "arcano-tiles");
    public static event Action<string>? Loaded;

    public static ImageSource? Tile(string? cardId)
    {
        if (string.IsNullOrEmpty(cardId)) return null;
        if (Mem.TryGetValue(cardId, out var img)) return img;
        var file = Path.Combine(Dir, cardId + ".png");
        if (File.Exists(file))
        {
            var bi = Load(file);
            Mem[cardId] = bi;
            return bi;
        }
        Mem[cardId] = null;
        _ = DownloadAsync(cardId, file);
        return null;
    }

    static BitmapImage? Load(string file)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.UriSource = new Uri(file);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }

    static async Task DownloadAsync(string id, string file)
    {
        await Gate.WaitAsync();
        try
        {
            Directory.CreateDirectory(Dir);
            var bytes = await Http.GetByteArrayAsync($"https://art.hearthstonejson.com/v1/tiles/{id}.png");
            await File.WriteAllBytesAsync(file, bytes);
            Mem[id] = Load(file);
            Loaded?.Invoke(id);
        }
        catch { }
        finally { Gate.Release(); }
    }
}

public sealed class BoolToVisibility : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type t, object p, CultureInfo c) => (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => (value is Visibility.Visible) ^ Invert;
}

public sealed class NullToVisibility : IValueConverter
{
    public object Convert(object? value, Type t, object p, CultureInfo c) =>
        value == null || value is string s && s.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class ClassColorConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => ClassInfo.Brush(value as string);
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class ClassNameConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => ClassInfo.Name(value as string);
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class TileConverter : IValueConverter
{
    public object? Convert(object value, Type t, object p, CultureInfo c) => ImageCache.Tile(value as string);
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class RarityBrushConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        (value as string) == "LEGENDARY" ? Application.Current.Resources["Gold"] : Application.Current.Resources["Text"];
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>One row of a card list.</summary>
public sealed record CardRow(string CardId, string Name, int Cost, string CountText, string Rarity, string Text, string Chance, bool ShowChance, double RowOpacity)
{
    /// <summary>Put into the deck during the game (not part of the deck list).</summary>
    public bool Added { get; init; }
    public static CardRow From(CardInfo c, int count, int total, double chance = -1, bool dimWhenEmpty = true, bool showChance = false)
    {
        var countText = c.Rarity == "LEGENDARY" && total == 1 ? (count > 0 ? "★" : "✓") : count.ToString();
        return new CardRow(c.Id, c.Name, c.Cost, countText, c.Rarity, c.PlainText,
            chance >= 0 ? $"{chance * 100:0.#}%" : "", showChance && chance > 0, dimWhenEmpty && count == 0 ? 0.35 : 1);
    }
}
