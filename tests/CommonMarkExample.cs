using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record CommonMarkExample([property: JsonPropertyName("example")] int Number,
    [property: JsonPropertyName("section")] string Section,
    [property: JsonPropertyName("markdown")] string Markdown,
    [property: JsonPropertyName("html")] string Html)
{
    internal static readonly CommonMarkExample[] All = ReadExamples();

    private static CommonMarkExample[] ReadExamples()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "spec.json"));
        Assert.Equal("d431b29d97b6f73e69d547109cf5081578fac931e72afe95639ebe766c1b2a20", Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var examples = JsonSerializer.Deserialize<CommonMarkExample[]>(bytes)!;
        Assert.Equal(Enumerable.Range(1, 652), examples.Select(example => example.Number));
        return examples;
    }
}
