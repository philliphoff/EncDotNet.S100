using EncDotNet.S100.Navigation;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Watch;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Watch;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>Compliance violations and alerts in words, for the Watch panel, notifications, TRAFFIC cell, and traffic log.</summary>
internal static class WatchComplianceText
{
    /// <summary>The violating vessel's name, or its MMSI fallback.</summary>
    /// <param name="violation">The violation.</param>
    public static string Name(ComplianceViolation violation)
    {
        ArgumentNullException.ThrowIfNull(violation);
        return VesselText.Name(violation.VesselName, WatchVessels.MmsiOf(violation.VesselId));
    }

    /// <summary>Localized display name for a <see cref="ComplianceRuleKind"/>.</summary>
    /// <param name="rule">The compliance rule.</param>
    public static string Rule(ComplianceRuleKind rule) => rule switch
    {
        ComplianceRuleKind.TssWrongWay => Strings.Watch_Compliance_Rule_TssWrongWay,
        ComplianceRuleKind.TssObliqueCrossing => Strings.Watch_Compliance_Rule_TssObliqueCrossing,
        ComplianceRuleKind.SeparationZoneIncursion => Strings.Watch_Compliance_Rule_SeparationZone,
        ComplianceRuleKind.SpeedLimit => Strings.Watch_Compliance_Rule_SpeedLimit,
        ComplianceRuleKind.EntryProhibited => Strings.Watch_Compliance_Rule_EntryProhibited,
        ComplianceRuleKind.AnchoringOrStoppingProhibited => Strings.Watch_Compliance_Rule_AnchoringProhibited,
        ComplianceRuleKind.FishingProhibited => Strings.Watch_Compliance_Rule_FishingProhibited,
        ComplianceRuleKind.RestrictedArea => Strings.Watch_Compliance_Rule_RestrictedArea,
        ComplianceRuleKind.NavigationalWarning => Strings.Watch_Compliance_Rule_NavWarning,
        ComplianceRuleKind.EntryRestricted => Strings.Watch_Compliance_Rule_EntryRestricted,
        ComplianceRuleKind.DimensionLimit => Strings.Watch_Compliance_Rule_DimensionLimit,
        ComplianceRuleKind.UnderKeelClearance => Strings.Watch_Compliance_Rule_UnderKeelClearance,
        ComplianceRuleKind.GroundingAhead => Strings.Watch_Compliance_Rule_GroundingAhead,
        _ => Strings.Watch_Compliance_Rule_RestrictedArea,
    };

    /// <summary>Localized display name for a <see cref="ComplianceSeverity"/>.</summary>
    /// <param name="severity">The severity.</param>
    public static string Severity(ComplianceSeverity severity) => severity switch
    {
        ComplianceSeverity.Critical => Strings.Watch_Compliance_Severity_Critical,
        ComplianceSeverity.Warning => Strings.Watch_Compliance_Severity_Warning,
        _ => Strings.Watch_Compliance_Severity_Caution,
    };

    /// <summary>The violated zone's display name, falling back to a localized generic label.</summary>
    /// <param name="violation">The violation.</param>
    public static string Zone(ComplianceViolation violation)
    {
        ArgumentNullException.ThrowIfNull(violation);
        if (!string.IsNullOrWhiteSpace(violation.ZoneName))
            return violation.ZoneName;
        return violation.Rule switch
        {
            ComplianceRuleKind.UnderKeelClearance => Strings.Watch_Compliance_Zone_LiveUkc,
            ComplianceRuleKind.GroundingAhead => Strings.Watch_Compliance_Zone_LookAhead,
            _ => Strings.Watch_Compliance_UnnamedZone,
        };
    }

