using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.S57.Validation;

public static partial class S58Rules
{
    /// <summary>
    /// How many of the live IHO S-58 Ed 8.0.0 checks (§3.1–§3.5) the packs
    /// in this class implement, by class (Critical, Error, Warning).
    /// </summary>
    /// <remarks>
    /// A check counts once whichever pack runs it: <see cref="Default"/>,
    /// <see cref="ExchangeSetRules"/>, <see cref="UpdateStepRules"/>,
    /// <see cref="UpdateFileRules"/> or <see cref="EncodingRules"/>. Built on
    /// first use.
    /// </remarks>
    public static ValidationCatalogueCoverage CheckCoverage
        => LazyInitializer.EnsureInitialized(ref _checkCoverage, () => new ValidationCatalogueCoverage(
            Standard,
            Edition,
            nameof(S58Rules),
            S58Checks.All.Select(c => (c.Id, Severity(c.Class))),
            Default.Rules.Select(r => r.SourceCheck)
                .Concat(ExchangeSetRules.Rules.Select(r => r.SourceCheck))
                .Concat(UpdateStepRules.Rules.Select(r => r.SourceCheck))
                .Concat(UpdateFileRules.Rules.Select(r => r.SourceCheck))
                .Concat(EncodingRules.Rules.Select(r => r.SourceCheck))
                .OfType<ValidationCheckReference>()
                .Where(c => c.Standard == Standard)
                .Select(c => c.CheckId)));

    private static ValidationCatalogueCoverage? _checkCoverage;
}
