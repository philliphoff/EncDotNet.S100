namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// A request on the command line to write <c>addin.json</c> and exit, instead
/// of running: <c>--write-manifest &lt;path&gt; --manifest-executable &lt;program&gt;</c>
/// and one <c>--manifest-argument &lt;argument&gt;</c> for each argument the host
/// passes. The SDK's MSBuild targets run the add-in this way after a build or
/// publish.
/// </summary>
internal sealed record AddinManifestRequest(string Path, string Executable, IReadOnlyList<string> Arguments)
{
    public const string WriteArgument = "--write-manifest";
    public const string ExecutableArgument = "--manifest-executable";
    public const string ArgumentArgument = "--manifest-argument";

    public static AddinManifestRequest? Parse(IReadOnlyList<string> args)
    {
        string? path = null;
        string? executable = null;
        var arguments = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var name = args[i];
            if (name is not (WriteArgument or ExecutableArgument or ArgumentArgument))
            {
                continue;
            }

            if (i + 1 >= args.Count)
            {
                throw new ArgumentException($"{name} needs a value.", nameof(args));
            }

            var value = args[++i];
            switch (name)
            {
                case WriteArgument:
                    path = value;
                    break;
                case ExecutableArgument:
                    executable = value;
                    break;
                default:
                    arguments.Add(value);
                    break;
            }
        }

        if (path is null)
        {
            return executable is null && arguments.Count == 0
                ? null
                : throw new ArgumentException($"{ExecutableArgument} and {ArgumentArgument} need {WriteArgument}.", nameof(args));
        }

        return string.IsNullOrWhiteSpace(executable)
            ? throw new ArgumentException($"{WriteArgument} needs {ExecutableArgument}.", nameof(args))
            : new AddinManifestRequest(path, executable, arguments);
    }
}
