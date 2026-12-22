using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EncDotNet.S100.Addins.Protocol.V1;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// Writes an add-in's <c>addin.json</c> from the manifest it reports in
/// <c>GetManifest</c>, and compares an existing <c>addin.json</c> with it.
/// The field names and option kinds are those the host's <c>AddinManifestFile</c> reads.
/// </summary>
internal static class AddinManifestJson
{
    /// <summary>The manifest's file name, beside the add-in's program.</summary>
    public const string FileName = "addin.json";

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = true,
        // The same bytes on every operating system, so an unchanged build keeps its fingerprint.
        NewLine = "\n",
        // Keep non-ASCII names and descriptions readable; the file isn't embedded in HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Write(AddinManifest manifest, string? publisher, string executable, IReadOnlyList<string> arguments)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, WriterOptions))
        {
            json.WriteStartObject();
            json.WriteString("id", manifest.Id);
            json.WriteString("version", manifest.Version);
            json.WriteNumber("protocolVersion", manifest.ProtocolVersion);
            WriteIfSet(json, "displayName", manifest.DisplayName);
            WriteIfSet(json, "description", manifest.Description);
            WriteIfSet(json, "publisher", publisher);
            json.WriteString("executable", executable);
            json.WriteStartArray("arguments");
            foreach (var argument in arguments)
            {
                json.WriteStringValue(argument);
            }

            json.WriteEndArray();
            json.WriteStartArray("capabilities");
            foreach (var capability in manifest.Capabilities)
            {
                json.WriteStringValue(capability);
            }

            json.WriteEndArray();
            if (manifest.HostServices.Count > 0)
            {
                json.WriteStartArray("hostServices");
                foreach (var service in manifest.HostServices)
                {
                    json.WriteStringValue(service);
                }

                json.WriteEndArray();
            }

            json.WriteStartArray("options");
            foreach (var option in manifest.Options)
            {
                json.WriteStartObject();
                json.WriteString("name", option.Name);
                WriteIfSet(json, "label", option.Label);
                WriteIfSet(json, "description", option.Description);
                json.WriteString("kind", KindName(option.Kind));
                json.WriteBoolean("required", option.Required);
                if (option.Choices.Count > 0)
                {
                    json.WriteStartArray("choices");
                    foreach (var choice in option.Choices)
                    {
                        json.WriteStringValue(choice);
                    }

                    json.WriteEndArray();
                }

                if (manifest.DefaultOptions.TryGetValue(option.Name, out var defaultValue))
                {
                    json.WriteString("defaultValue", defaultValue);
                }

                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    /// <summary>
    /// The differences between an <c>addin.json</c> and the add-in's manifest,
    /// in the fields both have: everything but how the add-in is started.
    /// </summary>
    /// <param name="json">The text of the <c>addin.json</c>.</param>
    /// <param name="manifest">The manifest the add-in reports.</param>
    /// <param name="publisher">The add-in's publisher.</param>
    /// <returns>One message for each difference; empty when they agree.</returns>
    public static IReadOnlyList<string> Compare(string json, AddinManifest manifest, string? publisher)
    {
        var differences = new List<string>();
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return [$"{FileName} isn't valid JSON: {ex.Message}"];
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return [$"{FileName} isn't a JSON object."];
            }

            CompareText(differences, "id", String(root, "id"), manifest.Id, StringComparison.OrdinalIgnoreCase);
            CompareText(differences, "version", String(root, "version"), manifest.Version);
            CompareText(differences, "displayName", String(root, "displayName"), manifest.DisplayName);
            CompareText(differences, "description", String(root, "description"), manifest.Description);
            CompareText(differences, "publisher", String(root, "publisher"), publisher);
            CompareSet(differences, "capabilities", Strings(root, "capabilities"), [.. manifest.Capabilities]);
            CompareSet(differences, "hostServices", Strings(root, "hostServices"), [.. manifest.HostServices]);

            var fileOptions = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (root.TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Array)
            {
                foreach (var option in options.EnumerateArray())
                {
                    if (String(option, "name") is { } name)
                    {
                        fileOptions[name] = option;
                    }
                }
            }

            foreach (var option in manifest.Options)
            {
                if (!fileOptions.Remove(option.Name, out var fileOption))
                {
                    differences.Add($"option '{option.Name}' is missing from {FileName}.");
                    continue;
                }

                var prefix = $"option '{option.Name}' ";
                CompareText(differences, prefix + "label", String(fileOption, "label"), option.Label);
                CompareText(differences, prefix + "description", String(fileOption, "description"), option.Description);
                CompareText(differences, prefix + "kind", NormalizeKind(String(fileOption, "kind")), KindName(option.Kind));
                var required = fileOption.TryGetProperty("required", out var requiredElement) && requiredElement.ValueKind == JsonValueKind.True;
                if (required != option.Required)
                {
                    differences.Add($"{prefix}required is {Lower(required)} in {FileName} but {Lower(option.Required)} in the add-in.");
                }

                CompareSet(differences, prefix + "choices", Strings(fileOption, "choices"), [.. option.Choices]);
                CompareText(
                    differences,
                    prefix + "defaultValue",
                    String(fileOption, "defaultValue"),
                    manifest.DefaultOptions.TryGetValue(option.Name, out var defaultValue) ? defaultValue : null);
            }

            foreach (var name in fileOptions.Keys)
            {
                differences.Add($"option '{name}' is in {FileName} but not in the add-in.");
            }
        }

        return differences;
    }