    /// <summary>Concise observed-versus-limit detail, e.g. "14.2 kn / 10 kn" or "Wrong way 168°".</summary>
    /// <param name="violation">The violation.</param>
    public static string Metric(ComplianceViolation violation)
    {
        ArgumentNullException.ThrowIfNull(violation);
        if (violation.Rule == ComplianceRuleKind.SpeedLimit
            && violation.ObservedSpeed is { } obsSpeed
            && violation.SpeedLimit is { } maxSpeed)
        {
            return VesselText.Format(Strings.Watch_Compliance_SpeedDetailFormat, obsSpeed.TotalKnots, maxSpeed.TotalKnots);
        }

        if (violation.Rule == ComplianceRuleKind.TssWrongWay
            && violation.CourseDeviation is { } wrongDev)
        {
            return VesselText.Format(Strings.Watch_Compliance_WrongWayDetailFormat, wrongDev.TotalDegrees);
        }

        if (violation.Rule == ComplianceRuleKind.TssObliqueCrossing
            && violation.CourseDeviation is { } obliqueDev)
        {
            return VesselText.Format(Strings.Watch_Compliance_ObliqueDetailFormat, obliqueDev.TotalDegrees);
        }

        if (violation.Rule == ComplianceRuleKind.DimensionLimit)
        {
            if (violation.ObservedDraught is { } obsDraught && violation.MaximumPermittedDraught is { } maxDraught)
                return VesselText.Format(Strings.Watch_Compliance_DraughtDetailFormat, obsDraught.TotalMetres, maxDraught.TotalMetres);
            if (violation.ObservedLength is { } obsLen && violation.MaximumPermittedLength is { } maxLen)
                return VesselText.Format(Strings.Watch_Compliance_LengthDetailFormat, obsLen.TotalMetres, maxLen.TotalMetres);
        }

        if (violation.Rule == ComplianceRuleKind.UnderKeelClearance)
        {
            string? core = null;
            if (violation.ObservedUkc is { } obsUkc && violation.RequiredUkc is { } reqUkc)
            {
                core = violation.TimeToReach is { } ttr && ttr > TimeSpan.Zero
                    ? VesselText.Format(Strings.Watch_Compliance_UkcAheadDetailFormat, obsUkc.TotalMetres, reqUkc.TotalMetres, FormatEta(ttr))
                    : VesselText.Format(Strings.Watch_Compliance_UkcDetailFormat, obsUkc.TotalMetres, reqUkc.TotalMetres);
            }
            else if (violation.ObservedUkc is { } onlyUkc)
            {
                core = ShortUkc(onlyUkc);
            }

            if (core is not null)
                return VesselText.Join(core, CautionBasisLabel(violation.DepthBasis));
        }

        if (violation.Rule == ComplianceRuleKind.GroundingAhead)
        {
            string core;
            if (violation.TimeToReach is { } ttr && ttr > TimeSpan.Zero)
            {
                core = VesselText.Format(
                    Strings.Watch_Compliance_GroundingAheadInFormat,
                    Strings.Watch_Compliance_GroundingAheadLabel,
                    FormatEta(ttr));
            }
            else
            {
                core = Summary(violation) ?? Strings.Watch_Compliance_GroundingAheadLabel;
            }

            return VesselText.Join(core, CautionBasisLabel(violation.DepthBasis));
        }

        return Summary(violation) ?? Rule(violation.Rule);
    }

    /// <summary>
    /// What the vessel did, as a sentence: in the app's language when the
    /// library has the words, otherwise as <see cref="ComplianceViolation.Summary"/> says it.
    /// </summary>
    /// <param name="violation">The violation.</param>
    /// <returns>The sentence, or <see langword="null"/> when the violation has none.</returns>
    public static string? Summary(ComplianceViolation violation)
    {
        ArgumentNullException.ThrowIfNull(violation);
        if (violation.LocalizableSummary is { } summary)
            return LocalizedText.Of(summary);
        return string.IsNullOrWhiteSpace(violation.Summary) ? null : violation.Summary;
    }

    /// <summary>Short UKC readout such as "UKC 2.1 m" or "UKC -0.4 m".</summary>
    /// <param name="clearance">The clearance.</param>
    public static string ShortUkc(Length clearance) =>
        VesselText.Format(Strings.Watch_Compliance_UkcOnlyFormat, clearance.TotalMetres);

