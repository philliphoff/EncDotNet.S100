using EncDotNet.S100.Pipelines.Vector.Lua;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// The shared Lua context-parameter table (S-100 Part 9 §9-13.3.22; Part 9a
/// §9a-13), keyed by the parameter id a catalogue declares.
/// </summary>
public sealed class LuaContextParameterBindingsTests
{
    [Theory]
    [InlineData("SafetyContour")]
    [InlineData("FourShades")]
    [InlineData("TwoShades")]
    [InlineData("NationalLanguage")]
    [InlineData("PreferredLanguage")]
    [InlineData("SafetyHeight")]
    [InlineData("IgnoreScamin")]
    public void Standard_CoversS101AndS131Parameters(string id)
    {
        Assert.True(LuaContextParameterBindings.Standard.ContainsKey(id));
    }

    [Fact]
    public void All_HasOneBindingPerId()
    {
        Assert.Equal(
            LuaContextParameterBindings.Standard.Count,
            LuaContextParameterBindings.All.Select(b => b.DeclaredId).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(LuaContextParameterBindings.Standard.Count, LuaContextParameterBindings.All.Count);
    }

    [Theory]
    [InlineData(true, "false")]
    [InlineData(false, "true")]
    public void TwoShades_IsTheInverseOfFourShades(bool fourShades, string expected)
    {
        var binding = LuaContextParameterBindings.Standard["TwoShades"];
        var value = binding.ValueFactory(MarinerSettings.Default with { FourShades = fourShades });

        Assert.NotNull(value);
        Assert.Equal(expected, binding.Serialize(value));
    }
}
