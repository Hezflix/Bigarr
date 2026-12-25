namespace Bigarr.Api.Infrastructure.Persistence;

/// <summary>SQLite's JSON functions for queries: they read one value of a <see cref="JsonConversion"/> column without parsing the rest in .NET.</summary>
public static class JsonFunctions
{
    /// <summary><c>json_extract(json, path)</c>. A mapped column is passed as its text: <c>(string?)(object?)f.MediaInfo</c>.</summary>
    public static string? JsonExtract(string? json, string path) => throw new InvalidOperationException("Only usable in a database query.");

    /// <summary>The path of a property as <see cref="JsonConversion"/> writes its name; give it with <c>nameof</c>.</summary>
    public static string PathOf(string property) => $"$.{JsonConversion.Options.PropertyNamingPolicy!.ConvertName(property)}";
}
