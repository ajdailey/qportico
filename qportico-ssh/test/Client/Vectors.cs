using System.Text.Json;

namespace QPortico.Ssh.Tests.Client;

/// <summary>Published test vectors; <c>TESTING.md</c> names their sources.</summary>
internal static class Vectors
{
    /// <summary>Reads a file of <c>data/vectors</c>.</summary>
    internal static IReadOnlyList<JsonElement> Load(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "data", "vectors", $"{name}.json");
        using var file = JsonDocument.Parse(File.ReadAllBytes(path));
        return [.. file.RootElement.EnumerateArray().Select(test => test.Clone())];
    }

    /// <summary>Reads a value in hexadecimal digits.</summary>
    internal static byte[] Hex(this JsonElement test, string field) =>
        Convert.FromHexString(test.Text(field));

    internal static string Text(this JsonElement test, string field) =>
        test.GetProperty(field).GetString()!;

    internal static bool IsValid(this JsonElement test) => test.Text("result") == "valid";

    internal static bool HasFlag(this JsonElement test, string flag) =>
        test.GetProperty("flags").EnumerateArray().Any(each => each.GetString() == flag);

    /// <summary>Reads hexadecimal digits with spaces and line ends between them.</summary>
    internal static byte[] Bytes(string text) =>
        Convert.FromHexString(string.Concat(text.Where(char.IsAsciiHexDigit)));
}
