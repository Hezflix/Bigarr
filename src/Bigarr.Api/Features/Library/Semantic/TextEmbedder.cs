using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;

namespace Bigarr.Api.Features.Library.Semantic;

/// <summary>Turns a text into a unit vector; two texts about the same thing give vectors close to each other.</summary>
public interface ITextEmbedder : IDisposable
{
    /// <summary>Names the model and the way texts are read: an index built under another id is rebuilt.</summary>
    string ModelId { get; }

    /// <summary>What someone typed to find a film.</summary>
    float[] EmbedQuery(string text);

    /// <summary>What a film is about: its title, year, genres and overview.</summary>
    float[] EmbedPassage(string text);
}

/// <summary>Loads the model from the feature's folder. Throws when the files or the runtime cannot be loaded.</summary>
public interface ITextEmbedderLoader
{
    ITextEmbedder Load(string directory);
}

public sealed class E5EmbedderLoader(IOptions<SemanticOptions> options) : ITextEmbedderLoader
{
    public ITextEmbedder Load(string directory) => new E5Embedder(directory, options.Value.Threads);
}

/// <summary>
/// multilingual-e5-small through ONNX Runtime: XLM-R's SentencePiece tokens in, the mean of the last hidden states out,
/// normalised. e5 reads a query and a passage differently and is told which by a prefix.
/// </summary>
public sealed class E5Embedder : ITextEmbedder
{
    // The model reads 512 tokens at most; an overview rarely needs 200, and the end of a long one adds little.
    private const int MaxTokens = 256;

    private readonly InferenceSession _session;
    private readonly SentencePieceTokenizer _tokenizer;
    private readonly bool _hasTokenTypes;

    public E5Embedder(string directory, int threads)
    {
        using (var stream = File.OpenRead(Path.Combine(directory, SemanticFiles.Tokenizer)))
        {
            _tokenizer = SentencePieceTokenizer.Create(stream, false, false);
        }

        using var options = new Microsoft.ML.OnnxRuntime.SessionOptions
        {
            IntraOpNumThreads = threads > 0 ? threads : Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
            InterOpNumThreads = 1,
        };
        _session = new InferenceSession(Path.Combine(directory, SemanticFiles.Model), options);
        _hasTokenTypes = _session.InputMetadata.ContainsKey("token_type_ids");
    }

    public string ModelId => "multilingual-e5-small/q8/mean/256";

    public float[] EmbedQuery(string text) => Embed("query: " + text);

    public float[] EmbedPassage(string text) => Embed("passage: " + text);

    /// <summary>
    /// SentencePiece ids as XLM-R numbers them (fairseq's dictionary): &lt;s&gt; 0, &lt;pad&gt; 1, &lt;/s&gt; 2, &lt;unk&gt; 3,
    /// then every SentencePiece id shifted by one; SentencePiece's own unknown (0) is XLM-R's 3.
    /// </summary>
    public static long[] ModelIds(IReadOnlyList<int> pieces)
    {
        var ids = new long[pieces.Count + 2];
        ids[0] = 0;
        for (var i = 0; i < pieces.Count; i++)
        {
            ids[i + 1] = pieces[i] == 0 ? 3 : pieces[i] + 1;
        }

        ids[^1] = 2;
        return ids;
    }

    private float[] Embed(string text)
    {
        var ids = ModelIds(_tokenizer.EncodeToIds(text, MaxTokens - 2, out _, out _));
        var n = ids.Length;
        var mask = new long[n];
        Array.Fill(mask, 1L);
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids, [1, n])),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(mask, [1, n])),
        };
        if (_hasTokenTypes)
        {
            inputs.Add(NamedOnnxValue.CreateFromTensor("token_type_ids", new DenseTensor<long>(new long[n], [1, n])));
        }

        using var results = _session.Run(inputs);
        var hidden = results[0].AsTensor<float>();
        var dimensions = hidden.Dimensions[2];
        var vector = new float[dimensions];
        for (var t = 0; t < n; t++)
        {
            for (var d = 0; d < dimensions; d++)
            {
                vector[d] += hidden[0, t, d];
            }
        }

        return Vectors.Normalize(vector);
    }

    public void Dispose() => _session.Dispose();
}

public static class Vectors
{
    public static float[] Normalize(float[] vector)
    {
        var sum = 0f;
        foreach (var x in vector)
        {
            sum += x * x;
        }

        var norm = MathF.Sqrt(sum);
        if (norm > 0)
        {
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] /= norm;
            }
        }

        return vector;
    }

    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var sum = 0f;
        for (var i = 0; i < a.Length; i++)
        {
            sum += a[i] * b[i];
        }

        return sum;
    }
}
