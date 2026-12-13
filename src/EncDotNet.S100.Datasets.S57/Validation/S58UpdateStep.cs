using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Validation;

/// <summary>
/// One update file of a cell's sequence and the cell it applies to: the base
/// cell with every earlier update applied. The S-58 §3.1 checks on update
/// instructions (29, 30, 32–35) run on it, because whether a record name,
/// version or index is right depends on what the cell holds before the
/// update.
/// </summary>
/// <param name="Cell">The cell as it stands before <paramref name="Update"/> is applied.</param>
/// <param name="Update">The update file, read on its own.</param>
/// <param name="Name">The update file's name, used as the findings' dataset id.</param>
public sealed record S58UpdateStep(S57Document Cell, S57Document Update, string Name);
