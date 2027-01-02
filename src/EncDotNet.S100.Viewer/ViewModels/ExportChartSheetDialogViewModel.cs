using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>A selectable sheet dimension and DPI preset in <see cref="ExportChartSheetDialogViewModel"/>.</summary>
internal sealed record ChartSheetSizePreset(string Label, int Width, int Height, float Dpi)
{
    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>
/// View-model for the Export Chart Sheet dialog: lets the user choose PDF or
/// PNG format, sheet dimensions/DPI, title, optional magnetic variation, and
/// surround elements (compass rose, scale bar, title block), then writes the
/// rendered sheet to disk.
/// </summary>
internal sealed class ExportChartSheetDialogViewModel : ViewModelBase
{
    private readonly IChartSheetExportService _exporter;
    private readonly Func<string, string, Task<string?>> _pickSaveFileAsync;
    private readonly Action<ExportChartSheetDialogViewModel> _close;
    private readonly Action<string>? _onExported;
    private readonly ChartSheetDefaults _defaults;

    private ChartSheetExportFormat _selectedFormat = ChartSheetExportFormat.Pdf;
    private string _title;
    private ChartSheetSizePreset _selectedSizePreset;
    private string _magneticVariationText;
    private bool _showCompassRose = true;
    private bool _showScaleBar = true;
    private bool _showTitleBlock = true;
    private bool _isExporting;
    private string? _errorMessage;

    /// <summary>Creates the dialog view-model pre-populated from the current map view.</summary>
    public ExportChartSheetDialogViewModel(
        IChartSheetExportService exporter,
        Func<string, string, Task<string?>> pickSaveFileAsync,
        Action<ExportChartSheetDialogViewModel> close,
        Action<string>? onExported = null)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        ArgumentNullException.ThrowIfNull(pickSaveFileAsync);
        ArgumentNullException.ThrowIfNull(close);

        _exporter = exporter;
        _pickSaveFileAsync = pickSaveFileAsync;
        _close = close;
        _onExported = onExported;

        _defaults = exporter.SuggestDefaults();
        _title = _defaults.SuggestedTitle;
        _magneticVariationText = _defaults.MagneticVariationDegrees is { } mv
            ? mv.ToString("0.##", CultureInfo.InvariantCulture)
            : string.Empty;

        SizePresets =
        [
            new(Strings.ExportChartSheet_SizeLetter, 2200, 1700, 200f),
            new(Strings.ExportChartSheet_SizeStandard, 1600, 1200, 150f),
            new(Strings.ExportChartSheet_SizeWidescreen, 1920, 1080, 150f),
            new(Strings.ExportChartSheet_SizePoster, 3300, 2550, 300f),
        ];
        _selectedSizePreset = SizePresets[0];

        ExportCommand = new AsyncRelayCommand(ExportAsync, () => !IsExporting);
        CancelCommand = new RelayCommand(() => _close(this));
    }

    /// <summary>Available sheet size and DPI presets.</summary>
    public IReadOnlyList<ChartSheetSizePreset> SizePresets { get; }

    /// <summary>Selected output format (PDF or PNG).</summary>
    public ChartSheetExportFormat SelectedFormat
    {
        get => _selectedFormat;
        set
        {
            if (SetProperty(ref _selectedFormat, value))
            {
                OnPropertyChanged(nameof(IsFormatPdf));
                OnPropertyChanged(nameof(IsFormatPng));
            }
        }
    }

    /// <summary>True when PDF format is selected.</summary>
    public bool IsFormatPdf
    {
        get => _selectedFormat == ChartSheetExportFormat.Pdf;
        set
        {
            if (value) SelectedFormat = ChartSheetExportFormat.Pdf;
        }
    }

    /// <summary>True when PNG format is selected.</summary>
    public bool IsFormatPng
    {
        get => _selectedFormat == ChartSheetExportFormat.Png;
        set
        {
            if (value) SelectedFormat = ChartSheetExportFormat.Png;
        }
    }

    /// <summary>Chart title displayed in the title cartouche.</summary>
    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    /// <summary>Selected sheet size and DPI preset.</summary>
    public ChartSheetSizePreset SelectedSizePreset
    {
        get => _selectedSizePreset;
        set => SetProperty(ref _selectedSizePreset, value);
    }

    /// <summary>Optional magnetic variation in degrees (east positive, west negative).</summary>
    public string MagneticVariationText
    {
        get => _magneticVariationText;
        set
        {
            if (SetProperty(ref _magneticVariationText, value))
                ErrorMessage = null;
        }
    }

