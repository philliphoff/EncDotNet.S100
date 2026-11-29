using System.Globalization;
using System.Text;
using EncDotNet.S100.Datasets.Pipelines.Reference;

namespace EncDotNet.S100.Cli.Reference;

/// <summary>
/// The sections an export takes from the rule probe results (R13a, R13b,
/// R13c): a feature type's variant tables, the symbol each listed value of
/// an attribute gives, and a display setting's before/after pairs.
/// </summary>
internal sealed partial class ReferenceHtmlExporter
{
    /// <summary>The distinct variant tables a feature type shows; more are counted, not drawn.</summary>
    internal const int MaxTables = 16;

    /// <summary>The captions a variant table lists for the other inputs it holds for.</summary>
    internal const int MaxCaptions = 6;

    /// <summary>The distinct drawings a value-to-symbol cell shows.</summary>
    internal const int MaxCellParts = 6;

    /// <summary>The before/after pairs shown per feature type.</summary>
    internal const int MaxPairs = 12;

    private const string SimplifiedSymbols = "SimplifiedSymbols";

    // How it is drawn (C1, #1749): two inputs as rows and columns and one
    // block of tables per symbol style. Within a style, inputs that change no
    // cell are named once and dropped, combinations of the others that draw
    // alike share a table, and selectors (with scripts) show one table.
    private async Task VariantTablesAsync(Page page, FeatureTypeEntry feature, FeatureTypeProbe probe)
    {
        var html = new StringBuilder();
        if (probe.IsPartial)
        {
            html.Append("<p class=\"note\"><span class=\"badge\">Partial</span> The rule tests more combinations than the ")
                .Append(_index.Probes!.Cap.ToString(CultureInfo.InvariantCulture))
                .Append(" probed, so some inputs were held at fewer values and some cases may be missing.</p>");
        }

        var varied = Enumerable.Range(0, probe.Inputs.Count).Where(i => probe.Inputs[i].Values.Count > 1).ToList();
        if (varied.Count == 0)
        {
            var only = probe.Variants.Count > 0 ? probe.Outcomes[probe.Variants[0]] : null;
            html.Append("<p>").Append(only is null ? "Nothing drawn" : await OutcomeAsync(page, only).ConfigureAwait(false)).Append("</p>");
            page.Raw("How it is drawn", html.ToString());
            return;
        }

        // Rows and columns: the attributes first, in the probe's order of
        // importance; then the other inputs, with Simplified symbols last so
        // it splits tables rather than crowding a row.
        var axes = varied
            .OrderBy(i => probe.Inputs[i].Kind switch
            {
                ProbeInputKind.Attribute => 0,
                ProbeInputKind.Primitive => 1,
                _ when IsStyle(probe.Inputs[i]) => 3,
                _ => 2,
            })
            .ThenBy(i => i)
            .ToList();
        var shape = new GridShape(probe, axes[0], axes.Count > 1 && probe.Inputs[axes[1]].Kind == ProbeInputKind.Attribute ? axes[1] : null, CanonicalOutcomes(probe));
        var style = varied.FirstOrDefault(i => i != shape.Row && IsStyle(probe.Inputs[i]), -1);
        var rest = varied.Where(i => i != shape.Row && i != shape.Column && i != style).ToList();

        // Simplified and Paper chart always get their own tables, as in the viewer.
        var groups = (style < 0 ? new[] { -1 } : Enumerable.Range(0, probe.Inputs[style].Values.Count))
            .Select(s => VariantGroup.Build(shape, style, s, rest))
            .ToList();

        var inertEverywhere = rest.Where(i => groups.All(g => g.Inert.Contains(i))).ToList();
        if (inertEverywhere.Count > 0)
            html.Append(InertNote(page, probe, inertEverywhere, groups.Count > 1 ? " in either style" : string.Empty));

        var selectors = false;
        foreach (var group in groups)
        {
            if (style >= 0)
                html.Append("<h3>").Append(StyleName(probe.Inputs[style].Values[group.Style])).Append("</h3>");
            var inertHere = group.Inert.Where(i => !inertEverywhere.Contains(i)).ToList();
            if (inertHere.Count > 0)
                html.Append(InertNote(page, probe, inertHere, string.Empty));

            html.Append("<div class=\"variant-set\">");
            if (group.Live.Count > 0)
            {
                selectors = true;
                html.Append("<div class=\"pickers\" hidden>");
                foreach (var input in group.Live)
                {
                    html.Append("<label>").Append(Html.E(InputNameText(probe.Inputs[input]))).Append(" <select>");
                    for (var v = 0; v < probe.Inputs[input].Values.Count; v++)
                        html.Append(CultureInfo.InvariantCulture, $"<option value=\"{v}\">").Append(Html.E(InputValueText(probe.Inputs[input], v))).Append("</option>");
                    html.Append("</select></label>");
                }

                html.Append("</div>");
            }

            foreach (var (grid, combos) in group.Tables)
            {
                html.Append("<div class=\"variant\"");
                if (group.Live.Count > 0)
                {
                    html.Append(" data-combos=\"").Append(ComboKeys(combos)).Append("\">")
                        .Append(Caption(page, probe, group.Live, combos));
                }
                else
                {
                    html.Append('>');
                }

                await TableAsync(html, page, shape, grid).ConfigureAwait(false);
                html.Append("</div>");
            }

            if (group.Hidden.Count > 0)
            {
                html.Append("<p class=\"note variant\" data-combos=\"").Append(ComboKeys(group.Hidden)).Append(CultureInfo.InvariantCulture, $"\">{group.Hidden.Count} more combinations of the other inputs draw differently and aren't shown.</p>");
            }

            html.Append("</div>");
        }

        if (selectors)
            html.Append("<script>").Append(ReferenceAssets.VariantScript).Append("</script>");

        page.Raw("How it is drawn", html.ToString());
    }

