using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Infrastructure.Logging;

public enum AppLogLevel
{
    Trace,
    Debug,
    Information,
    Warning,
    Error,
    Critical,
}

/// <summary>One line of the app log. <see cref="Task"/> and <see cref="RunId"/> are set when a scheduled task wrote it.</summary>
public sealed record AppLogEntry(DateTime Time, AppLogLevel Level, string Category, string Message, string? Exception, string? Task, string? RunId);

/// <summary>What the logs page asks for: at least <see cref="MinLevel"/>, older than <see cref="Before"/>, newest first.</summary>
public sealed record AppLogQuery(AppLogLevel MinLevel = AppLogLevel.Information, string? Search = null, string? Task = null, string? RunId = null, DateTime? Before = null, int Limit = 200);

public sealed record AppLogFile(string Name, long Size, DateOnly Date);

/// <summary>
/// The app log on disk: one JSON line per entry in <c>{config}/logs/bigarr-yyyy-MM-dd.log</c>, a file a day, kept
/// <see cref="RetentionDays"/> days, and at most <see cref="MaxBytesPerDay"/> a day: when the day's file reaches half
/// of it, it becomes <c>bigarr-yyyy-MM-dd.1.log</c> (replacing the previous one) and a fresh file starts, so a noisy day
/// keeps its latest lines and never fills the disk. Writes go straight to the file (flushed each time) so a crash loses nothing and a
/// read right after a run sees it; reads scan the files backwards, newest first, no further than they need. A failing disk never takes the app down: the entry
/// is dropped and the console still has it.
/// </summary>
public sealed partial class AppLogStore(IOptions<BigarrOptions> options, TimeProvider time) : IDisposable
{
    public const int RetentionDays = 7;

    /// <summary>The default of <see cref="MaxBytesPerDay"/>: 20 MB.</summary>
    public const long DefaultMaxBytesPerDay = 20L * 1024 * 1024;

    /// <summary>What a day's files hold at most, the current file and the rolled-over one together.</summary>
    public long MaxBytesPerDay { get; init; } = DefaultMaxBytesPerDay;

    /// <summary>The most a query returns, whatever it asks.</summary>
    public const int MaxLimit = 1000;

    /// <summary>How much of a file a query reads at a time, from its end.</summary>
    public const int BlockSize = 64 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly Lock _gate = new();
    private StreamWriter? _writer;
    private DateOnly _writerDate;

    public string Directory => Path.GetFullPath(Path.Combine(options.Value.ConfigDirectory, "logs"));

    public DateTime Now => time.GetUtcNow().UtcDateTime;

    public void Write(AppLogEntry entry)
    {
        var line = JsonSerializer.Serialize(entry, Json);
        lock (_gate)
        {
            try
            {
                var date = DateOnly.FromDateTime(entry.Time);
                if (_writer is null || date != _writerDate)
                {
                    Open(date);
                }

                _writer!.WriteLine(line);
                _writer.Flush();
                if (_writer.BaseStream.Length >= MaxBytesPerDay / 2)
                {
                    RollOver();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The disk is full or read-only: lose the line, not the app. The next write tries the file again.
                _writer?.Dispose();
                _writer = null;
            }
        }
    }

    private void Open(DateOnly date)
    {
        _writer?.Dispose();
        _writer = null;
        System.IO.Directory.CreateDirectory(Directory);
        var stream = new FileStream(Path.Combine(Directory, FileName(date)), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(false));
        _writerDate = date;
        Prune(date);
    }

    /// <summary>The day's file is full: it replaces the previous rolled-over one and the next line starts a new file.</summary>
    private void RollOver()
    {
        _writer?.Dispose();
        _writer = null;
        File.Move(Path.Combine(Directory, FileName(_writerDate)), Path.Combine(Directory, FileName(_writerDate, rolled: true)), overwrite: true);
    }

    /// <summary>Deletes the files older than the retention; runs when a new day's file opens.</summary>
    private void Prune(DateOnly today)
    {
        foreach (var file in Files().Where(f => f.Date <= today.AddDays(-RetentionDays)))
        {
            try
            {
                File.Delete(Path.Combine(Directory, file.Name));
            }
            catch (IOException)
            {
                // Held open elsewhere: the next day tries again.
            }
        }
    }

    public List<AppLogFile> Files()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }

