using System.Text.Json;

namespace Arcano.Core.Settings;

public sealed class AppSettings
{
    // Overlay
    public bool OverlayEnabled { get; set; } = true;
    /// <summary>Ctrl+Shift+A shows/hides the overlay from anywhere, including inside the game.</summary>
    public bool OverlayHotkey { get; set; } = true;
    public bool ShowMyDeck { get; set; } = true;
    public bool ShowOpponentPanel { get; set; } = true;
    public bool HideDrawnCards { get; set; } = false;
    public bool ShowDrawChance { get; set; } = true;
    public double OverlayScale { get; set; } = 1.0;
    public double OverlayOpacity { get; set; } = 0.95;

    // Size of each overlay panel on its own (1 = 100%).
    public double OpponentPanelScale { get; set; } = 1.0;
    public double AssistantPanelScale { get; set; } = 1.0;
    public double DeckPanelScale { get; set; } = 1.0;
    public double HandMarkerScale { get; set; } = 1.0;

    // Where each panel was dragged to in the "adjust positions" mode (offsets in pixels of a 1080p screen).
    public double OppPanelX { get; set; }
    public double OppPanelY { get; set; }
    public double AsstPanelX { get; set; }
    public double AsstPanelY { get; set; }
    public double DeckPanelX { get; set; }
    public double DeckPanelY { get; set; }

    // Markers under the opponent's hand cards (positions are fractions of the game's height; 0 = default).
    public bool OpponentHandMarkers { get; set; } = true;
    public double HandMarkerOffsetX { get; set; }
    public double HandMarkerOffsetY { get; set; }
    public double HandMarkerSpacing { get; set; } = 1.0;
    public bool HandMarkerReverse { get; set; }

    // Assistant
    public bool DamagePrediction { get; set; } = true;
    public bool ShowOpponentThreat { get; set; } = true;
    public bool PlaySuggestions { get; set; } = true;
    public bool MulliganAdvice { get; set; } = true;
    public bool ShowLethalSteps { get; set; } = true;
    /// <summary>Guess the rest of the opponent's deck from decks seen in your earlier games.</summary>
    public bool PredictOpponentDeck { get; set; } = true;

    // Data & updates
    public string CardLanguage { get; set; } = "ptBR";
    public bool AutoUpdateCards { get; set; } = true;
    public int UpdateCheckHours { get; set; } = 6;
    public bool WatchOriginalTracker { get; set; } = true;

    // General
    public string? HearthstoneDir { get; set; }
    public bool StartMinimized { get; set; } = false;
    /// <summary>Closing or minimizing the window keeps the tracker running in the notification area.</summary>
    public bool RunInTray { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool AutoImportDecks { get; set; } = true;
    public bool RecordGames { get; set; } = true;

    // Remembered state
    public string? LastSeenTrackerVersion { get; set; }
    public string? LastSeenTrackerRelease { get; set; }

    static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static AppSettings Load(string path)
    {
        AppSettings? s = null;
        try { if (File.Exists(path)) s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)); } catch { }
        s ??= new AppSettings();
        // The single overall size became one size per panel: carry an old value over.
        if (Math.Abs(s.OverlayScale - 1) > 0.001)
        {
            s.OpponentPanelScale = s.AssistantPanelScale = s.DeckPanelScale = s.HandMarkerScale = s.OverlayScale;
            s.OverlayScale = 1;
        }
        return s;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Opts));
    }
}
