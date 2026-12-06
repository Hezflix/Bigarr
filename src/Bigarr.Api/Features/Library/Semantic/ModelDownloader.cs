using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Features.Library.Semantic;

/// <summary>Puts the model's files in the feature's folder, or says they are there.</summary>
public interface IModelDownloader
{
    long TotalBytes { get; }

    /// <summary>Every file is there at its size. The hash is checked once, when the file is downloaded.</summary>
    bool IsInstalled(string directory);

    /// <summary>Downloads what is missing; <paramref name="progress"/> gets the bytes received so far, all files together.</summary>
    Task DownloadAsync(string directory, IProgress<long> progress, CancellationToken ct);
}

/// <summary>
/// Each file goes to a <c>.part</c> name, is hashed as it arrives, and takes its name only once the hash is right: a
/// file under its final name is always whole, so a download cut by a restart or by turning the feature off starts over.
/// </summary>
public sealed class HttpModelDownloader(IHttpClientFactory httpFactory, IOptions<SemanticOptions> options) : IModelDownloader
{
    public const string HttpClientName = "semantic-model";

    public long TotalBytes => options.Value.Files.Sum(f => f.Bytes);

    public bool IsInstalled(string directory) =>
        options.Value.Files.All(f => new FileInfo(Path.Combine(directory, f.Name)) is { Exists: true } info && info.Length == f.Bytes);

    public async Task DownloadAsync(string directory, IProgress<long> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        var http = httpFactory.CreateClient(HttpClientName);
        long before = 0;
        foreach (var file in options.Value.Files)
        {
            var target = Path.Combine(directory, file.Name);
            if (new FileInfo(target) is { Exists: true } existing && existing.Length == file.Bytes)
            {
                before += file.Bytes;
                progress.Report(before);
                continue;
            }

            var part = target + ".part";
            try
            {
                using (var response = await http.GetAsync(file.Url, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    response.EnsureSuccessStatusCode();
                    await using var source = await response.Content.ReadAsStreamAsync(ct);
                    await using var sink = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[1 << 16];
                    long received = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, ct)) > 0)
                    {
                        await sink.WriteAsync(buffer.AsMemory(0, read), ct);
                        hash.AppendData(buffer, 0, read);
                        received += read;
                        progress.Report(before + received);
                    }

                    var sha = Convert.ToHexStringLower(hash.GetHashAndReset());
                    if (!string.Equals(sha, file.Sha256, StringComparison.OrdinalIgnoreCase) || received != file.Bytes)
                    {
                        throw new InvalidDataException($"{file.Name} arrived with other content than expected ({received} bytes, SHA-256 {sha}).");
                    }
                }

                File.Move(part, target, overwrite: true);
                before += file.Bytes;
            }
            finally
            {
                File.Delete(part);
            }
        }
    }
}