        return new DirectoryInfo(Directory).EnumerateFiles("bigarr-*.log")
            .Select(f => DateOf(f.Name) is { } date ? new AppLogFile(f.Name, f.Length, date) : null)
            .OfType<AppLogFile>()
            .OrderByDescending(f => f.Date)
            .ThenBy(f => IsRolled(f.Name)) // a day's current file holds its newer lines
            .ToList();
    }

    /// <summary>The path of a log file by its name, or null when the name is not one of the store's files.</summary>
    public string? PathOf(string name)
    {
        if (DateOf(name) is null)
        {
            return null;
        }

        var path = Path.Combine(Directory, name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>The entries matching the query, newest first, and whether older ones match too.</summary>
    public (List<AppLogEntry> Entries, bool More) Query(AppLogQuery query, CancellationToken cancellationToken = default)
    {
        var filter = new LineFilter(query);
        var limit = Math.Clamp(query.Limit, 1, MaxLimit);
        var found = new List<AppLogEntry>(Math.Min(limit, 256));
        foreach (var file in Files())
        {
            if (query.Before is { } before && file.Date > DateOnly.FromDateTime(before))
            {
                continue;
            }

            foreach (var entry in ReadNewestFirst(Path.Combine(Directory, file.Name), filter, cancellationToken))
            {
                if (!Matches(entry, query))
                {
                    continue;
                }

                if (found.Count == limit)
                {
                    return (found, true);
                }

                found.Add(entry);
            }
        }

        return (found, false);
    }

    private static bool Matches(AppLogEntry entry, AppLogQuery query) =>
        entry.Level >= query.MinLevel
        && (query.Before is not { } before || entry.Time < before)
        && (query.Task is null || string.Equals(entry.Task, query.Task, StringComparison.Ordinal))
        && (query.RunId is null || string.Equals(entry.RunId, query.RunId, StringComparison.Ordinal))
        && (string.IsNullOrWhiteSpace(query.Search)
            || entry.Message.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || entry.Category.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            || (entry.Exception?.Contains(query.Search, StringComparison.OrdinalIgnoreCase) ?? false));

    /// <summary>
    /// The file's entries from its end, a block at a time, without the lines <paramref name="filter"/> rules out. What is
    /// appended after the start is not read, and a file rolled over or pruned meanwhile is still read to its start.
    /// </summary>
    public static IEnumerable<AppLogEntry> ReadNewestFirst(string path, LineFilter filter, CancellationToken cancellationToken)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
        }
        catch (FileNotFoundException)
        {
            yield break; // pruned meanwhile
        }

        using (stream)
        {
            // The bytes not returned yet sit at the end of the buffer, from start: a block is read in front of them.
            var buffer = ArrayPool<byte>.Shared.Rent(BlockSize + 4096);
            try
            {
                var position = stream.Length;
                var start = buffer.Length;
                while (position > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var size = (int)Math.Min(BlockSize, position);
                    if (start < size)
                    {
                        MakeRoom(ref buffer, ref start, size);
                    }

                    position -= size;
                    stream.Position = position;
                    if (stream.ReadAtLeast(buffer.AsSpan(start - size, size), size, throwOnEndOfStream: false) < size)
                    {
                        yield break; // truncated meanwhile
                    }

                    // The line already begun has no line break of its own: only the new block is searched.
                    var searched = start;
                    start -= size;
                    var end = buffer.Length;
                    while (buffer.AsSpan(start, searched - start).LastIndexOfAny((byte)'\n', (byte)'\r') is >= 0 and var index)
                    {
                        searched = start + index;
                        if (Parse(buffer.AsSpan(searched + 1, end - searched - 1), filter) is { } entry)
                        {
                            yield return entry;
                        }

                        end = searched;
                    }

                    if (position == 0 && Parse(buffer.AsSpan(start, end - start), filter) is { } first)
                    {
                        yield return first;
                    }

                    // What is left is the end of a line that begins in an earlier block.
                    buffer.AsSpan(start, end - start).CopyTo(buffer.AsSpan(buffer.Length - (end - start)));
                    start = buffer.Length - (end - start);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    /// <summary>A line longer than the buffer: a buffer at least twice as large, the bytes from start still at its end.</summary>
    private static void MakeRoom(ref byte[] buffer, ref int start, int size)
    {
        var kept = buffer.AsSpan(start);
        var larger = ArrayPool<byte>.Shared.Rent(Math.Max(buffer.Length * 2, kept.Length + size));
        kept.CopyTo(larger.AsSpan(larger.Length - kept.Length));
        start = larger.Length - kept.Length;
        ArrayPool<byte>.Shared.Return(buffer);
        buffer = larger;
    }

    /// <summary>
    /// Rules lines out on their bytes, before the cost of parsing them. It compares with what <see cref="Write"/> writes
    /// for the wanted values, so it never drops a line that matches; it may keep one that does not (<see cref="Matches"/> decides).
    /// </summary>
    public sealed class LineFilter(AppLogQuery query)
    {
        // A line without a level reads as Trace, the lowest: nothing to rule out then.
        private readonly byte[][] _levels = query.MinLevel == AppLogLevel.Trace
            ? []
            : [.. Enum.GetValues<AppLogLevel>().Where(level => level >= query.MinLevel).Select(level => Property("level", level))];

        private readonly byte[]? _task = query.Task is null ? null : Property("task", query.Task);
        private readonly byte[]? _runId = query.RunId is null ? null : Property("runId", query.RunId);

        public bool MayMatch(ReadOnlySpan<byte> line) =>
            (_task is null || line.IndexOf(_task) >= 0)
            && (_runId is null || line.IndexOf(_runId) >= 0)
            && HasLevel(line);

        private bool HasLevel(ReadOnlySpan<byte> line)
        {
            foreach (var level in _levels)
            {
                if (line.IndexOf(level) >= 0)
                {
                    return true;
                }
            }

            return _levels.Length == 0;
        }

        /// <summary>The property as it is in a line, its value escaped the same way.</summary>
        private static byte[] Property<T>(string name, T value) =>
            [.. Encoding.UTF8.GetBytes($"\"{name}\":"), .. JsonSerializer.SerializeToUtf8Bytes(value, Json)];
    }

    private static AppLogEntry? Parse(ReadOnlySpan<byte> line, LineFilter filter)
    {
        if (line.IsEmpty || !filter.MayMatch(line))
        {
            return null;
        }

        if (!Utf8.IsValid(line))
        {
            return Parse(Encoding.UTF8.GetString(line)); // damaged text shows with replacement characters
        }

        try
        {
            return JsonSerializer.Deserialize<AppLogEntry>(line, Json);
        }
        catch (JsonException)
        {
            return null; // a line cut by a crash
        }
    }

    private static AppLogEntry? Parse(string line)
    {
        if (line.Length == 0)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AppLogEntry>(line, Json);
        }
        catch (JsonException)
        {
            return null; // a line cut by a crash
        }
    }

    /// <summary>A file as text a person reads: one line an entry, the exception indented under it.</summary>
    public static string AsText(string path)
    {
        var text = new StringBuilder();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (Parse(line) is not { } entry)
            {
                continue;
            }

            text.Append(entry.Time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                .Append(" [").Append(Abbreviation(entry.Level)).Append("] ")
                .Append(entry.Task is null ? string.Empty : $"({entry.Task} {entry.RunId}) ")
                .Append(entry.Category).Append(": ").Append(entry.Message).Append('\n');
            if (entry.Exception is { } exception)
            {
                foreach (var exceptionLine in exception.Split('\n'))
                {
                    text.Append("    ").Append(exceptionLine.TrimEnd('\r')).Append('\n');
                }
            }
        }

        return text.ToString();
    }

    private static string Abbreviation(AppLogLevel level) => level switch
    {
        AppLogLevel.Trace => "TRC",
        AppLogLevel.Debug => "DBG",
        AppLogLevel.Information => "INF",
        AppLogLevel.Warning => "WRN",
        AppLogLevel.Error => "ERR",
        _ => "CRT",
    };

    private static string FileName(DateOnly date, bool rolled = false) =>
        $"bigarr-{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}{(rolled ? ".1" : string.Empty)}.log";

    private static bool IsRolled(string name) => name.EndsWith(".1.log", StringComparison.Ordinal);

    private static DateOnly? DateOf(string name) =>
        FileNamePattern().Match(name) is { Success: true } match
        && DateOnly.TryParseExact(match.Groups[1].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    [GeneratedRegex(@"^bigarr-(\d{4}-\d{2}-\d{2})(?:\.1)?\.log$")]
    private static partial Regex FileNamePattern();

    public void Dispose()
    {
        lock (_gate)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}