    private async Task TableAsync(StringBuilder html, Page page, GridShape shape, int[] grid)
    {
        var probe = shape.Probe;
        html.Append("<div class=\"scroll\"><table class=\"variants\"><thead><tr><th>").Append(InputName(page, probe.Inputs[shape.Row]));
        if (shape.Column is { } cn)
            html.Append(" \\ ").Append(InputName(page, probe.Inputs[cn]));
        html.Append("</th>");
        for (var x = 0; x < shape.Columns; x++)
            html.Append("<th>").Append(shape.Column is { } cx ? InputValue(page, probe.Inputs[cx], x, withName: false) : "Drawn").Append("</th>");
        html.Append("</tr></thead><tbody>");
        for (var y = 0; y < shape.Rows; y++)
        {
            html.Append("<tr><th>").Append(InputValue(page, probe.Inputs[shape.Row], y, withName: false)).Append("</th>");
            for (var x = 0; x < shape.Columns; x++)
            {
                var outcome = grid[(y * shape.Columns) + x];
                html.Append("<td>").Append(outcome < 0 ? "–" : await OutcomeAsync(page, probe.Outcomes[outcome]).ConfigureAwait(false)).Append("</td>");
            }

            html.Append("</tr>");
        }

        html.Append("</tbody></table></div>");
    }

    private string InertNote(Page page, FeatureTypeProbe probe, List<int> inputs, string where)
    {
        var names = inputs.Select(i => InputName(page, probe.Inputs[i])).ToList();
        var list = names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " or " + names[^1];
        return $"<p class=\"note inert\">What is drawn doesn't depend on {list}{where}.</p>";
    }

    // The combinations a merged table covers, folded into as few lines as
    // possible: "Visual prominence: any · Category of lateral mark = Port-Hand".
    private string Caption(Page page, FeatureTypeProbe probe, List<int> live, List<int[]> combos)
    {
        var html = new StringBuilder("<ul class=\"caption\">");
        var lines = Fold(combos, live.Count);
        foreach (var line in lines.Take(MaxCaptions))
        {
            html.Append("<li>").Append(string.Join(" · ", live.Select((input, r) =>
            {
                var values = line[r];
                if (values.Count == probe.Inputs[input].Values.Count)
                    return InputName(page, probe.Inputs[input]) + ": any";
                if (values.Count == 1)
                    return InputValue(page, probe.Inputs[input], values[0], withName: true);
                var op = probe.Inputs[input].Kind == ProbeInputKind.ContextParameter ? "is" : "=";
                return $"{InputName(page, probe.Inputs[input])} {op} {string.Join(" or ", values.Select(v => InputValue(page, probe.Inputs[input], v, withName: false)))}";
            }))).Append("</li>");
        }

        if (lines.Count > MaxCaptions)
            html.Append(CultureInfo.InvariantCulture, $"<li>and {lines.Count - MaxCaptions} more combinations that draw the same</li>");
        return html.Append("</ul>").ToString();
    }

