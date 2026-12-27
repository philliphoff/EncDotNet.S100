using System.Globalization;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.ProtectedData;

/// <summary>Whether a permit is made for one of the user's systems.</summary>
internal enum PermitAddressee
{
    /// <summary>It names a system in the list.</summary>
    Known,

    /// <summary>It may be for one: the permit names no system, or one of the systems has no user permit to compare.</summary>
    Possible,

    /// <summary>It names a system that isn't in the list.</summary>
    Other,
}

/// <summary>What a permit file holds, as the Add permit dialog and the Permits list describe it.</summary>
/// <param name="DataServer">Who issued it, or <see langword="null"/> when the file doesn't say.</param>
/// <param name="Issued">The latest issue date, if any.</param>
/// <param name="Products">The products it covers with how many datasets each, in product order.</param>
/// <param name="NextExpiry">The first expiry that hasn't passed, or <see langword="null"/> when all have.</param>
/// <param name="LastExpiry">The last expiry, or <see langword="null"/> when it holds no datasets.</param>
/// <param name="Addressee">Whether it's for one of the user's systems.</param>
/// <param name="System">The system it names, when that's in the list.</param>
internal sealed record PermitSummary(
    string? DataServer,
    DateOnly? Issued,
    IReadOnlyList<(string Product, int Datasets)> Products,
    DateOnly? NextExpiry,
    DateOnly? LastExpiry,
    PermitAddressee Addressee,
    ProtectedSystemReference? System)
{
    /// <summary>Describes a permit file.</summary>
    /// <param name="file">The permit.</param>
    /// <param name="systems">The user's systems.</param>
    /// <param name="hasUnnamedSystem">Whether there's another system whose user permit isn't known (from the environment).</param>
    /// <param name="today">The date to judge expiry at.</param>
    public static PermitSummary Of(
        PermitFile file, IReadOnlyList<ProtectedSystemReference> systems, bool hasUnnamedSystem, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(systems);

        var permits = file.Groups.SelectMany(g => g.Products).SelectMany(p => p.Value).ToArray();
        var upcoming = permits.Where(p => !p.IsExpired(today)).Select(p => (DateOnly?)p.Expiry).Min();
        var servers = file.Groups.Select(g => g.Header.DataServerName ?? g.Header.DataServerIdentifier)
            .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToArray();
        var addressees = file.Groups.Select(g => g.Header.UserPermit?.Trim() ?? "").ToArray();
        var named = systems.FirstOrDefault(s => s.UserPermit is { } userPermit
            && addressees.Contains(userPermit, StringComparer.OrdinalIgnoreCase));
        // As PermitStore reads it (§15-7.4.2): a system without a user permit may be the one named.
        var possible = addressees.Any(a => a.Length == 0) || hasUnnamedSystem || systems.Any(s => s.UserPermit is null);
        return new PermitSummary(
            servers.Length == 0 ? null : string.Join(", ", servers),
            file.Groups.Select(g => g.Header.IssueDate).Max(),
            [.. file.Groups.SelectMany(g => g.Products)
                .GroupBy(p => p.Key, p => p.Value.Count, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => (g.Key, g.Sum()))],
            upcoming,
            permits.Select(p => (DateOnly?)p.Expiry).Max(),
            named is not null ? PermitAddressee.Known
                : possible && (systems.Count > 0 || hasUnnamedSystem) ? PermitAddressee.Possible
                : PermitAddressee.Other,
            named);
    }

    /// <summary>"S-101: 214 datasets" for each product.</summary>
    public IEnumerable<string> ProductLines => Products.Select(p => string.Format(
        CultureInfo.CurrentCulture,
        p.Datasets == 1 ? Strings.Keys_Permit_ProductOneFormat : Strings.Keys_Permit_ProductFormat,
        p.Product, p.Datasets));
}
