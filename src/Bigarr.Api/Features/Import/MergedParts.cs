using System.Text.RegularExpressions;
using Bigarr.Api.Infrastructure.Media;
using Bigarr.Domain.Library;

namespace Bigarr.Api.Features.Import;

/// <summary>
/// The manual imports' merge, film and series alike: the parts of one film (CD1, CD2) or of one episode a pack split in
/// two are stitched by ffmpeg into one file, written in a hidden folder of the version's own folder (skipped by the
/// scans, on the library's disk so the import is a rename), which leaves once the import is through. The parts stay.
/// </summary>
public static partial class MergedParts
{
    public const string ScratchPrefix = ".bigarr-merge-";

    /// <summary>The files stitched into one, the lead first: each a video that exists, none twice; else why not.</summary>
    public static (List<string>? Paths, string? Error) Validate(string lead, IEnumerable<string> others)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lead);
        ArgumentNullException.ThrowIfNull(others);
        var paths = new List<string> { Path.GetFullPath(lead) };
        foreach (var part in others)
        {
            if (string.IsNullOrWhiteSpace(part) || !Path.IsPathRooted(part) || !File.Exists(part))
            {
                return (null, $"Part not found: {part}.");
            }

            if (!VideoFiles.IsVideo(part))
            {
                return (null, $"{Path.GetFileName(part)} is not a video file.");
            }

            var full = Path.GetFullPath(part);
            if (paths.Contains(full, StringComparer.Ordinal))
            {
                return (null, $"{Path.GetFileName(part)} is listed twice.");
            }

            paths.Add(full);
        }

        return (paths, null);
    }

    /// <summary>
    /// The merged file's name: the first part's, its disc marker gone ("Film.2001.CD1.mkv" → "Film.2001.mkv"), which is
    /// what lands in the library when renaming is off. "Part 1" stays: it is as often a title ("… Part 1") as a marker.
    /// </summary>
    public static string MergedName(string leadName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leadName);
        var stem = Path.GetFileNameWithoutExtension(leadName);
        var stripped = DiscMarker().Replace(stem, string.Empty, 1).Trim(' ', '.', '_', '-');
        return (stripped.Length == 0 ? stem : stripped) + Path.GetExtension(leadName);
    }

    /// <summary>A file being stitched right now: not a file to import.</summary>
    public static bool IsScratch(FileInfo file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.Directory?.Name.StartsWith(ScratchPrefix, StringComparison.Ordinal) == true;
    }

    /// <summary>
    /// Stitches <paramref name="parts"/> into one file in a fresh hidden folder of <paramref name="folder"/>: its path, or
    /// why there is none (and then no folder is left). Cancelling leaves nothing either.
    /// </summary>
    public static async Task<(string? Path, string? Error)> StitchAsync(FfmpegConcatenator concatenator, string folder, IReadOnlyList<string> parts, ILogger logger, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(concatenator);
        ArgumentNullException.ThrowIfNull(parts);
        var scratch = Path.Combine(folder, $"{ScratchPrefix}{Guid.NewGuid():N}");
        var merged = Path.Combine(scratch, MergedName(Path.GetFileName(parts[0])));
        try
        {
            var stitched = await concatenator.ConcatenateAsync(parts, merged, ct);
            if (stitched.Ok)
            {
                return (merged, null);
            }

            DeleteScratch(merged, logger);
            return (null, stitched.Error ?? "The files could not be merged.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DeleteScratch(merged, logger);
            return (null, $"The files could not be merged: {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            DeleteScratch(merged, logger);
            throw;
        }
    }

    /// <summary>The hidden folder the merged file was written in, whatever is left in it.</summary>
    public static void DeleteScratch(string mergedPath, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        var directory = Path.GetDirectoryName(mergedPath);
        if (directory is null || !Path.GetFileName(directory).StartsWith(ScratchPrefix, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Could not remove the merge folder {Folder}: {Message}", directory, ex.Message);
        }
    }

    [GeneratedRegex(@"[ ._\-\[\(]*\b(?:cd|dis[ck])[ ._-]?0*1\b[\]\)]?", RegexOptions.IgnoreCase)]
    private static partial Regex DiscMarker();
}
