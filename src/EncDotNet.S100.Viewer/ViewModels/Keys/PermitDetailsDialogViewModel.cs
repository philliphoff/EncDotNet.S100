using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.ViewModels.Keys;

/// <summary>One dataset a permit opens.</summary>
/// <param name="Dataset">The dataset's file name.</param>
/// <param name="Product">Its product, such as S-101.</param>
/// <param name="Edition">The edition or issue date the permit is for.</param>
/// <param name="Expiry">When the permit expires for it.</param>
/// <param name="IsExpired">Whether that has passed.</param>
internal sealed record PermitDatasetRow(string Dataset, string Product, string Edition, string Expiry, bool IsExpired)
{
    /// <summary>What a screen reader announces for the row.</summary>
    public string AccessibleName => string.Join(", ", new[] { Dataset, Product, Edition, Expiry }.Where(t => t.Length > 0));
}

/// <summary>What an installed permit holds, with each dataset it opens. Keys are never shown.</summary>
internal sealed class PermitDetailsDialogViewModel : ViewModelBase
{
    private readonly IReadOnlyList<PermitDatasetRow> _all;
    private string _filter = "";

    public PermitDetailsDialogViewModel(string title, IReadOnlyList<KeysField> fields, PermitFile file, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(file);
        Title = title;
        Fields = fields;
        _all =
        [
            .. file.Groups.SelectMany(g => g.Products)
                .SelectMany(p => p.Value, (p, permit) => new PermitDatasetRow(
                    permit.FileName,
                    p.Key,
                    permit.EditionNumber is { } edition ? string.Format(CultureInfo.CurrentCulture, Strings.Keys_Permit_EditionFormat, edition)
                        : permit.IssueDate is { } issued ? PermitText.Date(issued)
                        : "",
                    PermitText.Date(permit.Expiry),
                    permit.IsExpired(today)))
                .OrderBy(r => r.Dataset, StringComparer.OrdinalIgnoreCase),
        ];
        Datasets = _all;
        CloseCommand = new RelayCommand(() => Closed?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>Raised when the dialog should close.</summary>
    public event EventHandler? Closed;

    public string Title { get; }
    public IReadOnlyList<KeysField> Fields { get; }

    /// <summary>The datasets that match <see cref="Filter"/>.</summary>
    public IReadOnlyList<PermitDatasetRow> Datasets { get; private set; }

    public string Filter
    {
        get => _filter;
        set
        {
            if (!SetProperty(ref _filter, value ?? ""))
                return;
            var text = _filter.Trim();
            Datasets = text.Length == 0 ? _all
                : [.. _all.Where(r => r.Dataset.Contains(text, StringComparison.OrdinalIgnoreCase) || r.Product.Contains(text, StringComparison.OrdinalIgnoreCase))];
            OnPropertyChanged(nameof(Datasets));
        }
    }

    public IRelayCommand CloseCommand { get; }
}