    /// <summary>
    /// Folds combinations into lines that each hold a set of values per
    /// input, merging two lines that differ in one input only, until none do.
    /// Deterministic: lines keep the order of their first combination.
    /// </summary>
    internal static List<List<int>[]> Fold(IReadOnlyList<int[]> combos, int width)
    {
        var lines = combos.Select(c => Enumerable.Range(0, width).Select(r => new List<int> { c[r] }).ToArray()).ToList();
        for (var merged = true; merged;)
        {
            merged = false;
            for (var a = 0; a < lines.Count && !merged; a++)
            {
                for (var b = a + 1; b < lines.Count && !merged; b++)
                {
                    var differ = -1;
                    for (var r = 0; r < width; r++)
                    {
                        if (lines[a][r].SequenceEqual(lines[b][r]))
                            continue;
                        if (differ >= 0)
                        {
                            differ = -2;
                            break;
                        }

                        differ = r;
                    }

                    if (differ < 0)
                        continue;
                    lines[a][differ] = [.. lines[a][differ].Union(lines[b][differ]).Order()];
                    lines.RemoveAt(b);
                    merged = true;
                }
            }
        }

        return lines;
    }

    private static string ComboKeys(IEnumerable<int[]> combos) =>
        string.Join(' ', combos.Select(c => string.Join('.', c.Select(v => v.ToString(CultureInfo.InvariantCulture)))));

    // Outcomes that draw alike (same parts, same error state) share the
    // index of the first, so tables that look the same merge.
    private static int[] CanonicalOutcomes(FeatureTypeProbe probe)
    {
        var first = new Dictionary<string, int>(StringComparer.Ordinal);
        var canonical = new int[probe.Outcomes.Count];
        for (var o = 0; o < canonical.Length; o++)
        {
            var key = (probe.Outcomes[o].IsError ? "!" : string.Empty) + string.Join('\n', probe.Outcomes[o].Parts);
            canonical[o] = first.TryGetValue(key, out var seen) ? seen : first[key] = o;
        }

        return canonical;
    }

    private static bool IsStyle(ProbeInput input) =>
        input.Kind == ProbeInputKind.ContextParameter && string.Equals(input.Code, SimplifiedSymbols, StringComparison.OrdinalIgnoreCase);

    /// <summary>The row and column inputs of a feature type's variant tables.</summary>
    private sealed record GridShape(FeatureTypeProbe Probe, int Row, int? Column, int[] Canonical)
    {
        public int Rows => Probe.Inputs[Row].Values.Count;

        public int Columns => Column is { } c ? Probe.Inputs[c].Values.Count : 1;

        // The outcome of each cell, with the other inputs held at values.
        public int[] Grid(int[] values)
        {
            var grid = new int[Rows * Columns];
            for (var y = 0; y < Rows; y++)
            {
                values[Row] = y;
                for (var x = 0; x < Columns; x++)
                {
                    if (Column is { } c)
                        values[c] = x;
                    var outcome = OutcomeIndex(Probe, values);
                    grid[(y * Columns) + x] = outcome < 0 ? -1 : Canonical[outcome];
                }
            }

            return grid;
        }
    }

