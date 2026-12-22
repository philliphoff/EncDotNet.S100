using EncDotNet.S100.Scripting;

namespace EncDotNet.S100.Core.Tests.Portrayal;

/// <summary>An <see cref="ILuaContext"/> that keeps the globals a host registers, so tests can call them.</summary>
internal sealed class HostFunctionCapture : ILuaContext
{
    public Dictionary<string, object?> Globals { get; } = new(StringComparer.Ordinal);

    public T Get<T>(string name) where T : Delegate => (T)(Globals[name] ?? throw new KeyNotFoundException(name));

    public void Execute(string source)
    {
    }

    public void SetModuleLoader(Func<string, string?> loader)
    {
    }

    public void SetGlobal(string name, object? value) => Globals[name] = value;

    public object? GetGlobal(string name) => Globals.GetValueOrDefault(name);

    public object? Call(string functionName, params object?[] args) => null;

    public object?[] CallMultiReturn(string functionName, params object?[] args) => [];

    public string DescribeError(Exception exception) => exception.Message;

    public void Dispose()
    {
    }
}
