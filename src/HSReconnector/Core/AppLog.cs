using System.Collections.Concurrent;
using System.IO;
using System.Text;

namespace HSReconnector.Core;

/// <summary>
/// Application-wide diagnostics log. Appends to
/// <c>%LocalAppData%\HSReconnector\hsreconnector.log</c> (rotated at 1 MB to <c>.1</c>)
/// and keeps an in-memory ring buffer with the last 200 lines for the settings window.
/// </summary>
public static class AppLog
{
    private const long MaxLogSizeBytes = 1024 * 1024; // 1 MB
    private const int RingCapacity = 200;

    private static readonly object Gate = new();
    private static readonly Queue<string> Ring = new();
    private static readonly ConcurrentQueue<Action<string>> Subscribers = new();

    public static readonly string LogDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HSReconnector");

    public static readonly string LogFilePath = Path.Combine(LogDirectory, "hsreconnector.log");
    public static readonly string RotatedLogFilePath = LogFilePath + ".1";

    /// <summary>Raised (on the logging thread) for every appended line. Used by the settings window.</summary>
    public static event Action<string>? LineAppended
    {
        add => Subscribers.Enqueue(value!);
        remove => PruneSubscriber(value!);
    }

    public static void Debug(string message) => Append("DEBUG", message);
    public static void Info(string message) => Append("INFO", message);
    public static void Warn(string message) => Append("WARN", message);
    public static void Error(string message) => Append("ERROR", message);

    public static void Error(string message, Exception exception) =>
        Append("ERROR", $"{message}: {exception.GetType().Name}: {exception.Message}");

    /// <summary>Copy of the in-memory ring buffer, oldest first.</summary>
    public static IReadOnlyList<string> GetSnapshot()
    {
        lock (Gate)
        {
            return Ring.ToArray();
        }
    }

    private static void PruneSubscriber(Action<string> handler)
    {
        // ConcurrentQueue has no removal; drain into a fresh local set and re-enqueue.
        var remaining = new List<Action<string>>();
        while (Subscribers.TryDequeue(out var subscriber))
        {
            if (!subscriber.Equals(handler))
            {
                remaining.Add(subscriber);
            }
        }

        foreach (var subscriber in remaining)
        {
            Subscribers.Enqueue(subscriber);
        }
    }

    private static void Append(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";

        lock (Gate)
        {
            Ring.Enqueue(line);
            while (Ring.Count > RingCapacity)
            {
                Ring.Dequeue();
            }
        }

        TryAppendToFile(line + Environment.NewLine);

        foreach (var subscriber in Subscribers)
        {
            try
            {
                subscriber(line);
            }
            catch
            {
                // A broken subscriber must never take the app down.
            }
        }
    }

    private static void TryAppendToFile(string line)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            RotateIfNeeded();
            File.AppendAllText(LogFilePath, line, new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Logging to disk is best-effort; never propagate.
        }
    }

    private static void RotateIfNeeded()
    {
        if (!File.Exists(LogFilePath))
        {
            return;
        }

        var size = new FileInfo(LogFilePath).Length;
        if (size < MaxLogSizeBytes)
        {
            return;
        }

        if (File.Exists(RotatedLogFilePath))
        {
            File.Delete(RotatedLogFilePath);
        }

        File.Move(LogFilePath, RotatedLogFilePath);
    }
}