    /// <summary>
    /// The tables of one symbol style: the inputs that change no cell, the
    /// ones that do, and each distinct table with the combinations of those
    /// inputs it holds for.
    /// </summary>
    private sealed record VariantGroup(int Style, List<int> Inert, List<int> Live, List<(int[] Grid, List<int[]> Combos)> Tables, List<int[]> Hidden)
    {
        public static VariantGroup Build(GridShape shape, int style, int styleValue, List<int> rest)
        {
            var probe = shape.Probe;
            int[] GridOf(IReadOnlyList<int> inputs, int[] combo)
            {
                var values = new int[probe.Inputs.Count];
                if (style >= 0)
                    values[style] = styleValue;
                for (var r = 0; r < inputs.Count; r++)
                    values[inputs[r]] = combo[r];
                return shape.Grid(values);
            }

            // An input is inert when changing it alone never changes a cell.
            var all = Combinations(rest.Select(i => probe.Inputs[i].Values.Count).ToList()).ToList();
            var grids = all.Select(c => GridOf(rest, c)).ToList();
            var inert = new List<int>();
            for (var r = 0; r < rest.Count; r++)
            {
                var stride = 1;
                for (var q = r + 1; q < rest.Count; q++)
                    stride *= probe.Inputs[rest[q]].Values.Count;
                var same = true;
                for (var n = 0; n < all.Count && same; n++)
                {
                    var base0 = n - (all[n][r] * stride);
                    same = grids[n].AsSpan().SequenceEqual(grids[base0]);
                }

                if (same)
                    inert.Add(rest[r]);
            }

            var live = rest.Where(i => !inert.Contains(i)).ToList();
            var tables = new List<(int[] Grid, List<int[]> Combos)>();
            var hidden = new List<int[]>();
            foreach (var combo in Combinations(live.Select(i => probe.Inputs[i].Values.Count).ToList()))
            {
                var grid = GridOf(live, combo);
                var same = tables.FindIndex(t => t.Grid.AsSpan().SequenceEqual(grid));
                if (same >= 0)
                    tables[same].Combos.Add(combo);
                else if (tables.Count < MaxTables)
                    tables.Add((grid, [combo]));
                else
                    hidden.Add(combo);
            }

            return new VariantGroup(styleValue, inert, live, tables, hidden);
        }
    }

    // Symbols by value (C3): for each feature type whose probe varies the
    // attribute, what each listed value gives it, in both symbol styles.
    private async Task ValueColumnsAsync(Page page, AttributeEntry attribute)
    {
        var html = new StringBuilder();
        foreach (var featureKey in FeatureTypes(attribute.ConditionedFeatureTypes))
        {
            if (_index.Probes!.Find(featureKey.Code) is not { } probe)
                continue;
            var input = IndexOf(probe, ProbeInputKind.Attribute, attribute.Code);
            if (input < 0 || probe.Inputs[input].Values.Count < 2)
                continue;
            var simplified = IndexOf(probe, ProbeInputKind.ContextParameter, SimplifiedSymbols);
            var styles = simplified >= 0 && probe.Inputs[simplified].Values.Count > 1 ? probe.Inputs[simplified].Values.Count : 1;

            // Each value's distinct drawings, across the other inputs.
            var cells = new List<string>[probe.Inputs[input].Values.Count, styles];
            for (var v = 0; v < cells.GetLength(0); v++)
            {
                for (var s = 0; s < styles; s++)
                    cells[v, s] = [];
            }

            foreach (var variant in probe.GetVariants())
            {
                var s = styles > 1 ? variant.Values[simplified] : 0;
                var parts = cells[variant.Values[input], s];
                foreach (var part in variant.Outcome.Parts.Where(IsDrawing))
                {
                    if (!parts.Contains(part, StringComparer.Ordinal))
                        parts.Add(part);
                }
            }

            if (Enumerable.Range(0, styles).All(s => Enumerable.Range(1, cells.GetLength(0) - 1).All(v => cells[v, s].SequenceEqual(cells[0, s]))))
                continue;

            html.Append("<h3>").Append(page.Link(featureKey)).Append(probe.IsPartial ? " <span class=\"badge\">Partial</span>" : string.Empty).Append("</h3>")
                .Append("<div class=\"scroll\"><table class=\"variants\"><thead><tr><th>").Append(Html.E(ReferenceWords.Capitalise(RuleConditionText.SentenceCase(attribute.Name)))).Append("</th>");
            for (var s = 0; s < styles; s++)
            {
                html.Append("<th>").Append(styles > 1 ? StyleName(probe.Inputs[simplified].Values[s]) : "Drawn").Append("</th>");
            }

            html.Append("</tr></thead><tbody>");
            for (var v = 0; v < cells.GetLength(0); v++)
            {
                html.Append("<tr><th>").Append(InputValue(page, probe.Inputs[input], v, withName: false)).Append("</th>");
                for (var s = 0; s < styles; s++)
                    html.Append("<td>").Append(await PartsAsync(page, cells[v, s]).ConfigureAwait(false)).Append("</td>");
                html.Append("</tr>");
            }

            html.Append("</tbody></table></div>");
        }

        if (html.Length > 0)
        {
            page.Raw(
                "Symbols by value",
                "<p class=\"note\">What each value draws, across the values of the other attributes and settings the rule reads.</p>" + html);
        }
    }

