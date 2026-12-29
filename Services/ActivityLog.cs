using System.IO;

namespace Turn_One_Link.Services;

/// <summary>
/// What Link is doing, line by line: for the log window, and in a file for problem reports. Thread-safe.
/// </summary>
public sealed class ActivityLog
{
    private const int MaxLines = 500;
    private const long MaxFileBytes = 5 * 1024 * 1024;

    private readonly string _path;
    private readonly object _lock = new();
    private readonly Queue<string> _lines = new();

    public event Action<string>? Added;

    public ActivityLog(string path)
    {
        _path = path;
        try
        {
            // One file back is plenty.
            if (new FileInfo(path) is { Exists: true, Length: > MaxFileBytes }) File.Move(path, path + ".old", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static string DefaultPath => Path.Combine(AppPaths.DataDir, "turnone_debug.log");

    public IReadOnlyList<string> Lines { get { lock (_lock) return _lines.ToList(); } }

    public void Add(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        lock (_lock)
        {
            _lines.Enqueue(line);
            if (_lines.Count > MaxLines) _lines.Dequeue();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.AppendAllText(_path, line + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the log never gets in the way */ }
        }
        Added?.Invoke(line);
    }
}
