using System.Net;
using System.Security.Cryptography;
using System.Text;
using Bigarr.Api.Features.Library.Semantic;
using Microsoft.Extensions.Options;

namespace Bigarr.Api.Tests.Library;

/// <summary>
/// A file of the model under its final name is whole: the start loads whatever is there at the right size without
/// hashing it again, so a file that arrived wrong must never take that name.
/// </summary>
public sealed class ModelDownloaderTests : IDisposable
{
    private static readonly byte[] Model = Encoding.UTF8.GetBytes("the model's bytes");
    private static readonly byte[] Tokenizer = Encoding.UTF8.GetBytes("the tokenizer's bytes");

    private readonly string _directory = Directory.CreateTempSubdirectory("bigarr-model-").FullName;
    private readonly Dictionary<string, byte[]> _served = new() { ["/model"] = Model, ["/tokenizer"] = Tokenizer };

    [Fact]
    public async Task Files_with_the_right_bytes_take_their_names()
    {
        var downloader = Downloader();

        await downloader.DownloadAsync(_directory, new Progress<long>(), CancellationToken.None);

        Assert.Equal(Model, await File.ReadAllBytesAsync(Path.Combine(_directory, SemanticFiles.Model)));
        Assert.Equal(Tokenizer, await File.ReadAllBytesAsync(Path.Combine(_directory, SemanticFiles.Tokenizer)));
        Assert.True(downloader.IsInstalled(_directory));
        Assert.Empty(Directory.GetFiles(_directory, "*.part"));
    }

    [Fact]
    public async Task A_file_with_other_bytes_of_the_same_size_never_takes_its_name()
    {
        // Same length, so only the hash can tell: the size check of IsInstalled would take it as whole.
        _served["/model"] = [.. Model.Reverse()];
        var downloader = Downloader();

        await Assert.ThrowsAsync<InvalidDataException>(() => downloader.DownloadAsync(_directory, new Progress<long>(), CancellationToken.None));

        Assert.False(File.Exists(Path.Combine(_directory, SemanticFiles.Model)));
        Assert.Empty(Directory.GetFiles(_directory, "*.part"));
        Assert.False(downloader.IsInstalled(_directory));
    }

    [Fact]
    public async Task A_file_cut_short_never_takes_its_name()
    {
        _served["/tokenizer"] = Tokenizer[..5];
        var downloader = Downloader();

        await Assert.ThrowsAsync<InvalidDataException>(() => downloader.DownloadAsync(_directory, new Progress<long>(), CancellationToken.None));

        Assert.False(File.Exists(Path.Combine(_directory, SemanticFiles.Tokenizer)));
        Assert.Empty(Directory.GetFiles(_directory, "*.part"));
        Assert.False(downloader.IsInstalled(_directory));
    }

    private HttpModelDownloader Downloader() => new(new Factory(_served), Options.Create(new SemanticOptions
    {
        ModelUrl = "http://model.test/model",
        ModelSha256 = Convert.ToHexStringLower(SHA256.HashData(Model)),
        ModelBytes = Model.Length,
        TokenizerUrl = "http://model.test/tokenizer",
        TokenizerSha256 = Convert.ToHexStringLower(SHA256.HashData(Tokenizer)),
        TokenizerBytes = Tokenizer.Length,
    }));

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private sealed class Factory(Dictionary<string, byte[]> served) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Server(served));
    }

    private sealed class Server(Dictionary<string, byte[]> served) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(served[request.RequestUri!.AbsolutePath]) });
    }
}
