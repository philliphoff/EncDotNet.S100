using System.Runtime.CompilerServices;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// Marks datasets whose content must stay in memory because it was decrypted
/// (S-100 Edition 5.2.1 Part 15): nothing derived from them, such as drawing
/// instructions, clipped geometry, scenes or tiles, may go to a disk cache.
/// </summary>
/// <remarks>
/// <c>DatasetPipelineFactory</c> marks every processor it opens from a source
/// that decrypts the dataset (<see cref="Core.IAssetSource.IsDecrypted"/>), so no
/// product's processor has to remember to. Renderers with disk caches check
/// <see cref="IsMemoryOnly"/>.
/// </remarks>
public static class DatasetPersistence
{
    private static readonly ConditionalWeakTable<IDatasetProcessor, object> MemoryOnly = new();
    private static readonly object Marker = new();

    /// <summary>Marks a processor's dataset as memory-only, for the processor's lifetime.</summary>
    /// <param name="processor">The processor.</param>
    public static void KeepInMemory(IDatasetProcessor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        MemoryOnly.AddOrUpdate(processor, Marker);
    }

    /// <summary>Whether nothing derived from the processor's dataset may be written to disk.</summary>
    /// <param name="processor">The processor.</param>
    public static bool IsMemoryOnly(IDatasetProcessor processor)
    {
        ArgumentNullException.ThrowIfNull(processor);
        return MemoryOnly.TryGetValue(processor, out _);
    }
}
