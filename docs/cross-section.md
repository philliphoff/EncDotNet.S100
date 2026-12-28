# Depth cross sections

A cross section shows the seabed and the water above it along a straight line
between two points, A and B. It answers two questions for a channel or a
berth: how deep is it across here, and how wide is the part that's deep enough?
In SoundCharts it's the **Cross section** tool and tab. In your own code it's
`CrossSection` in the `EncDotNet.S100.Navigation` package; see
[Cross sections](../src/EncDotNet.S100.Navigation/README.md) in its README.

The results are an aid for exploring the data, not for navigation.

## Draw a section

1. Load a dataset with depths: S-102, or an S-101 or S-57 chart. Load S-104 for
   the water level.
2. Choose **View** > **Appearance** > **Cross Section Mode**, or press Ctrl+D
   (⌘D on macOS).
3. Click A, then B. The **Cross section** tab opens under the map. If the line
   ends up behind it, the map moves.

There's one section at a time. It stays on the map, in both maps of a split, when
you turn the tool off with Esc. **Close section** removes the line and goes
back to the tab you had open.

While the tool is on:

- Drag A or B to move an end, or the line between them to move all of it.
- Press Backspace to place B again. Press it twice to remove the line.
- Click anywhere else to start a new line.

You can also type either end's position in the tab, in any form that
**Measure** accepts. **Swap ends** mirrors the section.

## Read the width

**Navigable width** is the longest single stretch of the line that's deep
enough. Other stretches are listed under it and never added to it, because a
vessel can't use two at once. Widths are rounded down to a whole metre.

`≥` in front of a width means the real one may be larger. The stretch ends at a
gap in the data or at the end of the line, or its depths are the minimums of
depth areas.

The width is measured along the line, so draw the line square to the channel. A
line that's 20° off overstates the width by 6%.

A charted danger within 50 m of the line ends a stretch when it's too shallow
or its depth is unknown.

### The depth you need

The line under the width always says which depth it's measured against:

| Source | When it's used |
|---|---|
| Draft + squat + required UKC of the route leg the line crosses | The active route has a draft. If the line crosses several legs, the one that needs most. |
| The same, for the route's deepest leg | The active route has a draft, but the line crosses no leg that has one. |
| **Safety Depth** from the mariner settings | There's no active route with a draft. |

You can change the values for this section in the tab. They're marked **Changed
for this section**, they don't change the route or your settings, and they're
forgotten when you close the section. **Reset** goes back to the route's values
or to **Safety Depth**.

The needed depth doesn't change with the water level. When no water level can
be used, the width is measured at chart datum and the tab says so.

## Read the plot

Heights are relative to chart datum, marked **CD**, with A on the left. The
seabed stays still. The water surface, the keel and the needed depth move with
the water level.

| Drawn as | What it is |
|---|---|
| Brown edge and fill | The seabed. The band along it is the S-102 uncertainty. |
| Solid blue line | The water surface at the view time; dashed when it's predicted. |
| Dotted blue lines | High and low water (HW and LW) for the day, in local time or UTC as you've set. They're left out when the data doesn't cover the whole day. |
| Solid black line | The keel: draft + squat under the surface. Only with a draft. |
| Dashed orange line | The needed depth under the surface. |
| Green bracket and tint | The stretches that are deep enough, with their widths. |
| ✕ on a red line | A danger that ends a stretch. A grey one is deep enough. A dashed line has no charted depth. |
| Hatching, **No depth** or **Land** | No usable depth. A lone sounding nearby isn't enough. |

Heights are drawn larger than distances. **Vertical ×8.0** in the corner says how
much, so a steep-looking bank may be gentle.

Point at the plot to see the depth there and a dot at the same place on the map.
With the plot focused, the Left and Right arrow keys move the mark, Shift moves
it further, and Home and End go to the ends.

Depths come from the same sources, in the same order, as a
[route check](route-checks.md): S-102 first, then dredged areas and depth
areas from the chart. An area has one minimum depth, so it's drawn as a step,
with hatching down to its maximum.

## Change the time

The section follows the view time. Step or drag the **Timeline**, or use the
tide curve beside the section, to see the width change with the water level.

In a split map, each map marks the width at its own time. The tab shows the
active map's section, and names the map in front of the time.

When the view time is outside the water level data there's no width. The tab
says where the data starts or ends and has a button that goes there.

### Use the tide curve

The curve beside the section is the water level for the calendar day of the view
time, in local time or UTC as you've set. It's read at the line's deepest
charted point and has the section's height scale, so the water surface runs
straight across to its point on the curve. It's dashed when it's predicted, and
it stops where the data does. Without a water level that day there's no curve.

Drag the curve, or click it, to move the view time. This is the time of the whole
app, so the map and the **Timeline** move too, and it leaves Live. **Go live**
returns. The buttons above the curve, such as **HW 12:40**, go to each high and
low water.

With the curve focused:

| Key | Moves the time |
|---|---|
| Arrow keys | 10 minutes |
| Page Up, Page Down | One hour later or earlier |
| Home, End | To the start or end of the day |
| N | Back to Live |

### Find when it's wide enough

The navigable width over the day is drawn under the curve. Enter a **Needed
width** in metres to see when the line is at least that wide, such as
`100 m or more 08:40–16:50`. When it isn't wide enough at the view time, a
button such as **Next at 08:40** goes to the next time it is. If that isn't on
the same day, the tab looks up to 15 days ahead, as far as there's a water
level.

The width is worked out at least every 10 minutes and at each step of the water
level data. A listed time starts and ends at a time when the line was wide
enough, so the real one can be a little longer.

## When the chart shows something else

The section always includes the water level it can use. The chart beside it
may not, so the width can cross water that the chart shades as too shallow. The
tab says so at its lower right:

| The tab says | What it means |
|---|---|
| The section includes the water level, the chart doesn't | **Water level adjustment** is **Off**. **Show on chart** sets it to **At view time**. The section never changes the setting by itself. |
| Chart still shows 09:40 | The section follows the view time at once, but redrawing the chart can take several seconds. The note goes when the chart catches up. |
| Chart still shows charted depths | The setting was just turned on, and the chart isn't redrawn yet. |
| The chart doesn't add the water level to S-57 depths | The setting doesn't apply to this product. |
| The chart doesn't add the water level: a vertical datum isn't declared | The chart leaves these depths as charted unless **Apply anyway when datum is not declared** is on. |

The **DEPTHS** indicator in the status bar always describes the chart.

## When a chart on the line wasn't read

SoundCharts reads the cells of a large exchange set only as they're needed, so
it reads those on the line before it draws the section. If one can't be read,
the tab says "1 dataset on the line wasn't read, so the section doesn't show
it." Treat the depths and the width as incomplete.

## When the water level isn't used

The tab says in words when the water level is missing or weak:

| The tab says | What it means |
|---|---|
| S-104 on another datum · water level not applied | The depths and the water level have different vertical datums. Depths are at chart datum. |
| No water level here · depths are at chart datum | No S-104 dataset or tide prediction covers the line. |
| Datums not confirmed | A dataset doesn't declare its vertical datum. The water level is applied anyway. |
| Predicted | The water level is a tide prediction. It leaves out wind, pressure and river flow. |

## Use it from an agent

The SoundCharts [MCP server](mcp-server.md) has `set_cross_section`,
`get_cross_section` and `clear_cross_section`, which work on the section in the
window.
