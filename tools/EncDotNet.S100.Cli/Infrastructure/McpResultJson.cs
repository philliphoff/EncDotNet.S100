using System.Text.Json;
using EncDotNet.S100.Mcp;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>Writes an MCP tool's result as the command's JSON output, indented.</summary>
internal static class McpResultJson
{
    private static readonly JsonSerializerOptions Indented = new(McpJson.Options) { WriteIndented = true };

    /// <summary>The result as JSON text.</summary>
    /// <typeparam name="T">A tool result type <see cref="McpJson.TypeInfoResolver"/> knows.</typeparam>
    /// <param name="result">The result.</param>
    public static string Serialize<T>(T result) => JsonSerializer.Serialize(result, Indented.GetTypeInfo(typeof(T)));
}