    // Before and after (C4): for each feature type whose probe varies the
    // setting, the drawings that change when it is turned on or off; for a
    // number, those that change as an attribute compared with it crosses the
    // value it was probed at.
    private async Task BeforeAfterAsync(Page page, DisplaySettingEntry setting)
    {
        if (_index.Probes!.SettingValue(setting.Code) is { } probedAt)
        {
            await EitherSideAsync(page, setting, probedAt).ConfigureAwait(false);
            return;
        }

        var html = new StringBuilder();
        var total = 0;
        foreach (var featureKey in FeatureTypes(setting.ConditionedFeatureTypes))
        {
            if (_index.Probes!.Find(featureKey.Code) is not { } probe)
                continue;
            var input = IndexOf(probe, ProbeInputKind.ContextParameter, setting.Code);
            if (input < 0 || probe.Inputs[input].Values.Count != 2)
                continue;

            var pairs = new List<(List<string> Before, List<string> After)>();
            var values = new int[probe.Inputs.Count];
            foreach (var variant in probe.GetVariants())
            {
                if (variant.Values[input] != 0)
                    continue;
                for (var i = 0; i < values.Length; i++)
                    values[i] = variant.Values[i];
                values[input] = 1;
                var other = OutcomeIndex(probe, values);
                if (other < 0)
                    continue;
                var before = variant.Outcome.Parts.Where(IsDrawing).ToList();
                var after = probe.Outcomes[other].Parts.Where(IsDrawing).ToList();
                if (before.SequenceEqual(after, StringComparer.Ordinal)
                    || pairs.Any(p => p.Before.SequenceEqual(before, StringComparer.Ordinal) && p.After.SequenceEqual(after, StringComparer.Ordinal)))
                {
                    continue;
                }

                pairs.Add((before, after));
            }

            if (pairs.Count == 0)
                continue;
            total += pairs.Count;
            html.Append("<h3>").Append(page.Link(featureKey)).Append(probe.IsPartial ? " <span class=\"badge\">Partial</span>" : string.Empty).Append("</h3>")
                .Append("<table class=\"pairs\"><thead><tr><th>").Append(Html.E(ReferenceWords.SettingValue(probe.Inputs[input].Values[0])))
                .Append("</th><th>").Append(Html.E(ReferenceWords.SettingValue(probe.Inputs[input].Values[1]))).Append("</th></tr></thead><tbody>");
            foreach (var (before, after) in pairs.Take(MaxPairs))
            {
                html.Append("<tr><td>").Append(await PartsAsync(page, before).ConfigureAwait(false)).Append("</td><td>")
                    .Append(await PartsAsync(page, after).ConfigureAwait(false)).Append("</td></tr>");
            }

            html.Append("</tbody></table>");
            if (pairs.Count > MaxPairs)
                html.Append(CultureInfo.InvariantCulture, $"<p class=\"note\">and {pairs.Count - MaxPairs} more pairs</p>");
        }

        if (html.Length > 0)
        {
            page.Raw(
                "Before and after",
                string.Create(CultureInfo.InvariantCulture, $"<p class=\"note\">{total} drawings change with this setting, with every other input the same.</p>") + html);
        }
    }

