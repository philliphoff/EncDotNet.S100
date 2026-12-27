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
        return string.IsNullOrWhiteSpace(violation.ZoneName)
            ? Strings.Watch_Compliance_UnnamedZone
            : violation.ZoneName;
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

        return !string.IsNullOrWhiteSpace(violation.Summary)
            ? violation.Summary
            : Rule(violation.Rule);
    }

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
    public static string Count(int count) => count == 1
        ? Strings.Traffic_ComplianceOne
        : VesselText.Format(Strings.Traffic_ComplianceFormat, count);

    /// <summary>Accessible badge text, e.g. "1 compliance alert" or "2 compliance alerts".</summary>
    /// <param name="count">The count.</param>
    public static string Badge(int count) => count == 1
        ? Strings.ComplianceAlert_BadgeOne
        : VesselText.Format(Strings.ComplianceAlert_BadgeFormat, count);
}
