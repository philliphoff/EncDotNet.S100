namespace EncDotNet.S100.Datasets.S122.DataModel;

/// <summary>
/// One <c>rxNCode</c> complex attribute on an S-122 <c>AbstractRxN</c>
/// (<c>Regulations</c>, <c>Restrictions</c>, or <c>Recommendations</c>)
/// information type (S-122 FC 2.0.0 §rxNCode).
/// </summary>
/// <param name="CategoryOfRxN">
/// The <c>categoryOfRxN</c> code, when present (1 navigation, 2 communication,
/// 3 environmental protection, 4 wildlife protection, 5 security, …).
/// </param>
/// <param name="ActionOrActivity">
/// The <c>actionOrActivity</c> code, when present (1 navigating with a pilot,
/// …, 6 anchoring, …, 14 fishing, …).
/// </param>
/// <param name="Headline">The short summary text (<c>headline</c>), when present.</param>
public sealed record S122RxNCode(
    int? CategoryOfRxN,
    int? ActionOrActivity,
    string? Headline);
