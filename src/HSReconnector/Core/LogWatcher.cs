using System.IO;
using System.Text;

namespace HSReconnector.Core;

/// <summary>
/// Watches the two game logs of the newest session directory with offset-based tail
/// polling (250 ms). Unity keeps the log files open, so FileSystemWatcher is useless
/// here — both reference implementations poll, and so do we. Every 2 s the newest
/// <c>Logs\Hearthstone_*</c> session directory is re-checked; on a session switch both
/// files are retargeted and their last 128 KB re-read, so starting the app mid-match
/// still finds the endpoint.
/// </summary>
public sealed class LogWatcher : IDisposable
{
    public const int FilePollMilliseconds = 250;
    public const int SessionCheckMilliseconds = 2000;

    /// <summary>
    /// Hearthstone.log grows fast (1 MB over one long session is normal) while the
    /// GotoGameServe line sits near the top of the file — the attach window must be big.
    /// </summary>
    public const int HearthstoneTailBytes = 4 * 1024 * 1024;

    /// <summary>LoadingScreen.log is tiny and dense; a small window is enough.</summary>
    public const int SceneTailBytes = 128 * 1024;

    private readonly Func<string?> _installDirectoryResolver;
    private readonly object _gate = new();
    private Thread? _thread;
    private volatile bool _running;

    private string? _installDirectory;
    private string? _sessionDirectory;
    private string? _hearthstoneLogPath;
    private string? _loadingScreenLogPath;
    private long _hearthstoneLogOffset;
    private long _loadingScreenLogOffset;
    private DateTime _nextSessionCheckUtc = DateTime.MinValue;

    /// <summary>Raised on the watcher thread for every GotoGameServe(r) line; the last match wins.</summary>
    public event Action<ServerEndpoint>? ServerEndpointChanged;

    /// <summary>Raised on the watcher thread for every parsed scene-mode change.</summary>
    public event Action<string>? SceneModeChanged;

    /// <summary>Raised on the watcher thread whenever the watched session directory changes (null = none).</summary>
    public event Action<string?>? SessionDirectoryChanged;

    /// <summary>Current install directory as resolved by the watcher (thread-safe read).</summary>
    public string? CurrentInstallDirectory
    {
        get
        {
            lock (_gate)
            {
                return _installDirectory;
            }
        }
    }

    /// <summary>Current session directory (thread-safe read).</summary>
    public string? CurrentSessionDirectory
    {
        get
        {
            lock (_gate)
            {
                return _sessionDirectory;
            }
        }
    }

    public LogWatcher(Func<string?> installDirectoryResolver)
    {
        _installDirectoryResolver = installDirectoryResolver ?? throw new ArgumentNullException(nameof(installDirectoryResolver));
    }

    /// <summary>Path of the watched Hearthstone.log, if a session is active.</summary>
    public string? TryGetHearthstoneLogPath()
    {
        lock (_gate)
        {
            return _hearthstoneLogPath is not null && File.Exists(_hearthstoneLogPath) ? _hearthstoneLogPath : null;
        }
    }

    /// <summary>
    /// Resolves the session once (synchronously, so a mid-match start sees the endpoint at once)
    /// and starts the background poll thread.
    /// </summary>
    public void Start()
    {
        if (_thread is not null)
        {
            return;
        }

        lock (_gate)
        {
            _installDirectory = _installDirectoryResolver();
            RetargetSession(_installDirectory is null
                ? null
                : HearthstoneLocator.FindNewestSessionDirectory(_installDirectory), tail: true);
        }

        _running = true;
        _thread = new Thread(WatchLoop)
        {
            IsBackground = true,
            Name = "HSReconnector.LogWatcher"
        };
        _thread.Start();
    }

