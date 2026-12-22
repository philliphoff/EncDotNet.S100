using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines.Vector.Lua;
using EncDotNet.S100.Pipelines.Vector.Portrayal;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="PortrayalLuaDataProviderFactory"/>: one data view shared by
/// every render's Part 9a host provider (S-100 Part 9a §9a-14).
/// </summary>
public sealed class PortrayalLuaDataProviderFactoryTests
{
    private static FeatureCatalogue OpenFeatureCatalogue()
    {
        using var stream = Specification.TryOpenFeatureCatalogue("S-131")
            ?? throw new InvalidOperationException("S-131 feature catalogue not bundled.");
        return FeatureCatalogueReader.Read(stream);
    }

    [Fact]
    public void Create_AppendsPostLoadScriptsAfterTheStandardShims()
    {
        var fc = OpenFeatureCatalogue();
        var factory = new PortrayalLuaDataProviderFactory(
            new GmlPortrayalDataView([], [], fc), fc, ["-- product patch"]);

        var provider = factory.Create(MarinerSettings.Default);

        var portrayal = Assert.IsType<PortrayalLuaDataProvider>(provider);
        Assert.Equal([.. PortrayalLuaShims.Standard, "-- product patch"], portrayal.PostLoadScripts);
    }

    [Fact]
    public void Create_ReturnsAFreshProviderPerRender()
    {
        var fc = OpenFeatureCatalogue();
        var factory = new PortrayalLuaDataProviderFactory(new GmlPortrayalDataView([], [], fc), fc);

        Assert.NotSame(factory.Create(MarinerSettings.Default), factory.Create(MarinerSettings.Default));
    }

    [Fact]
    public void Constructor_NullArguments_Throw()
    {
        var fc = OpenFeatureCatalogue();
        var view = new GmlPortrayalDataView([], [], fc);

        Assert.Throws<ArgumentNullException>(() => new PortrayalLuaDataProviderFactory(null!, fc));
        Assert.Throws<ArgumentNullException>(() => new PortrayalLuaDataProviderFactory(view, null!));
    }
}
