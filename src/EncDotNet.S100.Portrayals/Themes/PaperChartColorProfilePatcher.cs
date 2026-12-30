using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace EncDotNet.S100.Portrayals.Themes;

/// <summary>
/// Non-destructively patches an upstream S-100 <c>colorProfile.xml</c> to apply
/// IHO S-4 / INT 1 paper-chart colour palettes for <c>Day</c>, <c>Dusk</c> and
/// <c>Night</c> viewing conditions while preserving any unrecognised tokens
/// introduced by future S-101 Portrayal Catalogue editions.
/// </summary>
internal static class PaperChartColorProfilePatcher
{
    private readonly record struct Rgb(byte R, byte G, byte B);

    // Day palette: IHO S-4 / INT 1 print inks (warm buff land, crisp white deep
    // water, graduated cyan/blue shallow bands, soft green intertidal, print
    // magenta navaids/cautions, dark charcoal soundings and black shoreline).
    private static readonly FrozenDictionary<string, Rgb> DayOverrides =
        new Dictionary<string, Rgb>(StringComparer.OrdinalIgnoreCase)
        {
            ["NODTA"] = new(232, 236, 238),
            ["CURSR"] = new(210, 80, 20),
            ["CHBLK"] = new(20, 20, 20),
            ["CHGRD"] = new(88, 94, 98),
            ["CHGRF"] = new(132, 140, 146),
            ["CHRED"] = new(204, 42, 48),
            ["CHGRN"] = new(38, 148, 66),
            ["CHYLW"] = new(235, 198, 38),
            ["CHMGD"] = new(196, 32, 142),
            ["CHMGF"] = new(222, 140, 196),
            ["CHBRN"] = new(216, 206, 170),
            ["CHWHT"] = new(255, 255, 255),
            ["SCLBR"] = new(196, 32, 142),
            ["CHCOR"] = new(196, 32, 142),
            ["LITRD"] = new(204, 38, 48),
            ["LITGN"] = new(34, 146, 68),
            ["LITYW"] = new(228, 186, 24),
            ["ISDNG"] = new(196, 32, 142),
            ["DNGHL"] = new(196, 32, 142),
            ["TRFCD"] = new(196, 32, 142),
            ["TRFCF"] = new(226, 158, 204),
            ["LANDA"] = new(242, 232, 192),
            ["LANDF"] = new(112, 96, 68),
            ["CSTLN"] = new(22, 22, 22),
            ["SNDG1"] = new(26, 30, 34),
            ["SNDG2"] = new(18, 20, 22),
            ["DEPSC"] = new(56, 116, 152),
            ["DEPCN"] = new(66, 124, 160),
            ["DEPDW"] = new(255, 255, 255),
            ["DEPMD"] = new(226, 243, 252),
            ["DEPMS"] = new(194, 229, 247),
            ["DEPVS"] = new(156, 211, 240),
            ["DEPIT"] = new(202, 226, 168),
            ["NINFO"] = new(196, 32, 142),
            ["RESBL"] = new(36, 104, 178),
            ["RESGR"] = new(108, 116, 124),
            ["OUTLW"] = new(20, 20, 20),
            ["OUTLL"] = new(226, 216, 176),
            ["UIBCK"] = new(255, 255, 255),
            ["UIAFD"] = new(156, 211, 240),
            ["UIAFF"] = new(242, 232, 192),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    // Dusk palette: twilight-adapted paper-chart tones with reduced luminance
    // while keeping INT 1 chromatic contrast intact.
    private static readonly FrozenDictionary<string, Rgb> DuskOverrides =
        new Dictionary<string, Rgb>(StringComparer.OrdinalIgnoreCase)
        {
            ["NODTA"] = new(56, 64, 70),
            ["CHBLK"] = new(198, 204, 210),
            ["CHGRD"] = new(132, 140, 148),
            ["CHGRF"] = new(96, 106, 114),
            ["CHRED"] = new(184, 62, 68),
            ["CHGRN"] = new(58, 142, 82),
            ["CHYLW"] = new(188, 164, 54),
            ["CHMGD"] = new(184, 72, 146),
            ["CHMGF"] = new(132, 74, 114),
            ["CHBRN"] = new(92, 84, 62),
            ["CHWHT"] = new(206, 214, 220),
            ["LITRD"] = new(184, 62, 68),
            ["LITGN"] = new(58, 142, 82),
            ["LITYW"] = new(188, 164, 54),
            ["ISDNG"] = new(184, 72, 146),
            ["DNGHL"] = new(184, 72, 146),
            ["TRFCD"] = new(184, 72, 146),
            ["TRFCF"] = new(126, 70, 108),
            ["LANDA"] = new(108, 100, 74),
            ["LANDF"] = new(146, 134, 106),
            ["CSTLN"] = new(184, 190, 196),
            ["SNDG1"] = new(182, 190, 198),
            ["SNDG2"] = new(204, 210, 216),
            ["DEPSC"] = new(92, 142, 174),
            ["DEPCN"] = new(92, 142, 174),
            ["DEPDW"] = new(34, 44, 54),
            ["DEPMD"] = new(42, 56, 70),
            ["DEPMS"] = new(50, 70, 88),
            ["DEPVS"] = new(58, 84, 106),
            ["DEPIT"] = new(68, 92, 68),
            ["OUTLW"] = new(18, 22, 26),
            ["OUTLL"] = new(90, 82, 60),
            ["UIBCK"] = new(34, 44, 54),
            ["UIAFD"] = new(58, 84, 106),
            ["UIAFF"] = new(108, 100, 74),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    // Night palette: low-luminance dark bridge-safe paper-chart tones preserving
    // dark adaptation while keeping contours, soundings, land and magenta legible.
    private static readonly FrozenDictionary<string, Rgb> NightOverrides =
        new Dictionary<string, Rgb>(StringComparer.OrdinalIgnoreCase)
        {
            ["NODTA"] = new(20, 24, 28),
            ["CHBLK"] = new(130, 138, 146),
            ["CHGRD"] = new(82, 90, 98),
            ["CHGRF"] = new(58, 66, 74),
            ["CHRED"] = new(136, 42, 46),
            ["CHGRN"] = new(42, 102, 58),
            ["CHYLW"] = new(136, 118, 36),
            ["CHMGD"] = new(136, 46, 104),
            ["CHMGF"] = new(88, 42, 74),
            ["CHBRN"] = new(46, 42, 30),
            ["CHWHT"] = new(142, 150, 158),
            ["LITRD"] = new(136, 42, 46),
            ["LITGN"] = new(42, 102, 58),
            ["LITYW"] = new(136, 118, 36),
            ["ISDNG"] = new(136, 46, 104),
            ["DNGHL"] = new(136, 46, 104),
            ["TRFCD"] = new(136, 46, 104),
            ["TRFCF"] = new(84, 40, 70),
            ["LANDA"] = new(38, 34, 24),
            ["LANDF"] = new(86, 78, 58),
            ["CSTLN"] = new(118, 124, 130),
            ["SNDG1"] = new(116, 124, 132),
            ["SNDG2"] = new(136, 142, 148),
            ["DEPSC"] = new(54, 88, 110),
            ["DEPCN"] = new(54, 88, 110),
            ["DEPDW"] = new(10, 15, 20),
            ["DEPMD"] = new(14, 22, 30),
            ["DEPMS"] = new(18, 30, 42),
            ["DEPVS"] = new(24, 40, 56),
            ["DEPIT"] = new(28, 42, 30),
            ["OUTLW"] = new(6, 8, 10),
            ["OUTLL"] = new(30, 28, 20),
            ["UIBCK"] = new(10, 15, 20),
            ["UIAFD"] = new(24, 40, 56),
            ["UIAFF"] = new(38, 34, 24),
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Patches known colour tokens inside <paramref name="upstreamXml"/> across
    /// the <c>Day</c>, <c>Dusk</c> and <c>Night</c> palettes, preserving any
    /// additional tokens declared by upstream verbatim.
    /// </summary>
    public static byte[] Patch(string upstreamXml)
    {
        var doc = XDocument.Parse(upstreamXml);
        var root = doc.Root;
        if (root is null)
            return Encoding.UTF8.GetBytes(upstreamXml);

        bool patchedAnyPalette = false;

        foreach (var paletteEl in root.Descendants().Where(e => e.Name.LocalName.Equals("palette", StringComparison.OrdinalIgnoreCase)))
        {
            var name = (string?)paletteEl.Attribute("name");
            var overrides = SelectOverrides(name);
            if (overrides is null)
                continue;

            patchedAnyPalette = true;
            foreach (var itemEl in paletteEl.Descendants().Where(e => e.Name.LocalName.Equals("item", StringComparison.OrdinalIgnoreCase)))
            {
                var token = (string?)itemEl.Attribute("token");
                if (string.IsNullOrEmpty(token) || !overrides.TryGetValue(token, out var rgb))
                    continue;

                PatchSrgbElement(itemEl, rgb);
            }
        }

        // Flat colour-profile fallback: <color token="..."><sRGB red="..." green="..." blue="..."/></color>
        if (!patchedAnyPalette)
        {
            foreach (var colorEl in root.Descendants().Where(e => e.Name.LocalName.Equals("color", StringComparison.OrdinalIgnoreCase)))
            {
                var token = (string?)colorEl.Attribute("token");
                if (string.IsNullOrEmpty(token) || !DayOverrides.TryGetValue(token, out var rgb))
                    continue;

                PatchSrgbElement(colorEl, rgb);
            }
        }

        return Encoding.UTF8.GetBytes(doc.ToString(SaveOptions.DisableFormatting));
    }

    private static FrozenDictionary<string, Rgb>? SelectOverrides(string? paletteName)
    {
        if (string.IsNullOrWhiteSpace(paletteName))
            return null;
        if (paletteName.Contains("Night", StringComparison.OrdinalIgnoreCase))
            return NightOverrides;
        if (paletteName.Contains("Dusk", StringComparison.OrdinalIgnoreCase))
            return DuskOverrides;
        if (paletteName.Contains("Day", StringComparison.OrdinalIgnoreCase))
            return DayOverrides;
        return null;
    }

    private static void PatchSrgbElement(XElement container, Rgb rgb)
    {
        var srgb = container.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("srgb", StringComparison.OrdinalIgnoreCase));
        if (srgb is null)
            return;

        if (srgb.Attribute("red") is not null)
        {
            srgb.SetAttributeValue("red", rgb.R.ToString(CultureInfo.InvariantCulture));
            srgb.SetAttributeValue("green", rgb.G.ToString(CultureInfo.InvariantCulture));
            srgb.SetAttributeValue("blue", rgb.B.ToString(CultureInfo.InvariantCulture));
            return;
        }

        SetChildValue(srgb, "red", rgb.R);
        SetChildValue(srgb, "green", rgb.G);
        SetChildValue(srgb, "blue", rgb.B);
    }

    private static void SetChildValue(XElement parent, string localName, byte value)
    {
        var child = parent.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase));
        if (child is not null)
        {
            child.Value = value.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            parent.Add(new XElement(parent.Name.Namespace + localName, value.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
