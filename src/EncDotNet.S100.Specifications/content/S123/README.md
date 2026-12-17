# S-123 bundled catalogues

This folder holds the IHO S-123 Marine Radio Services feature catalogue and
portrayal catalogue, copied unchanged from the IHO repository. The S-123
portrayal catalogue uses the S-100 Part 9A Lua portrayal, not XSLT; the
generic GML Lua host draws it.

The catalogues are in the `2.0.0/` edition folder, named after the feature
catalogue's `versionNumber`. A later edition goes in a folder of its own beside
it; `CatalogueEditions` then chooses one per dataset (see the
[Specifications README](../../README.md)).

## Source

| Item | Value |
|---|---|
| Upstream repository | `iho-ohi/S-123-Product-Specification-Development` |
| Upstream commit | `5e0ad7a766bbf15ebabe1610891ccec7ab32a14e` (tag `ed2.0.0`, 2026-10-15) |
| Feature catalogue edition | 2.0.0, `FC/S-123_FC_Ed.2.0.0_20260901.xml` (version date 2026-09-01) |
| Portrayal catalogue edition | 2.0.0, `PC/2.0.0` |
| Date copied | 2026-12-16 |

S-123 Edition 2.0.0 entered into force on 10 October 2026.

## Layout

```text
S123/
├── README.md                     ← this file
└── 2.0.0/
    ├── fc/
    │   └── FeatureCatalogue.xml      ← FC/S-123_FC_Ed.2.0.0_20260901.xml
    └── pc/
        ├── portrayal_catalogue.xml   ← PC/2.0.0/portrayal_catalogue.xml
        ├── Rules/                    ← PC/2.0.0/Rules/*.lua (18 files)
        ├── Symbols/                  ← PC/2.0.0/Symbols/*.svg and *.css (8 files)
        ├── LineStyles/               ← PC/2.0.0/LineStyles/*.xml (1 file)
        └── ColorProfiles/            ← PC/2.0.0/ColorProfiles/*.xml (1 file; Day, Dusk, Night)
```

The upstream sample datasets under `GML/` aren't copied. The repository's
tests use synthetic fixtures in `tests/datasets/S123/` instead.

## Changes

None. Every file is byte-identical to the upstream original, so don't edit
them here. If the Lua engine needs an adaptation, put it in Core or the
dataset library rather than in this folder.

## Known defects in the published catalogue

The bundled files keep the published edition. Workarounds belong to the
portrayal workaround registry (encoding-independent portrayal design note §6)
and are registered in `S123PortrayalWorkarounds` in
`src/EncDotNet.S100.Datasets.S123/`.

- `Rules/SectorLimit.lua` emits `ArcByRadius` and `AugmentedPath` for the arc
  between a station's two sector legs, but no `LineInstruction` after them,
  so the arc draws nothing. The two legs draw.
- The display modes leave out every viewing group the rules draw in. Every
  feature rule draws in 31020, labels add text groups 11 (`RadioStation.lua`)
  and 32 (`main.lua`), the `Default` fallback rule draws in 21010, and
  `S100Scripting.lua` adds 90020, 90021 and 90022 to information and
  date-dependent symbols. `portrayal_catalogue.xml` declares only 11 and
  38010, and its single viewing-group layer (id `1`), which `DisplayBase`,
  `StandardDisplay` and `OtherInformation` all list, holds only 38010 (S-100
  Part 9 §9-13.3.12 to §9-13.3.18). The viewer resolves a display category
  through the catalogue's display mode, layer and viewing group, not by the
  group's number, and hides an instruction when any of its groups is hidden
  (Part 9 §9-11.1.3). So the published catalogue draws S-123 only under the
  **All** category. The `s123.viewing-group-layer` workaround (hook H1)
  serves an overlay of `portrayal_catalogue.xml` that adds 11, 32, 21010,
  31020, 90020, 90021 and 90022 to layer `1` and declares those that aren't
  declared, so S-123 draws the same in Display Base, Standard, Other and All.
  It applies while a group the rules emit is in no display mode; the files
  here are unchanged. Upstream issue:
  [iho-ohi/S-123-Product-Specification-Development#45](https://github.com/iho-ohi/S-123-Product-Specification-Development/issues/45).
- The rules spell the display plane `OverRADAR` and `OverRadar`; the
  catalogue declares `OverRadar`. The drawing-instruction parser reads the
  plane name case-insensitively, so both work.
- `Rules/RadioStation.lua` appends the `status` attribute's numeric code, not
  its label, to the station's text.