    internal static string KindName(OptionKind kind) => kind switch
    {
        OptionKind.Secret => "secret",
        OptionKind.Boolean => "boolean",
        OptionKind.Integer => "integer",
        OptionKind.Number => "number",
        OptionKind.Duration => "duration",
        OptionKind.Url => "url",
        OptionKind.Choice => "choice",
        _ => "text",
    };

    // The host's aliases for each kind, as AddinManifestFile reads them.
    private static string NormalizeKind(string? kind) => kind?.Trim().ToLowerInvariant() switch
    {
        null or "" or "text" or "string" => "text",
        "secret" or "password" => "secret",
        "boolean" or "bool" => "boolean",
        "integer" or "int" => "integer",
        "number" or "double" or "float" => "number",
        "url" or "uri" => "url",
        "choice" or "enum" => "choice",
        { } other => other,
    };

    private static void WriteIfSet(Utf8JsonWriter json, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            json.WriteString(name, value);
        }
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static List<string> Strings(JsonElement element, string name)
    {
        var result = new List<string>();
        if (element.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } text)
                {
                    result.Add(text);
                }
            }
        }

        return result;
    }

    private static void CompareText(List<string> differences, string field, string? fileValue, string? addinValue, StringComparison comparison = StringComparison.Ordinal)
    {
        var file = string.IsNullOrWhiteSpace(fileValue) ? null : fileValue.Trim();
        var addin = string.IsNullOrWhiteSpace(addinValue) ? null : addinValue.Trim();
        if (!string.Equals(file, addin, comparison))
        {
            differences.Add($"{field} is {Quote(file)} in {FileName} but {Quote(addin)} in the add-in.");
        }
    }

    private static void CompareSet(List<string> differences, string field, List<string> fileValues, List<string> addinValues)
    {
        var file = fileValues.Order(StringComparer.Ordinal).ToList();
        var addin = addinValues.Order(StringComparer.Ordinal).ToList();
        if (!file.SequenceEqual(addin, StringComparer.Ordinal))
        {
            differences.Add($"{field} are [{string.Join(", ", file)}] in {FileName} but [{string.Join(", ", addin)}] in the add-in.");
        }
    }

    private static string Quote(string? value) => value is null ? "missing" : string.Create(CultureInfo.InvariantCulture, $"'{value}'");

    private static string Lower(bool value) => value ? "true" : "false";
}