    /// <summary>Whether to draw the INT 1 compass rose.</summary>
    public bool ShowCompassRose
    {
        get => _showCompassRose;
        set => SetProperty(ref _showCompassRose, value);
    }

    /// <summary>Whether to draw the dual-unit scale bar.</summary>
    public bool ShowScaleBar
    {
        get => _showScaleBar;
        set => SetProperty(ref _showScaleBar, value);
    }

    /// <summary>Whether to draw the framed title and metadata block.</summary>
    public bool ShowTitleBlock
    {
        get => _showTitleBlock;
        set => SetProperty(ref _showTitleBlock, value);
    }

    /// <summary>True while an export is running.</summary>
    public bool IsExporting
    {
        get => _isExporting;
        private set
        {
            if (SetProperty(ref _isExporting, value))
            {
                OnPropertyChanged(nameof(ExportButtonLabel));
                ((AsyncRelayCommand)ExportCommand).NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>Label shown on the primary Export button.</summary>
    public string ExportButtonLabel => IsExporting
        ? Strings.ExportChartSheet_ExportingButton
        : Strings.ExportChartSheet_ConfirmButton;

    /// <summary>Validation or export error message, or <see langword="null"/> when none.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    /// <summary>True when <see cref="ErrorMessage"/> is non-empty.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(_errorMessage);

    /// <summary>Prompts for a destination file and exports the chart sheet.</summary>
    public ICommand ExportCommand { get; }

    /// <summary>Closes the dialog without exporting.</summary>
    public ICommand CancelCommand { get; }

    private async Task ExportAsync()
    {
        ErrorMessage = null;

        double? magVar = null;
        if (!string.IsNullOrWhiteSpace(MagneticVariationText))
        {
            if (!double.TryParse(MagneticVariationText.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                || !double.IsFinite(parsed)
                || parsed < -180.0
                || parsed > 180.0)
            {
                ErrorMessage = Strings.ExportChartSheet_MagVarInvalid;
                return;
            }

            magVar = parsed;
        }

        var extension = SelectedFormat == ChartSheetExportFormat.Pdf ? ".pdf" : ".png";
        var suggestedFile = _defaults.SuggestedFileNameBase + extension;
        var destination = await _pickSaveFileAsync(suggestedFile, extension).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(destination))
            return;

        // Honour explicit .pdf / .png extension chosen in the save picker.
        var effectiveFormat = Path.GetExtension(destination).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            ? ChartSheetExportFormat.Pdf
            : Path.GetExtension(destination).Equals(".png", StringComparison.OrdinalIgnoreCase)
                ? ChartSheetExportFormat.Png
                : SelectedFormat;

        IsExporting = true;
        try
        {
            // Keep auto-extracted year/annual change if the user didn't edit the variation value.
            var useDefaultMagMeta = magVar is not null
                && _defaults.MagneticVariationDegrees is { } defaultMag
                && Math.Abs(magVar.Value - defaultMag) < 1e-6;

            var request = new ChartSheetExportRequest(
                Format: effectiveFormat,
                Width: SelectedSizePreset.Width,
                Height: SelectedSizePreset.Height,
                Dpi: SelectedSizePreset.Dpi,
                Title: string.IsNullOrWhiteSpace(Title) ? null : Title.Trim(),
                Subtitle: _defaults.Subtitle,
                ChartNumber: _defaults.ChartNumber,
                MagneticVariationDegrees: magVar,
                MagneticVariationYear: useDefaultMagMeta ? _defaults.MagneticVariationYear : null,
                MagneticAnnualChangeArcMinutes: useDefaultMagMeta ? _defaults.MagneticAnnualChangeArcMinutes : null,
                ShowCompassRose: ShowCompassRose,
                ShowScaleBar: ShowScaleBar,
                ShowTitleBlock: ShowTitleBlock);

            var result = await _exporter.ExportAsync(request).ConfigureAwait(true);
            if (!result.TryGetValue(out var sheet))
            {
                result.TryGetError(out var err);
                ErrorMessage = string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.ExportChartSheet_Failed,
                    err?.Message ?? string.Empty);
                return;
            }

            var directory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);
            await File.WriteAllBytesAsync(destination, sheet!.Bytes).ConfigureAwait(true);

            _close(this);
            _onExported?.Invoke(destination);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            ErrorMessage = string.Format(CultureInfo.CurrentCulture, Strings.ExportChartSheet_Failed, ex.Message);
        }
        finally
        {
            IsExporting = false;
        }
    }
}
