using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S102.Validation;

/// <summary>
/// The validation rules for an S-102 file: the generic S-158:100 Part 10c
/// checks (<see cref="S158Part100Hdf5Rules"/>) with the S-102 Ed 3.0.0 tables
/// (<see cref="S102Hdf5Profile"/>).
/// </summary>
/// <remarks>
/// The checks cover all the product had rules for, so there are no
/// <c>S102-R-*</c> rules any more; the README of this project maps the old ids
/// to the new. They read the file and not the <see cref="S102Dataset"/> model,
/// which has already normalised or refused much of what they look for.
/// </remarks>
public static class S102DatasetRules
{
    /// <summary>Runs the rules on an open S-102 file.</summary>
    /// <param name="file">The file. It must stay open until this returns.</param>
    /// <param name="context">
    /// The validation context. Its <see cref="ValidationContext.CrsTransformFactory"/>
    /// is needed to compare projected and geographic bounding boxes.
    /// </param>
    /// <returns>The report.</returns>
    public static ValidationReport ValidateFile(IHdf5File file, ValidationContext? context = null) =>
        S158Part100Hdf5Rules.Run(file, S102Hdf5Profile.Default, context);
}