    /// <summary>Compact time-to-reach format such as "2m 10s" or "45s".</summary>
    /// <param name="duration">Positive duration.</param>
    public static string FormatEta(TimeSpan duration)
    {
        var totalSeconds = Math.Max(0, (int)Math.Round(duration.TotalSeconds));
        var minutes = totalSeconds / 60;
        var seconds = totalSeconds % 60;
        return minutes > 0
            ? VesselText.Format(Strings.Watch_Compliance_EtaMinutesSecondsFormat, minutes, seconds)
            : VesselText.Format(Strings.Watch_Compliance_EtaSecondsFormat, seconds);
    }

    /// <summary>Localized display label for a <see cref="LiveUkcBasis"/>.</summary>
    /// <param name="basis">The data basis.</param>
    public static string? BasisLabel(LiveUkcBasis basis) => basis switch
    {
        LiveUkcBasis.Adjusted => Strings.Watch_Compliance_Basis_Adjusted,
        LiveUkcBasis.ChartedOnly => Strings.Watch_Compliance_Basis_ChartedOnly,
        LiveUkcBasis.DatumUnverified => Strings.Watch_Compliance_Basis_DatumUnverified,
        _ => null,
    };

    /// <summary>Localized display label for a canonical depth basis token (<c>"adjusted"</c>, <c>"charted_only"</c>, <c>"datum_unverified"</c>).</summary>
    /// <param name="depthBasis">The canonical basis token.</param>
    public static string? BasisLabel(string? depthBasis) => depthBasis switch
    {
        "adjusted" => Strings.Watch_Compliance_Basis_Adjusted,
        "charted_only" => Strings.Watch_Compliance_Basis_ChartedOnly,
        "datum_unverified" => Strings.Watch_Compliance_Basis_DatumUnverified,
        _ => null,
    };

    /// <summary>Returns a concise warning basis label only when static charted depth was used without a verified water level.</summary>
    /// <param name="depthBasis">The canonical basis token.</param>
    public static string? CautionBasisLabel(string? depthBasis) => depthBasis switch
    {
        "charted_only" => Strings.Watch_Compliance_Basis_ChartedOnly,
        "datum_unverified" => Strings.Watch_Compliance_Basis_DatumUnverified,
        _ => null,
    };

    /// <summary>Toast title for a single compliance alert, e.g. "TSS wrong way: NORDIC STAR".</summary>
    /// <param name="alert">The alert.</param>
    public static string Title(ComplianceAlert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        return VesselText.Format(
            alert.IsSignalLost ? Strings.ComplianceAlert_LostTitleFormat : Strings.ComplianceAlert_TitleFormat,
            Rule(alert.Violation.Rule),
            alert.Name);
    }

    /// <summary>Toast detail for a single compliance alert.</summary>
    /// <param name="alert">The alert.</param>
    /// <param name="now">The current time.</param>
    public static string Detail(ComplianceAlert alert, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(alert);
        var metric = Metric(alert.Violation);
        var zone = Zone(alert.Violation);
        if (alert.IsSignalLost)
            return VesselText.Format(Strings.ComplianceAlert_LostDetailFormat, metric, zone);
        return VesselText.Format(
            Strings.ComplianceAlert_DetailFormat,
            metric,
            zone,
            WatchAnchorText.Duration(now - alert.Violation.EnteredAt));
    }

    /// <summary>Status-bar count text, e.g. "1 compliance" or "3 compliance".</summary>
    /// <param name="count">The count.</param>
    public static string Count(int count) => Strings.Traffic_Compliance.Format(count);

    /// <summary>Accessible badge text, e.g. "1 compliance alert" or "2 compliance alerts".</summary>
    /// <param name="count">The count.</param>
    public static string Badge(int count) => Strings.ComplianceAlert_Badge.Format(count);
}
