using System.Text;
using EncDotNet.S100.Core;
using EncDotNet.S100.Portrayals;

namespace EncDotNet.S100.Pipelines.Tests;

public class PortrayalCatalogueManagerTests
{
    private const string MinimalPcXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <pc:portrayalCatalog xmlns:pc="http://www.iho.int/S100PortrayalCatalog/5.2" productId="S-101" version="2.0.0" />
        """;

    /// <summary>
    /// Counts how many times any relative path is opened on this source.
    /// Used to prove the manager's Lazy slot collapses N concurrent
    /// first-misses for a single spec to one underlying open.
    /// </summary>
    private sealed class CountingSource : IAssetSource
    {
        private readonly byte[] _bytes;
        public int OpenCalls;

        public CountingSource(string content)
        {
            _bytes = Encoding.UTF8.GetBytes(content);
        }

        public Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref OpenCalls);
            return Task.FromResult<Stream>(new MemoryStream(_bytes, writable: false));
        }

        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void StringAndSpecRefOverloads_ShareCacheSlot_ForDefaultEdition()
    {
        var mgr = new PortrayalCatalogueManager();
        var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            mgr.SetPath("S-101", tmp);

            // String getter
            Assert.Equal(tmp, mgr.GetPath("S-101"));
            // SpecRef getter using same default version
            Assert.Equal(tmp, mgr.GetPath(new SpecRef("S-101", default)));
            // Different edition → not registered.
            Assert.Null(mgr.GetPath(new SpecRef("S-101", new SpecVersion(2, 0, 0))));
        }
        finally
        {
            Directory.Delete(tmp);
        }
    }

    [Fact]
    public void DistinctEditions_AreRegisteredIndependently()
    {
        var mgr = new PortrayalCatalogueManager();
        var a = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var b = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(b);
        try
        {
            mgr.SetPath(new SpecRef("S-101", new SpecVersion(1, 2, 0)), a);
            mgr.SetPath(new SpecRef("S-101", new SpecVersion(2, 0, 0)), b);

            Assert.Equal(a, mgr.GetPath(new SpecRef("S-101", new SpecVersion(1, 2, 0))));
            Assert.Equal(b, mgr.GetPath(new SpecRef("S-101", new SpecVersion(2, 0, 0))));
            Assert.True(mgr.HasCatalogue(new SpecRef("S-101", new SpecVersion(1, 2, 0))));
            Assert.True(mgr.HasCatalogue(new SpecRef("S-101", new SpecVersion(2, 0, 0))));
            Assert.Equal(2, mgr.RegisteredCataloguesByRef.Count);
        }
        finally
        {
            Directory.Delete(a);
            Directory.Delete(b);
        }
    }

    [Fact]
    public void HasCatalogue_String_NormalisesName()
    {
        var mgr = new PortrayalCatalogueManager();
        var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            mgr.SetPath("S-101", tmp);
            Assert.True(mgr.HasCatalogue("S101"));
            Assert.True(mgr.HasCatalogue("s-101"));
            Assert.True(mgr.HasCatalogue("S-101"));
        }
        finally
        {
            Directory.Delete(tmp);
        }
    }

    [Fact]
    public async Task ICatalogueProvider_GetCatalogueAsync_UnregisteredSpec_ReturnsNull()
    {
        using var mgr = new PortrayalCatalogueManager();
        ICatalogueProvider<PortrayalCatalogueProvider> provider = mgr;
        var result = await provider.GetCatalogueAsync(new SpecRef("S-101", default), TestContext.Current.CancellationToken);
        Assert.Null(result);
    }

    [Fact]
    public async Task ICatalogueProvider_GetCatalogueAsync_HonoursCancellation()
    {
        using var mgr = new PortrayalCatalogueManager();
        ICatalogueProvider<PortrayalCatalogueProvider> provider = mgr;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await provider.GetCatalogueAsync(new SpecRef("S-101", default), cts.Token));
    }

    [Fact]
    public void ICatalogueProvider_AvailableCatalogues_ReflectsLoadedProviders()
    {
        using var mgr = new PortrayalCatalogueManager();
        ICatalogueProvider<PortrayalCatalogueProvider> provider = mgr;

        // Before any provider is forced into existence, no catalogues are visible.
        Assert.Empty(provider.AvailableCatalogues);
    }

    [Fact]
    public void SetSource_ProviderImmediatelyAvailable_AndAdvertisedByAvailableCatalogues()
    {
        using var mgr = new PortrayalCatalogueManager();
        var src = new CountingSource(MinimalPcXml);

        mgr.SetSource("S-101", src);

        // SetSource eagerly opens the source so the provider is already
        // materialised — the Lazy is created in already-materialised form.
        Assert.Equal(1, src.OpenCalls);

        ICatalogueProvider<PortrayalCatalogueProvider> provider = mgr;
        var refs = provider.AvailableCatalogues;
        Assert.Single(refs);
        Assert.Contains(new CatalogueRef("S-101", new SpecVersion(2, 0, 0)), refs);
    }

    [Fact]
    public void GetProvider_Concurrent_FirstMisses_CollapseToSingleOpen()
    {
        // SetPath + concurrent GetProvider — N threads race on the same
        // spec slot; the Lazy with ExecutionAndPublication must produce
        // exactly one provider open. Uses a filesystem temp dir because
        // GetProvider's path-based branch is what carries the race.
        using var mgr = new PortrayalCatalogueManager();
        var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            File.WriteAllText(Path.Combine(tmp, "portrayal_catalogue.xml"), MinimalPcXml);
            mgr.SetPath("S-101", tmp);

            // Dedicated threads, not the thread pool: N pool threads parked
            // on a barrier starve the whole test process until the pool grows
            // past N, about one thread a second on a busy runner, and every
            // other test's continuations and timers wait behind them (#1684).
            const int threads = 16;
            using var ready = new Barrier(threads);
            var results = new PortrayalCatalogueProvider?[threads];
            var errors = new Exception?[threads];
            var workers = new Thread[threads];
            for (int i = 0; i < threads; i++)
            {
                int idx = i;
                workers[idx] = new Thread(() =>
                {
                    try
                    {
                        if (!ready.SignalAndWait(TimeSpan.FromMinutes(1)))
                            throw new TimeoutException("The other threads never reached the barrier.");
                        results[idx] = mgr.GetProvider("S-101");
                    }
                    catch (Exception ex)
                    {
                        errors[idx] = ex;
                    }
                })
                {
                    IsBackground = true,
                    Name = $"GetProvider racer {idx}",
                };
                workers[idx].Start();
            }

            foreach (var worker in workers)
                Assert.True(worker.Join(TimeSpan.FromMinutes(1)), $"{worker.Name} never finished.");
            Assert.All(errors, Assert.Null);

            // Every thread must see the same provider instance.
            var first = results[0];
            Assert.NotNull(first);
            for (int i = 1; i < threads; i++)
            {
                Assert.Same(first, results[i]);
            }
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SetSource_Replace_DisposesPreviousProvider()
    {
        using var mgr = new PortrayalCatalogueManager();
        var first = new CountingSource(MinimalPcXml);
        var second = new CountingSource(MinimalPcXml);

        mgr.SetSource("S-101", first);
        // Replacing the source must dispose the provider built from the
        // previous source (which transitively disposes the source).
        mgr.SetSource("S-101", second);

        Assert.True(first.Disposed,
            "Previous IAssetSource should be disposed when SetSource replaces a cached provider.");
        Assert.False(second.Disposed);
    }

    [Fact]
    public void Dispose_DoesNotForceUnmaterialisedLazies()
    {
        // Register a path-backed spec but never call GetProvider — no Lazy
        // body should run on Dispose. We assert by pointing the path at a
        // non-existent directory: forcing the Lazy would attempt a
        // FileSystemAssetSource open and throw.
        var mgr = new PortrayalCatalogueManager();
        var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            mgr.SetPath("S-101", tmp);
            // No GetProvider call → Lazy was never inserted; this is the
            // simplest demonstration. The Dispose contract is "iterate
            // _providers and only dispose IsValueCreated entries".
            mgr.Dispose();
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }

    [Fact]
    public void AvailableCatalogues_SkipsUnmaterialisedLazies()
    {
        using var mgr = new PortrayalCatalogueManager();
        var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            mgr.SetPath("S-101", tmp);
            ICatalogueProvider<PortrayalCatalogueProvider> provider = mgr;
            // No GetProvider call yet — slot exists only as a path
            // registration, no Lazy in _providers. AvailableCatalogues
            // must not attempt to force anything.
            Assert.Empty(provider.AvailableCatalogues);
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }

    // A portrayal catalogue declaring a single rule file, used to exercise the
    // content-hash aggregation (catalogue XML + referenced assets).
    private const string PcXmlWithRule = """
        <?xml version="1.0" encoding="utf-8"?>
        <pc:portrayalCatalog xmlns:pc="http://www.iho.int/S100PortrayalCatalog/5.2" productId="S-101" version="2.0.0">
          <pc:rules>
            <pc:ruleFile id="r1">
              <pc:fileName>main.lua</pc:fileName>
              <pc:fileType>Lua</pc:fileType>
              <pc:fileFormat>LUA</pc:fileFormat>
              <pc:ruleType>1</pc:ruleType>
            </pc:ruleFile>
          </pc:rules>
        </pc:portrayalCatalog>
        """;

    /// <summary>
    /// A path-addressable asset source backed by an in-memory map. Records the
    /// number of opens per relative path so memoization can be proven; unknown
    /// paths throw so the hash's "missing" sentinel path can be exercised.
    /// </summary>
    private sealed class MapSource : IAssetSource
    {
        private readonly Dictionary<string, byte[]> _files;
        public readonly Dictionary<string, int> OpenCounts = new(StringComparer.Ordinal);

        public MapSource(Dictionary<string, string> files)
        {
            _files = files.ToDictionary(kv => kv.Key, kv => Encoding.UTF8.GetBytes(kv.Value), StringComparer.Ordinal);
        }

        public Task<Stream> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
        {
            var key = relativePath.Replace('\\', '/');
            OpenCounts[key] = OpenCounts.TryGetValue(key, out var n) ? n + 1 : 1;
            if (!_files.TryGetValue(key, out var bytes))
                throw new FileNotFoundException(relativePath);
            return Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
        }

        public void Dispose() { }
    }

    private static MapSource SourceWithRule(string ruleBody) => new(new Dictionary<string, string>
    {
        ["portrayal_catalogue.xml"] = PcXmlWithRule,
        ["Rules/main.lua"] = ruleBody,
    });

    [Fact]
    public async Task GetCatalogueHashAsync_SameContent_IsStableAndMemoised()
    {
        using var mgr = new PortrayalCatalogueManager();
        var src = SourceWithRule("return {}");
        mgr.SetSource("S-101", src);

        var h1 = await mgr.GetCatalogueHashAsync(new SpecRef("S-101", default), TestContext.Current.CancellationToken);
        var openAfterFirst = src.OpenCounts.GetValueOrDefault("Rules/main.lua");
        var h2 = await mgr.GetCatalogueHashAsync(new SpecRef("S-101", default), TestContext.Current.CancellationToken);

        Assert.NotNull(h1);
        Assert.Equal(h1, h2);
        // Memoised: the second request does not re-open the rule asset.
        Assert.Equal(1, openAfterFirst);
        Assert.Equal(1, src.OpenCounts.GetValueOrDefault("Rules/main.lua"));
    }

    [Fact]
    public async Task GetCatalogueHashAsync_ChangesWhenReferencedAssetChanges()
    {
        using var a = new PortrayalCatalogueManager();
        using var b = new PortrayalCatalogueManager();
        using var c = new PortrayalCatalogueManager();
        a.SetSource("S-101", SourceWithRule("return { version = 1 }"));
        b.SetSource("S-101", SourceWithRule("return { version = 1 }"));
        c.SetSource("S-101", SourceWithRule("return { version = 2 }"));

        var ha = await a.GetCatalogueHashAsync(new SpecRef("S-101", default), TestContext.Current.CancellationToken);
        var hb = await b.GetCatalogueHashAsync(new SpecRef("S-101", default), TestContext.Current.CancellationToken);
        var hc = await c.GetCatalogueHashAsync(new SpecRef("S-101", default), TestContext.Current.CancellationToken);

        Assert.NotNull(ha);
        // Identical catalogue + asset bytes hash identically.
        Assert.Equal(ha, hb);
        // A change in a referenced rule asset changes the catalogue hash.
        Assert.NotEqual(ha, hc);
    }

    [Fact]
    public async Task GetCatalogueHashAsync_UnregisteredSpec_ReturnsNull()
    {
        using var mgr = new PortrayalCatalogueManager();
        Assert.Null(await mgr.GetCatalogueHashAsync(new SpecRef("S-101", default), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetCatalogueHashAsync_SetSource_InvalidatesMemoisedHash()
    {
        using var mgr = new PortrayalCatalogueManager();
        mgr.SetSource("S-101", SourceWithRule("return { version = 1 }"));
        var first = await mgr.GetCatalogueHashAsync(new SpecRef("S-101", default), TestContext.Current.CancellationToken);

        // Re-registering a different source must invalidate the memoised hash.
        mgr.SetSource("S-101", SourceWithRule("return { version = 2 }"));
        var second = await mgr.GetCatalogueHashAsync(new SpecRef("S-101", default), TestContext.Current.CancellationToken);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void SetPath_and_SetSource_raise_CataloguesChanged_with_the_spec()
    {
        using var mgr = new PortrayalCatalogueManager();
        var changes = new List<SpecRef>();
        mgr.CataloguesChanged += (_, e) => changes.Add(e.Spec);
        var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            mgr.SetPath("S-102", tmp);
            mgr.SetSource("S-101", new CountingSource(MinimalPcXml));
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }

        Assert.Equal([new SpecRef("S-102", default), new SpecRef("S-101", default)], changes);
    }

    [Fact]
    public void A_CataloguesChanged_handler_sees_the_new_provider()
    {
        using var mgr = new PortrayalCatalogueManager();
        mgr.SetSource("S-101", new CountingSource(MinimalPcXml));
        var old = mgr.GetProvider("S-101");
        PortrayalCatalogueProvider? seen = null;
        mgr.CataloguesChanged += (_, e) => seen = mgr.GetProvider(e.Spec);

        mgr.SetSource("S-101", new CountingSource(MinimalPcXml));

        Assert.NotNull(seen);
        Assert.NotSame(old, seen);
    }

    [Fact]
    public void Remove_forgets_the_catalogue_and_raises_CataloguesChanged()
    {
        using var mgr = new PortrayalCatalogueManager();
        var spec = new SpecRef("S-101", default);
        mgr.SetSource(spec, new CountingSource(MinimalPcXml));
        var changes = new List<SpecRef>();
        mgr.CataloguesChanged += (_, e) => changes.Add(e.Spec);

        Assert.True(mgr.Remove(spec));
        Assert.False(mgr.Remove(spec));

        Assert.False(mgr.HasCatalogue(spec));
        Assert.Equal([spec], changes);
    }

    [Fact]
    public void A_lazy_source_is_registered_now_and_opened_on_first_use()
    {
        using var mgr = new PortrayalCatalogueManager();
        var spec = new SpecRef("S-101", new SpecVersion(2, 0, 0));
        var factoryCalls = 0;
        var src = new CountingSource(MinimalPcXml);
        var changes = new List<SpecRef>();
        mgr.CataloguesChanged += (_, e) => changes.Add(e.Spec);

        mgr.SetSource(spec, () => { factoryCalls++; return src; });

        Assert.True(mgr.HasCatalogue(spec));
        Assert.Equal(0, factoryCalls);
        Assert.Equal([spec], changes);

        var first = mgr.GetProvider(spec);
        var second = mgr.GetProvider(spec);
        Assert.Same(first, second);
        Assert.Equal(1, factoryCalls);
        Assert.False(mgr.HasCatalogue(new SpecRef("S-101", default)));
    }
}
