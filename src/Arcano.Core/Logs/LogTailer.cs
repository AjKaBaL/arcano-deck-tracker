using System.Text;

namespace Arcano.Core.Logs;

/// <summary>Follows a growing text file, handing complete lines to a callback; starts over if the file is replaced.</summary>
public sealed class LogTailer
{
    readonly Func<string?> _pathProvider;
    readonly Action<string> _onLine;
    readonly Action? _onBatchEnd;
    string? _path;
    long _pos;
    DateTime _created;
    readonly StringBuilder _partial = new();

    public LogTailer(Func<string?> pathProvider, Action<string> onLine, Action? onBatchEnd = null)
    {
        _pathProvider = pathProvider; _onLine = onLine; _onBatchEnd = onBatchEnd;
    }

    public string? CurrentPath => _path;
    /// <summary>True while reading what was already in a file before this tailer opened it (old games).</summary>
    public bool CatchingUp { get; private set; }
    readonly DateTime _startedUtc = DateTime.UtcNow;

    /// <summary>Reads whatever is new. Returns true when lines were read.</summary>
    public bool Poll()
    {
        var path = _pathProvider();
        if (path == null || !File.Exists(path)) return false;
        var info = new FileInfo(path);
        if (path != _path || info.Length < _pos || info.CreationTimeUtc != _created)
        {
            _path = path; _pos = 0; _partial.Clear(); _created = info.CreationTimeUtc;
            CatchingUp = info.CreationTimeUtc < _startedUtc;
        }
        if (info.Length == _pos) return false;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            fs.Seek(_pos, SeekOrigin.Begin);
            using var reader = new StreamReader(fs, Encoding.UTF8, false, 1 << 16);
            var buf = new char[1 << 16];
            int n;
            bool any = false;
            while ((n = reader.Read(buf, 0, buf.Length)) > 0)
            {
                for (int i = 0; i < n; i++)
                {
                    var c = buf[i];
                    if (c == '\n')
                    {
                        var line = _partial.ToString().TrimEnd('\r');
                        _partial.Clear();
                        _onLine(line);
                        any = true;
                    }
                    else _partial.Append(c);
                }
            }
            _pos = fs.Position;
            if (any) _onBatchEnd?.Invoke();
            CatchingUp = false;
            return any;
        }
        catch (IOException) { return false; }
    }
}
