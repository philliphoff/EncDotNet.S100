using System.Text;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Enforces per-add-in secret and environment-variable boundaries so one add-in
/// can never read another add-in's stored secrets or arbitrary host environment
/// variables.
/// </summary>
public static class AddinSecretScope
{
    /// <summary>Prefix shared by all generic add-in secrets in the host secret store.</summary>
    public const string SecretStorePrefix = "addin.";

    /// <summary>Returns the secret-store namespace prefix owned by <paramref name="addinId"/>.</summary>
    /// <param name="addinId">The add-in's manifest identifier.</param>
    public static string SecretPrefix(string addinId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        return $"{SecretStorePrefix}{addinId.Trim()}.";
    }

    /// <summary>Returns the secret-store key for one option of <paramref name="addinId"/>.</summary>
    /// <param name="addinId">The add-in's manifest identifier.</param>
    /// <param name="optionName">The option name declared in <c>addin.json</c>.</param>
    public static string SecretName(string addinId, string optionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        ArgumentException.ThrowIfNullOrWhiteSpace(optionName);
        return $"{SecretPrefix(addinId)}{optionName.Trim()}";
    }

    /// <summary>
    /// Whether <paramref name="secretName"/> belongs strictly to <paramref name="addinId"/>'s
    /// secret namespace (<c>addin.&lt;id&gt;.&lt;option&gt;</c>).
    /// </summary>
    /// <param name="addinId">The add-in's manifest identifier.</param>
    /// <param name="secretName">The secret name (without the <c>sc-secret:</c> scheme prefix).</param>
    public static bool IsOwnedSecretName(string addinId, string? secretName)
    {
        if (string.IsNullOrWhiteSpace(addinId) || string.IsNullOrWhiteSpace(secretName))
        {
            return false;
        }

        var prefix = SecretPrefix(addinId);
        return secretName.Length > prefix.Length
            && secretName.StartsWith(prefix, StringComparison.Ordinal)
            && !secretName.Contains("..", StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether <paramref name="value"/> is a <c>sc-secret:</c> reference belonging
    /// strictly to <paramref name="addinId"/>.
    /// </summary>
    /// <param name="addinId">The add-in's manifest identifier.</param>
    /// <param name="value">A candidate option value.</param>
    public static bool IsOwnedSecretReference(string addinId, string? value) =>
        SecretReference.NameOf(value) is { } name && IsOwnedSecretName(addinId, name);

    /// <summary>
    /// Returns the deterministic host-scoped environment variable name that may
    /// supply <paramref name="optionName"/> for <paramref name="addinId"/>
    /// (<c>S100_ADDIN_&lt;ID&gt;_&lt;OPTION&gt;</c>). Manifests cannot pick
    /// arbitrary environment variable names.
    /// </summary>
    /// <param name="addinId">The add-in's manifest identifier.</param>
    /// <param name="optionName">The option name declared in <c>addin.json</c>.</param>
    public static string ScopedEnvironmentVariable(string addinId, string optionName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(addinId);
        ArgumentException.ThrowIfNullOrWhiteSpace(optionName);
        return $"{AddinCapabilities.ScopedEnvironmentVariablePrefix}{NormalizeToken(addinId)}_{NormalizeToken(optionName)}";
    }

    /// <summary>
    /// Builds the configuration dictionary sent to a local add-in:
    /// <list type="number">
    ///   <item>Non-secret defaults declared in <paramref name="manifestFile"/>.</item>
    ///   <item>Saved user options, resolving <c>sc-secret:</c> references ONLY when they belong to <paramref name="manifestFile"/>'s own secret scope.</item>
    ///   <item>Host-scoped environment overrides (<c>S100_ADDIN_&lt;ID&gt;_&lt;OPTION&gt;</c>) for secret options declared in <paramref name="manifestFile"/>.</item>
    /// </list>
    /// </summary>
    /// <param name="manifestFile">The static add-in manifest.</param>
    /// <param name="savedOptions">The user's saved options (may contain <c>sc-secret:</c> references).</param>
    /// <param name="readSecret">Reads a secret by name from the host secret store.</param>
    /// <param name="readEnvironment">Reads an environment variable from the host environment.</param>
    /// <param name="allowLegacySecretName">
    /// Optional predicate allowing a specific legacy secret name owned by this
    /// add-in (for example during migration from pre-scoped secret names).
    /// </param>
    public static Dictionary<string, string> ResolveConfig(
        AddinManifestFile manifestFile,
        IReadOnlyDictionary<string, string>? savedOptions,
        Func<string, string?>? readSecret = null,
        Func<string, string?>? readEnvironment = null,
        Func<string, bool>? allowLegacySecretName = null)
    {
        ArgumentNullException.ThrowIfNull(manifestFile);
        var config = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (name, value) in AddinOptionSchemaMapper.ToDefaultOptions(manifestFile))
        {
            config[name] = value;
        }

        if (savedOptions is not null)
        {
            foreach (var (name, value) in savedOptions)
            {
                if (SecretReference.IsReference(value))
                {
                    if (SecretReference.NameOf(value) is { } secretName
                        && (IsOwnedSecretName(manifestFile.Id, secretName)
                            || allowLegacySecretName?.Invoke(secretName) == true)
                        && readSecret?.Invoke(secretName) is { } secret
                        && !string.IsNullOrWhiteSpace(secret))
                    {
                        config[name] = secret;
                    }
                }
                else
                {
                    config[name] = value;
                }
            }
        }

        if (readEnvironment is not null)
        {
            foreach (var option in manifestFile.Options)
            {
                if (option.Kind != SourceOptionKind.Secret)
                {
                    continue;
                }

                var variable = ScopedEnvironmentVariable(manifestFile.Id, option.Name);
                if (readEnvironment(variable) is { } envValue && !string.IsNullOrWhiteSpace(envValue))
                {
                    config[option.Name] = envValue.Trim();
                }
            }
        }

        return config;
    }

    private static string NormalizeToken(string text)
    {
        var sb = new StringBuilder(text.Length);
        var previousUnderscore = false;
        foreach (var ch in text.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToUpperInvariant(ch));
                previousUnderscore = false;
            }
            else if (!previousUnderscore && sb.Length > 0)
            {
                sb.Append('_');
                previousUnderscore = true;
            }
        }

        return sb.ToString().TrimEnd('_');
    }
}
