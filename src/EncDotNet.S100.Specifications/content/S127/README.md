# S-127 bundled catalogues

This folder holds the IHO S-127 Marine Traffic Management feature catalogue and
portrayal catalogue, copied unchanged from the IHO repository. The Edition
2.0.0 portrayal catalogue uses the S-100 Part 9A Lua portrayal, not XSLT.

The catalogues are in the `2.0.0/` edition folder, named after the feature
catalogue's `versionNumber`. A later edition goes in a folder of its own beside
it; `CatalogueEditions` then chooses one per dataset (see the
[Specifications README](../../README.md)).

| Folder | Feature catalogue `versionNumber`, `versionDate` | Portrayal catalogue `version` |
|---|---|---|
| `2.0.0/` | 2.0.0, 2026-09-01 | 2.0.0 |

## Source

| Item | Value |
|---|---|
| Upstream repository | `iho-ohi/S-127-Product-Specification-Development` |
| Upstream commit | `18fa060` (tag `ed2.0.0`, 2026-10-15) |
| Feature catalogue edition | 2.0.0, `FC/127_FC_2.0.0.20260901.xml` (version date 2026-09-01) |
| Portrayal catalogue edition | 2.0.0, `PC/2.0.0` (Lua) |
| Date copied | 2026-12-16 |

Earlier copies of this folder held a pre-release feature catalogue (version
date 2026-03-13, which differs from the final one only in definition source
identifiers and the date) and a pre-release XSLT portrayal catalogue. Their
upstream commit wasn't recorded.

## Layout

```text
S127/
├── README.md                     ← this file
└── 2.0.0/
    ├── fc/
    │   └── FeatureCatalogue.xml      ← FC/127_FC_2.0.0.20260901.xml
    └── pc/
        ├── portrayal_catalogue.xml   ← PC/2.0.0/portrayal_catalogue.xml
        ├── Rules/                    ← PC/2.0.0/Rules/*.lua (29 files)
        ├── Symbols/                  ← PC/2.0.0/Symbols/*.svg and *.css (7 files)
        ├── LineStyles/               ← PC/2.0.0/LineStyles/*.xml (2 files)
        └── ColorProfiles/            ← PC/2.0.0/ColorProfiles/*.xml (1 file)
```

The empty upstream `PC/2.0.0/README.md` isn't copied.

## Changes

None. Every file is byte-identical to the upstream original, including its
line endings (upstream mixes CRLF and LF), so don't edit them here. Adapt the
rules in code, through the portrayal workaround registry
([#2087](https://github.com/philliphoff/EncDotNet.S100/issues/2087)) once it
exists, rather than in this folder.

## Known quirks in the published catalogue

None of these needs a workaround today.

- `portrayal_catalogue.xml` lists `ISPSCodeSecurityLevel.lua`, but the file is
  `Rules/IspsCodeSecurityLevel.lua`. `EmbeddedAssetSource` falls back to a
  case-insensitive lookup, and the Lua `require()` loader resolves module
  names case-insensitively, so the rule loads on case-sensitive file systems.
  The rule id `ConcentrationofShippingHazardArea` also differs in case from
  its file and from the feature code `main.lua` requires.
- `Rules/TextPlacement.lua` defines an empty function that returns no viewing
  group, so `TextPlacement` features fall back to the `Default` rule
  (`QUESMRK1`).
- Several rules handle only some geometry types (for example `PilotService`
  only surfaces); other geometries fall back to the `Default` rule.
- No S-127 rule calls `ProcessNauticalInformation` from
  `Rules/S100Scripting.lua`, so associated information never raises an
  information indicator. The rules read associations only when they place a
  feature name: `GetFeatureAssociations('TextAssociation')` and
  `GetFeatureAssociations('StructureEquipment', 'theEquipment')`, the second
  an S-101 association that S-127 doesn't define (it answers an empty list).
