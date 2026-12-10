namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The tabs of the Datasets panel's pinned dataset inspector, in the order
/// they appear (the value is the tab's index). Findings are in the bottom
/// dock's Validation tab (validation-findings-ux D14), not here.
/// </summary>
internal enum DatasetInspectorTab
{
    /// <summary>The Dataset tab: spec, time, validation counts and dataset-wide settings.</summary>
    Dataset = 0,

    /// <summary>The Layers tab: the dataset's sub-layers.</summary>
    Layers = 1,
}
