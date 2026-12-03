using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Infrastructure.Media;

/// <summary>What one stitch gave: the file written, or why there is none.</summary>
public sealed record ConcatOutcome(bool Ok, string? Error = null)
{
    public static readonly ConcatOutcome Done = new(true);

    public static ConcatOutcome Failed(string error) => new(false, error);
}

/// <summary>
/// Stitches the parts of one episode a pack split in several files (part 1, part 2) into one, with ffmpeg's concat
/// demuxer and no re-encoding: the streams are copied, so the parts must share their codecs and picture size, which
/// <see cref="ConcatenateAsync"/> checks through ffprobe first. Seconds of disk copy, never a transcode.
/// </summary>
public sealed class FfmpegConcatenator(IOptions<MediaOptions> options, IMediaInfoReader probe, ILogger<FfmpegConcatenator> logger)
{
    private readonly Lazy<string?> _executable = new(() => ExecutableLocator.Find(string.IsNullOrWhiteSpace(options.Value.FfmpegPath) ? "ffmpeg" : options.Value.FfmpegPath));

    public bool IsAvailable => _executable.Value is not null;

    /// <summary>
    /// Writes <paramref name="parts"/>, in this order, as one file at <paramref name="destination"/> (its extension sets
    /// the container). Nothing is left at the destination when it fails or is cancelled.
    /// </summary>
    public async Task<ConcatOutcome> ConcatenateAsync(IReadOnlyList<string> parts, string destination, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        if (parts.Count < 2)
        {
            return ConcatOutcome.Failed("Merging takes at least two files.");
        }

        var executable = _executable.Value;
        if (executable is null)
        {
            return ConcatOutcome.Failed("ffmpeg was not found. Install ffmpeg or set Bigarr:Media:FfmpegPath.");
        }

        if (await MismatchAsync(parts, ct) is { } mismatch)
        {
            return ConcatOutcome.Failed(mismatch);
        }

        var directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        var list = Path.Combine(directory, $".bigarr-concat-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(list, ConcatList(parts), new UTF8Encoding(false), ct);

        var startInfo = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // Every stream of the parts (audio tracks, subtitles, attachments), copied as is; fresh timestamps so the second
        // part follows the first instead of starting over at zero.
        foreach (var argument in new[] { "-hide_banner", "-nostdin", "-v", "error", "-fflags", "+genpts", "-f", "concat", "-safe", "0", "-i", list, "-map", "0", "-c", "copy", "-y", destination })
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("ffmpeg did not start.");
            var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
            try
            {
                await process.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                TryDelete(destination);
                throw;
            }

            await stdout;
            var error = (await stderr).Trim();
            if (process.ExitCode != 0 || !File.Exists(destination) || new FileInfo(destination).Length == 0)
            {
                TryDelete(destination);
                logger.LogWarning("ffmpeg could not merge {Parts} (exit {Code}): {Error}", string.Join(", ", parts), process.ExitCode, error);
                return ConcatOutcome.Failed($"ffmpeg could not merge the files (exit {process.ExitCode}): {(error.Length == 0 ? "no output" : error)}");
            }

            logger.LogInformation("Merged {Count} files into {Destination}", parts.Count, destination);
            return ConcatOutcome.Done;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TryDelete(destination);
            logger.LogWarning(ex, "ffmpeg could not merge {Parts}", string.Join(", ", parts));
            return ConcatOutcome.Failed(ex.Message);
        }
        finally
        {
            TryDelete(list);
        }
    }

    /// <summary>The concat demuxer's list: one <c>file '…'</c> line per part, a quote in a path closed, escaped and reopened.</summary>
    public static string ConcatList(IEnumerable<string> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var builder = new StringBuilder();
        foreach (var part in parts)
        {
            builder.Append("file '").Append(Path.GetFullPath(part).Replace("'", @"'\''", StringComparison.Ordinal)).Append("'\n");
        }

        return builder.ToString();
    }

    /// <summary>
    /// Why the parts cannot be copied into one file: another video codec, picture size or audio codec than the first.
    /// Null when they match, or when a part could not be read (ffmpeg then has the last word).
    /// </summary>
    private async Task<string?> MismatchAsync(IReadOnlyList<string> parts, CancellationToken ct)
    {
        if (!probe.IsAvailable)
        {
            return null;
        }

        var infos = new List<(string Name, Bigarr.Domain.Movies.MediaInfo Info)>();
        foreach (var part in parts)
        {
            if (await probe.ReadAsync(part, null, ct) is { } info)
            {
                infos.Add((Path.GetFileName(part), info));
            }
        }

        if (infos.Count < 2)
        {
            return null;
        }

        static string Video(Bigarr.Domain.Movies.MediaInfo i) => $"{i.VideoCodec ?? "?"} {i.Width}x{i.Height}";
        static string Audio(Bigarr.Domain.Movies.MediaInfo i) => i.AudioCodec ?? "no audio";
        var first = infos[0];
        foreach (var other in infos.Skip(1))
        {
            if (Video(other.Info) != Video(first.Info) || Audio(other.Info) != Audio(first.Info))
            {
                return $"The files cannot be merged without re-encoding: {first.Name} is {Video(first.Info)}, {Audio(first.Info)}; {other.Name} is {Video(other.Info)}, {Audio(other.Info)}.";
            }
        }

        return null;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
            // already gone
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort: a hidden leftover the scans skip
        }
    }
}
