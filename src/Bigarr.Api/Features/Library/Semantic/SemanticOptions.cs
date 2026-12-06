namespace Bigarr.Api.Features.Library.Semantic;

/// <summary>
/// Bound from <c>Bigarr:Semantic</c>. Search by description reads the films and series by what their overview says,
/// with a small multilingual model (multilingual-e5-small, MIT) downloaded when the feature is turned on. The defaults
/// name one revision of each file and its hash: a mirror may serve them from elsewhere, but the same bytes.
/// </summary>
public sealed class SemanticOptions
{
    public const string Section = "Bigarr:Semantic";

    public string ModelUrl { get; set; } =
        "https://huggingface.co/Xenova/multilingual-e5-small/resolve/761b726dd34fb83930e26aab4e9ac3899aa1fa78/onnx/model_quantized.onnx";

    public string ModelSha256 { get; set; } = "f80102d3f2a1229f387d3c81909990d8945513e347b0eab049f7de3c6f98c193";

    public long ModelBytes { get; set; } = 118_308_185;

    public string TokenizerUrl { get; set; } =
        "https://huggingface.co/intfloat/multilingual-e5-small/resolve/614241f622f53c4eeff9890bdc4f31cfecc418b3/sentencepiece.bpe.model";

    public string TokenizerSha256 { get; set; } = "cfc8146abe2a0488e9e2a0c56de7952f7c11ab059eca145a0a727afce0db2865";

    public long TokenizerBytes { get; set; } = 5_069_051;

    /// <summary>
    /// How far above the library's average a film must score, in standard deviations, to be shown. Queries with no right
    /// answer in a library of 180 titles topped out near 2.9; the right answers scored 3 and more.
    /// </summary>
    public double MinStandout { get; set; } = 3.0;

    /// <summary>How long a pass queued by an event waits, so an import of a hundred films is read in one pass.</summary>
    public TimeSpan EventDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Threads one embedding may use; 0 takes half the processors, at most four.</summary>
    public int Threads { get; set; }

    public IReadOnlyList<ModelFile> Files =>
    [
        new(SemanticFiles.Model, ModelUrl, ModelSha256, ModelBytes),
        new(SemanticFiles.Tokenizer, TokenizerUrl, TokenizerSha256, TokenizerBytes),
    ];
}

/// <summary>One file of the model: where it comes from and the bytes it must have.</summary>
public sealed record ModelFile(string Name, string Url, string Sha256, long Bytes);

/// <summary>The feature's folder under the config directory: the model, and the index built with it.</summary>
public static class SemanticFiles
{
    public const string Folder = "semantic";

    public const string Model = "model.onnx";

    public const string Tokenizer = "sentencepiece.bpe.model";

    public const string Index = "index.bin";
}