    /// <summary>Forces a re-resolve of the install directory and a session retarget (after settings change).</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            _installDirectory = _installDirectoryResolver();
            RetargetSession(_installDirectory is null
                ? null
                : HearthstoneLocator.FindNewestSessionDirectory(_installDirectory), tail: true);
            _nextSessionCheckUtc = DateTime.MinValue;
        }
    }

    private void WatchLoop()
    {
        while (_running)
        {
            try
            {
                PollOnce();
            }
            catch (Exception ex)
            {
                // The watcher thread must survive anything a log file can throw at it.
                AppLog.Error("сбой цикла чтения логов", ex);
            }

            Thread.Sleep(FilePollMilliseconds);
        }
    }

    private void PollOnce()
    {
        string? hearthstoneLog;
        string? loadingScreenLog;

        lock (_gate)
        {
            if (DateTime.UtcNow >= _nextSessionCheckUtc)
            {
                _nextSessionCheckUtc = DateTime.UtcNow.AddMilliseconds(SessionCheckMilliseconds);
                CheckForSessionSwitch();
            }

            hearthstoneLog = _hearthstoneLogPath;
            _hearthstoneLogOffset = ReadNewLines(hearthstoneLog, _hearthstoneLogOffset, HandleHearthstoneLine);
            loadingScreenLog = _loadingScreenLogPath;
            _loadingScreenLogOffset = ReadNewLines(loadingScreenLog, _loadingScreenLogOffset, HandleLoadingScreenLine);
        }
    }

    private void CheckForSessionSwitch()
    {
        if (_installDirectory is null)
        {
            _installDirectory = _installDirectoryResolver();
            if (_installDirectory is not null)
            {
                AppLog.Info($"папка Hearthstone найдена: {_installDirectory}");
                SessionDirectoryChanged?.Invoke(null); // notify listeners that resolution state changed
            }
        }

        var newest = _installDirectory is null
            ? null
            : HearthstoneLocator.FindNewestSessionDirectory(_installDirectory);

        var current = string.IsNullOrEmpty(_sessionDirectory) ? null : _sessionDirectory;
        if (string.Equals(newest, current, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        RetargetSession(newest, tail: true);
    }

    private void RetargetSession(string? sessionDirectory, bool tail)
    {
        _sessionDirectory = sessionDirectory;
        _hearthstoneLogPath = HearthstoneLocator.FindSessionLogFile(sessionDirectory, HearthstoneLocator.HearthstoneLogFileName);
        _loadingScreenLogPath = HearthstoneLocator.FindSessionLogFile(sessionDirectory, HearthstoneLocator.LoadingScreenLogFileName);
        _hearthstoneLogOffset = 0;
        _loadingScreenLogOffset = 0;

        if (sessionDirectory is null)
        {
            return;
        }

        AppLog.Info($"сессия логов: {Path.GetFileName(sessionDirectory)}");
        if (tail)
        {
            // Mid-match start: read the tail of each file once (the endpoint line can sit
            // near the top of a long-grown Hearthstone.log, hence the wide window).
            _hearthstoneLogOffset = TailRead(_hearthstoneLogPath, HandleHearthstoneLine, HearthstoneTailBytes);
            _loadingScreenLogOffset = TailRead(_loadingScreenLogPath, HandleLoadingScreenLine, SceneTailBytes);
        }

        SessionDirectoryChanged?.Invoke(sessionDirectory);
    }

    private void HandleHearthstoneLine(string line)
    {
        if (LogParsers.TryParseServerEndpoint(line, out var endpoint))
        {
            ServerEndpointChanged?.Invoke(endpoint);
        }
    }

    private void HandleLoadingScreenLine(string line)
    {
        if (LogParsers.TryParseSceneMode(line, out var mode))
        {
            SceneModeChanged?.Invoke(mode);
        }
    }

    /// <summary>
    /// Reads everything appended past <paramref name="offset"/> and dispatches complete lines.
    /// A file shrink (replaced session file) resets to the beginning. A trailing partial line is
    /// held back until its newline arrives. Returns the new offset.
    /// </summary>
    private static long ReadNewLines(string? path, long offset, Action<string> lineHandler)
    {
        if (string.IsNullOrEmpty(path))
        {
            return offset;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length == offset)
            {
                return offset;
            }

            if (stream.Length < offset)
            {
                // File was replaced/shrunk — start over.
                offset = 0;
            }

            stream.Seek(offset, SeekOrigin.Begin);
            using var chunk = new MemoryStream();
            stream.CopyTo(chunk);
            var bytes = chunk.ToArray();
            if (bytes.Length == 0)
            {
                return offset;
            }

            var lastNewline = Array.LastIndexOf(bytes, (byte)'\n');
            if (lastNewline < 0)
            {
                // No complete line yet.
                return offset;
            }

            var consumed = Encoding.UTF8.GetString(bytes, 0, lastNewline + 1);
            foreach (var rawLine in consumed.Split('\n'))
            {
                if (rawLine.Length == 0)
                {
                    continue;
                }

                lineHandler(rawLine.TrimEnd('\r'));
            }

            return offset + lastNewline + 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file (or its directory) vanished mid-read; retry on the next tick.
            return offset;
        }
    }

    /// <summary>Reads the last <paramref name="tailBytes"/> of a file, skipping the partial first line.</summary>
    private static long TailRead(string? path, Action<string> lineHandler, int tailBytes)
    {
        if (string.IsNullOrEmpty(path))
        {
            return 0;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var start = Math.Max(0, stream.Length - tailBytes);
            stream.Seek(start, SeekOrigin.Begin);

            int firstNewline;
            if (start > 0)
            {
                // Discard the partial line the window starts in, if any.
                firstNewline = stream.ReadByte();
                while (firstNewline >= 0 && firstNewline != '\n')
                {
                    firstNewline = stream.ReadByte();
                }

                if (firstNewline < 0)
                {
                    return stream.Length;
                }
            }

            var consumedStart = stream.Position;
            using var chunk = new MemoryStream();
            stream.CopyTo(chunk);
            var bytes = chunk.ToArray();
            var lastNewline = Array.LastIndexOf(bytes, (byte)'\n');
            if (lastNewline < 0)
            {
                return consumedStart;
            }

            var consumed = Encoding.UTF8.GetString(bytes, 0, lastNewline + 1);
            foreach (var rawLine in consumed.Split('\n'))
            {
                if (rawLine.Length == 0)
                {
                    continue;
                }

                lineHandler(rawLine.TrimEnd('\r'));
            }

            return consumedStart + lastNewline + 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    public void Dispose()
    {
        _running = false;
        try
        {
            _thread?.Join(TimeSpan.FromSeconds(2));
        }
        catch (ThreadStateException)
        {
            // Thread never started.
        }

        _thread = null;
    }
}
