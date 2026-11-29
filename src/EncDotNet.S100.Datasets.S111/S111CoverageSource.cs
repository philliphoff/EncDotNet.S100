using EncDotNet.S100.Core;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Pipelines.Coverage;

namespace EncDotNet.S100.Datasets.S111;

/// <summary>
/// Adapts an S-111 <see cref="S111Dataset"/> to the pipeline-facing
/// <see cref="ICoverageSource"/>. Each time step in the dataset is one
/// coverage; <see cref="SelectTime"/> chooses which one is sampled.
/// </summary>
public class S111CoverageSource : ICoverageSource
{
    /// <summary>S-111 standard fill value for no-data cells.</summary>
    public const float FillValue = -9999f;

    private readonly S111Dataset _dataset;
    private int _selectedTimeIndex;

    /// <summary>
    /// Creates a coverage source over the given S-111 dataset, initially
    /// positioned at the first time step.
    /// </summary>
    /// <param name="dataset">The parsed S-111 dataset.</param>
    public S111CoverageSource(S111Dataset dataset)
    {
        _dataset = dataset;
        _selectedTimeIndex = 0;
        Spec = HdfDeclaredSpec.Resolve(dataset.DeclaredProductSpecification, "S-111");
    }

    /// <summary>The underlying parsed S-111 dataset.</summary>
    public S111Dataset Dataset => _dataset;

    /// <summary>
    /// The dataset's declared product specification, resolved from
    /// <see cref="S111Dataset.DeclaredProductSpecification"/>; the
    /// edition is default (unknown) when the file declares none.
    /// </summary>
    public SpecRef Spec { get; }

    /// <inheritdoc/>
    /// <remarks>
    /// Describes the grid of the selected time step. The value fields are
    /// <c>surfaceCurrentSpeed</c> (knots) and <c>surfaceCurrentDirection</c>
    /// (degrees true), with <see cref="FillValue"/> marking no-data cells.
    /// </remarks>
    public CoverageMetadata Metadata
    {
        get
        {
            var coverage = _dataset.Coverages[_selectedTimeIndex];
            return new CoverageMetadata
            {
                Spec = Spec,
                NativeExtent = new BoundingBox(
                    coverage.OriginLatitude,
                    coverage.OriginLongitude,
                    coverage.OriginLatitude + coverage.SpacingLatitudinal * coverage.NumPointsLatitudinal,
                    coverage.OriginLongitude + coverage.SpacingLongitudinal * coverage.NumPointsLongitudinal),
                GridMetadata = new GridMetadata
                {
                    NumRows = coverage.NumPointsLatitudinal,
                    NumColumns = coverage.NumPointsLongitudinal,
                    OriginLatitude = coverage.OriginLatitude,
                    OriginLongitude = coverage.OriginLongitude,
                    SpacingLatitudinal = coverage.SpacingLatitudinal,
                    SpacingLongitudinal = coverage.SpacingLongitudinal,
                },
                HorizontalCRS = _dataset.HorizontalCRS?.ToString() ?? "EPSG:4326",
                VerticalDatum = "MSL",
                NoDataValue = FillValue,
                ValueFields =
                [
                    new CoverageValueField
                    {
                        Name = "surfaceCurrentSpeed",
                        Type = CoverageValueType.Float,
                        Units = "knots",
                        FillValue = FillValue,
                    },
                    new CoverageValueField
                    {
                        Name = "surfaceCurrentDirection",
                        Type = CoverageValueType.Float,
                        Units = "degrees",
                        FillValue = FillValue,
                    },
                ]
            };
        }
    }

    /// <summary>
    /// Returns a new source over the same dataset, positioned at the time
    /// step <see cref="SelectTime"/> would choose for <paramref name="time"/>.
    /// This source's own selection is left as it is.
    /// </summary>
    /// <remarks>
    /// The copy shares the decoded grids and costs one small object, so a
    /// caller that samples one time while another thread renders this source
    /// at another time (a pick in one map pane during a render of a second
    /// pane) can use it instead of serialising select-then-sample.
    /// </remarks>
    /// <param name="time">The requested time.</param>
    /// <returns>A source positioned at the step nearest <paramref name="time"/>.</returns>
    public S111CoverageSource AtTime(DateTime time)
    {
        var source = new S111CoverageSource(_dataset);
        source.SelectTime(time);
        return source;
    }

    /// <inheritdoc/>
    /// <remarks>One entry per time step, in dataset order.</remarks>
    public IReadOnlyList<DateTime> AvailableTimes =>
        _dataset.Coverages.Select(c => c.TimePoint).ToList();

    /// <inheritdoc/>
    /// <remarks>
    /// Selects the time step that matches <paramref name="time"/> exactly, or
    /// otherwise the nearest one.
    /// </remarks>
    public void SelectTime(DateTime time)
    {
        for (int i = 0; i < _dataset.Coverages.Count; i++)
        {
            if (_dataset.Coverages[i].TimePoint == time)
            {
                _selectedTimeIndex = i;
                return;
            }
        }

        // Find the nearest time step
        int closest = 0;
        var minDiff = TimeSpan.MaxValue;
        for (int i = 0; i < _dataset.Coverages.Count; i++)
        {
            var diff = (_dataset.Coverages[i].TimePoint - time).Duration();
            if (diff < minDiff)
            {
                minDiff = diff;
                closest = i;
            }
        }

        _selectedTimeIndex = closest;
    }

    /// <inheritdoc/>
    /// <remarks>Samples the time step chosen by <see cref="SelectTime"/>.</remarks>
    public SampledCoverage Sample(GridRegion region, CancellationToken cancellationToken = default)
    {
        var coverage = _dataset.Coverages[_selectedTimeIndex];
        var values = coverage.Values;
        int gridRows = coverage.NumPointsLatitudinal;
        int gridCols = coverage.NumPointsLongitudinal;

        var (rowStart, rowEnd, colStart, colEnd) =
            region.Resolve(gridRows, gridCols);

        var rows = DivideRoundUp(rowEnd - rowStart, region.RowStride);
        var cols = DivideRoundUp(colEnd - colStart, region.ColStride);

        // Flat row-major storage (PR-F).
        var speed = new float[rows * cols];
        var direction = new float[rows * cols];

        for (int r = 0; r < rows; r++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int dstRowBase = r * cols;
            int srcRowBase = (rowStart + r * region.RowStride) * gridCols + colStart;
            for (int c = 0; c < cols; c++)
            {
                int srcIdx = srcRowBase + c * region.ColStride;
                speed[dstRowBase + c] = values[srcIdx].Speed;
                direction[dstRowBase + c] = values[srcIdx].Direction;
            }
        }

        return new SampledCoverage
        {
            Region = region,
            Metadata = new GridMetadata
            {
                NumRows = rows,
                NumColumns = cols,
                OriginLatitude = coverage.OriginLatitude + rowStart * coverage.SpacingLatitudinal,
                OriginLongitude = coverage.OriginLongitude + colStart * coverage.SpacingLongitudinal,
                SpacingLatitudinal = coverage.SpacingLatitudinal * region.RowStride,
                SpacingLongitudinal = coverage.SpacingLongitudinal * region.ColStride,
            },
            Values = new Dictionary<string, float[]>
            {
                ["surfaceCurrentSpeed"] = speed,
                ["surfaceCurrentDirection"] = direction,
            },
        };
    }

    private static int DivideRoundUp(int value, int divisor) =>
        (value + divisor - 1) / divisor;
}
