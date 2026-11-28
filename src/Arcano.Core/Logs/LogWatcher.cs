using Arcano.Core.Decks;
using Arcano.Core.Game;

namespace Arcano.Core.Logs;

/// <summary>Polls the newest Hearthstone log folder and feeds Power.log and Decks.log to their parsers.</summary>
public sealed class LogWatcher : IDisposable
{
    readonly Func<string?> _installDir;
    readonly LogTailer _power;
    readonly LogTailer _decks;
    CancellationTokenSource? _cts;
    string? _folder;
    DateTime _nextFolderCheck;

    public PowerLogParser Power { get; } = new();
    public DecksLogParser Decks { get; } = new();
    public string? Folder => _folder;
    /// <summary>True while old Power.log content is being replayed (games that already ended are not new).</summary>
    public bool CatchingUp => _power.CatchingUp;

    public LogWatcher(Func<string?> installDir)
    {
        _installDir = installDir;
        _power = new LogTailer(() => _folder == null ? null : Path.Combine(_folder, "Power.log"), Power.Feed, Power.FlushUpdate);
        _decks = new LogTailer(() => _folder == null ? null : Path.Combine(_folder, "Decks.log"), Decks.Feed);
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try { PollOnce(); } catch { /* keep watching */ }
                try { await Task.Delay(100, ct); } catch { }
            }
        }, ct);
    }

    public void PollOnce()
    {
        if (DateTime.UtcNow >= _nextFolderCheck)
        {
            _nextFolderCheck = DateTime.UtcNow.AddSeconds(3);
            var dir = _installDir();
            _folder = dir == null ? null : HearthstonePaths.NewestLogFolder(dir);
        }
        _decks.Poll();
        _power.Poll();
    }

    public void Dispose() { _cts?.Cancel(); _cts = null; }
}