    // A number's pairs (#1788): the setting was held at its probed value,
    // apart from the other numbers', while the attributes compared with it
    // were probed a step either side. A pair is two combinations that differ
    // only in such an attribute, just below the value then just above, so it
    // is this setting's own.
    private async Task EitherSideAsync(Page page, DisplaySettingEntry setting, double probedAt)
    {
        var html = new StringBuilder();
        var total = 0;
        var value = Metres(probedAt);
        foreach (var featureKey in FeatureTypes(setting.ConditionedFeatureTypes))
        {
            if (_index.Probes!.Find(featureKey.Code) is not { } probe)
                continue;

            var rows = new List<(int Input, double Low, double High, List<string> Before, List<string> After)>();
            var values = new int[probe.Inputs.Count];
            foreach (var straddle in _index.SettingStraddles(probe, setting.Code))
            {
                foreach (var variant in probe.GetVariants())
                {
                    if (variant.Values[straddle.Input] != straddle.Below || variant.Outcome.IsError)
                        continue;
                    for (var i = 0; i < values.Length; i++)
                        values[i] = variant.Values[i];
                    values[straddle.Input] = straddle.Above;
                    var other = OutcomeIndex(probe, values);
                    if (other < 0 || probe.Outcomes[other].IsError)
                        continue;
                    var before = variant.Outcome.Parts.Where(IsDrawing).ToList();
                    var after = probe.Outcomes[other].Parts.Where(IsDrawing).ToList();
                    if (before.SequenceEqual(after, StringComparer.Ordinal)
                        || rows.Any(r => r.Before.SequenceEqual(before, StringComparer.Ordinal) && r.After.SequenceEqual(after, StringComparer.Ordinal)))
                    {
                        continue;
                    }

                    rows.Add((straddle.Input, straddle.Low, straddle.High, before, after));
                }
            }

            if (rows.Count == 0)
                continue;
            total += rows.Count;
            html.Append("<h3>").Append(page.Link(featureKey)).Append(probe.IsPartial ? " <span class=\"badge\">Partial</span>" : string.Empty).Append("</h3>")
                .Append(CultureInfo.InvariantCulture, $"<table class=\"pairs\"><thead><tr><th>Attribute</th><th>Below {Html.E(value)}</th><th>Above {Html.E(value)}</th></tr></thead><tbody>");
            foreach (var (input, low, high, before, after) in rows.Take(MaxPairs))
            {
                html.Append("<tr><th>").Append(InputName(page, probe.Inputs[input]))
                    .Append(' ').Append(Html.E(Metres(low))).Append(" → ").Append(Html.E(Metres(high)))
                    .Append("</th><td>").Append(await PartsAsync(page, before).ConfigureAwait(false)).Append("</td><td>")
                    .Append(await PartsAsync(page, after).ConfigureAwait(false)).Append("</td></tr>");
            }

            html.Append("</tbody></table>");
            if (rows.Count > MaxPairs)
                html.Append(CultureInfo.InvariantCulture, $"<p class=\"note\">and {rows.Count - MaxPairs} more pairs</p>");
        }

        if (html.Length > 0)
        {
            var name = Html.E(RuleConditionText.SentenceCase(setting.Name));
            page.Raw(
                "Before and after",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"<p class=\"note\">{total} drawings change as an attribute crosses {Html.E(value)}, with {name} {Html.E(value)} and every other input the same. The rules compare the two, so the same drawings change either side of any value {name} is set to.</p>")
                + html);
        }
    }

    private static string Metres(double value) => value.ToString("0.##", CultureInfo.InvariantCulture) + " m";

    // ---- Outcomes ----

    private async Task<string> OutcomeAsync(Page page, ProbeOutcome outcome)
    {
        var html = new StringBuilder();
        if (outcome.IsError)
            html.Append("<span class=\"badge\" title=\"The rule raised an error, so the catalogue's default symbology was drawn.\">Rule error</span> ");
        html.Append(await PartsAsync(page, outcome.Parts).ConfigureAwait(false));
        return html.ToString();
    }

    private async Task<string> PartsAsync(Page page, IReadOnlyList<string> parts)
    {
        if (parts.Count == 0)
            return "<span class=\"none\">Nothing drawn</span>";
        var html = new StringBuilder("<span class=\"parts\">");
        var shown = 0;
        foreach (var part in parts)
        {
            if (shown == MaxCellParts)
            {
                html.Append(CultureInfo.InvariantCulture, $"<span class=\"more\">+{parts.Count - shown}</span>");
                break;
            }

            html.Append(await PartAsync(page, part).ConfigureAwait(false));
            shown++;
        }

        return html.Append("</span>").ToString();
    }

    private async Task<string> PartAsync(Page page, string part)
    {
        var colon = part.IndexOf(':', StringComparison.Ordinal);
        var (kind, id) = colon < 0 ? (part, string.Empty) : (part[..colon], part[(colon + 1)..]);
        if (PenUse.FromPart(part) is { } plain)
            return await PenPartAsync(page, part, plain).ConfigureAwait(false);
        switch (kind)
        {
            case "symbol":
            case "line":
            case "fill":
                {
                    var refKind = kind switch { "symbol" => ReferenceKind.Symbol, "line" => ReferenceKind.LineStyle, _ => ReferenceKind.AreaFill };
                    var key = new ReferenceKey(_index.Spec, refKind, id);
                    var glyph = new LeadGlyph(
                        refKind switch { ReferenceKind.Symbol => LeadGlyphKind.Symbol, ReferenceKind.LineStyle => LeadGlyphKind.LineStyle, _ => LeadGlyphKind.AreaFill },
                        key,
                        id);
                    var src = await _glyphs.PathAsync(glyph, _palette, _cancellationToken).ConfigureAwait(false);
                    var tile = Tile(page.Path, src, _palette, "small");
                    return _index.TryGet(key, out var entry)
                        ? $"<a class=\"part\" href=\"{Html.E(ReferenceSite.Href(page.Path, ReferenceSite.PageOf(entry.Key)))}\" title=\"{Html.E(id)}\">{tile}<span class=\"id\">{Html.E(id)}</span></a>"
                        : $"<span class=\"part\" title=\"{Html.E(id)}\">{tile}<span class=\"id\">{Html.E(id)}</span></span>";
                }

            case "colour":
                {
                    var glyph = new LeadGlyph(LeadGlyphKind.Area, new ReferenceKey(_index.Spec, ReferenceKind.FeatureType, id), Tokens: [id]);
                    var src = await _glyphs.PathAsync(glyph, _palette, _cancellationToken).ConfigureAwait(false);
                    return $"<span class=\"part\" title=\"Colour fill {Html.E(id)}\">{Tile(page.Path, src, _palette, "small")}<span class=\"id\">{Html.E(id)}</span></span>";
                }

            case "text":
                return $"<span class=\"part text\" title=\"Text\">“{Html.E(id)}”</span>";

            default:
                return $"<span class=\"part\">{Html.E(part)}</span>";
        }
    }

    // A plain line: a short sample in its pen, named by its colour, "Line:
    // Depth contour", not by the "_simple_" line style it has no entry for (#1750).
    private async Task<string> PenPartAsync(Page page, string part, PenUse pen)
    {
        var glyph = new LeadGlyph(LeadGlyphKind.Pen, new ReferenceKey(_index.Spec, ReferenceKind.FeatureType, part), Pen: pen);
        var src = await _glyphs.PathAsync(glyph, _palette, _cancellationToken).ConfigureAwait(false);
        var colour = await _glyphs.ColourNameAsync(pen.Token, _cancellationToken).ConfigureAwait(false);
        var label = colour is { Length: > 0 } ? $"Line: {char.ToUpperInvariant(colour[0])}{colour[1..]}" : "Line";
        var title = pen.Token.StartsWith('#') ? label : $"{label} ({pen.Token}, {pen.Width.ToString("0.##", CultureInfo.InvariantCulture)} mm, {pen.Dash})";
        return $"<span class=\"part\" title=\"{Html.E(title)}\">{Tile(page.Path, src, _palette, "small")}<span class=\"id\">{Html.E(label)}</span></span>";
    }

    // ---- Inputs ----

    private string InputName(Page page, ProbeInput input) => input.Kind switch
    {
        ProbeInputKind.Primitive => "Geometry",
        ProbeInputKind.Attribute => _index.TryGet(new ReferenceKey(_index.Spec, ReferenceKind.Attribute, input.Code), out var a)
            ? page.Link(a.Key, RuleConditionText.SentenceCase(a.Name))
            : Html.E(input.Code),
        _ => _index.TryGet(new ReferenceKey(_index.Spec, ReferenceKind.DisplaySetting, input.Code), out var s)
            ? page.Link(s.Key, RuleConditionText.SentenceCase(s.Name))
            : Html.E(input.Code),
    };

    // An input's name as plain text, for a selector's label.
    private string InputNameText(ProbeInput input) => ReferenceWords.Capitalise(input.Kind switch
    {
        ProbeInputKind.Primitive => "Geometry",
        ProbeInputKind.Attribute => _index.TryGet(new ReferenceKey(_index.Spec, ReferenceKind.Attribute, input.Code), out var a) ? RuleConditionText.SentenceCase(a.Name) : input.Code,
        _ => _index.TryGet(new ReferenceKey(_index.Spec, ReferenceKind.DisplaySetting, input.Code), out var s) ? RuleConditionText.SentenceCase(s.Name) : input.Code,
    });

    // A value of an input as plain text, for a selector's option.
    private string InputValueText(ProbeInput input, int index)
    {
        var raw = input.Values[index];
        return input.Kind switch
        {
            ProbeInputKind.Primitive => ReferenceWords.Capitalise(RuleConditionText.Geometry(raw)),
            ProbeInputKind.Attribute when raw is null => "not given",
            ProbeInputKind.Attribute => _index.TryGet(new ReferenceKey(_index.Spec, ReferenceKind.Attribute, input.Code), out var e) && e is AttributeEntry attribute && attribute.ListedValuesOf(raw) is { } listed
                ? string.Join(", ", listed.Select(l => l.Label))
                : raw,
            _ => ReferenceWords.SettingValue(raw),
        };
    }

    // A value of an input in words: a listed value's label, linked to its
    // row; a setting's On or Off; a geometry's name.
    private string InputValue(Page page, ProbeInput input, int index, bool withName)
    {
        var raw = input.Values[index];
        string value;
        switch (input.Kind)
        {
            case ProbeInputKind.Primitive:
                value = Html.E(ReferenceWords.Capitalise(RuleConditionText.Geometry(raw)));
                return value;

            case ProbeInputKind.Attribute:
                {
                    var attribute = _index.TryGet(new ReferenceKey(_index.Spec, ReferenceKind.Attribute, input.Code), out var e) ? e as AttributeEntry : null;
                    if (raw is null)
                    {
                        value = "<span class=\"none\">not given</span>";
                    }
                    else if (attribute?.ListedValuesOf(raw) is { } listed)
                    {
                        value = string.Join(", ", listed.Select(l =>
                            $"<a class=\"term\" href=\"{Html.E(ReferenceSite.Href(page.Path, ReferenceSite.PageOf(attribute.Key)))}#{ReferenceSite.ValueAnchor(l.Code)}\">{Html.E(l.Label)}</a>"));
                    }
                    else
                    {
                        value = Html.E(raw);
                    }

                    break;
                }

            default:
                value = Html.E(withName ? ReferenceWords.SettingValue(raw).ToLowerInvariant() : ReferenceWords.SettingValue(raw));
                break;
        }

        return withName ? $"{InputName(page, input)} {(input.Kind == ProbeInputKind.ContextParameter ? "is" : "=")} {value}" : value;
    }

    private static string StyleName(string? simplified) =>
        string.Equals(simplified, "false", StringComparison.OrdinalIgnoreCase) ? "Paper chart" : "Simplified";

    private static bool IsDrawing(string part) => !part.StartsWith("text:", StringComparison.Ordinal);

    private static int IndexOf(FeatureTypeProbe probe, ProbeInputKind kind, string code)
    {
        for (var i = 0; i < probe.Inputs.Count; i++)
        {
            if (probe.Inputs[i].Kind == kind && string.Equals(probe.Inputs[i].Code, code, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    // The outcome index of a combination, or -1 when it names none.
    private static int OutcomeIndex(FeatureTypeProbe probe, IReadOnlyList<int> values)
    {
        var offset = 0;
        for (var i = 0; i < probe.Inputs.Count; i++)
        {
            var count = Math.Max(1, probe.Inputs[i].Values.Count);
            if (values[i] < 0 || values[i] >= count)
                return -1;
            offset = (offset * count) + values[i];
        }

        return offset < probe.Variants.Count ? probe.Variants[offset] : -1;
    }

    // Every combination of indexes below each count, the first varying slowest.
    private static IEnumerable<int[]> Combinations(IReadOnlyList<int> counts)
    {
        var current = new int[counts.Count];
        while (true)
        {
            yield return [.. current];
            var i = counts.Count - 1;
            while (i >= 0 && ++current[i] == counts[i])
            {
                current[i] = 0;
                i--;
            }

            if (i < 0)
                yield break;
        }
    }
}
