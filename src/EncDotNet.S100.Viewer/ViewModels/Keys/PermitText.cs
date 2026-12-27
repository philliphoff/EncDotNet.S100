using System.Globalization;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.ProtectedData;

namespace EncDotNet.S100.Viewer.ViewModels.Keys;

/// <summary>How the Protected data tab words permits (#518).</summary>
internal static class PermitText
{
    /// <summary>A permit's date, ISO style like the page's other dates.</summary>
    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>"Expires today", "Expires in 1 day", "Expires in 12 days".</summary>
    public static string ExpiresIn(int days) => days switch
    {
        <= 0 => Strings.Keys_Permit_ExpiresToday,
        1 => Strings.Keys_Permit_ExpiresInOneDay,
        _ => string.Format(CultureInfo.CurrentCulture, Strings.Keys_Permit_ExpiresInDaysFormat, days),
    };

    /// <summary>The fields the Add permit and View dialogs show.</summary>
    /// <param name="summary">The permit.</param>
    /// <param name="schemeAdministrator">The root that vouches for it.</param>
    /// <param name="today">The date to judge expiry at.</param>
    public static IReadOnlyList<KeysField> FieldsOf(PermitSummary summary, string? schemeAdministrator, DateOnly today)
    {
        var fields = new List<KeysField>
        {
            new(Strings.Keys_Field_IssuedBy, summary.DataServer ?? Strings.Keys_Permit_NotStated),
            new(Strings.Keys_Permit_FieldVouchedFor, schemeAdministrator ?? Strings.Keys_Permit_NotStated),
            new(Strings.Keys_Permit_FieldIssued, summary.Issued is { } issued ? Date(issued) : Strings.Keys_Permit_NotStated),
            new(Strings.Keys_Permit_FieldFor, summary.Addressee switch
            {
                PermitAddressee.Known => summary.System!.Name,
                PermitAddressee.Possible => Strings.Keys_Permit_ForUnknown,
                _ => Strings.Keys_Permit_ForOther,
            }),
            new(Strings.Keys_Permit_FieldOpens, string.Join(Environment.NewLine, summary.ProductLines)),
        };
        if (summary.NextExpiry is { } next)
        {
            var days = next.DayNumber - today.DayNumber;
            fields.Add(new(Strings.Keys_Permit_FieldExpires,
                days <= ExchangeSets.Protection.StoredPermit.ExpiryWarningDays
                    ? string.Format(CultureInfo.CurrentCulture, Strings.Keys_Permit_ExpiresSoonFormat, Date(next), ExpiresIn(days))
                    : Date(next)));
        }
        else if (summary.LastExpiry is { } last)
        {
            fields.Add(new(Strings.Keys_Permit_FieldExpired, Date(last)));
        }

        return fields;
    }
}
