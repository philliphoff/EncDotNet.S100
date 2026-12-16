# S-131 bundled catalogues

This folder holds the IHO S-131 Marine Harbour Infrastructure feature
catalogue and portrayal catalogue, copied unchanged from the IHO repository.
The S-131 portrayal catalogue uses the S-100 Part 9A Lua portrayal, not XSLT;
it's the only GML product in this repository that does.

The catalogues are in the `2.0.0/` edition folder, named after the feature
catalogue's `versionNumber`. A later edition goes in a folder of its own beside
it; `CatalogueEditions` then chooses one per dataset (see the
[Specifications README](../../README.md)).

## Source

| Item | Value |
|---|---|
| Upstream repository | `iho-ohi/S-131-Product-Specification-Development` |
| Upstream commit | `1a6ff0c` (tag `ed2.0.0`, 2026-10-15) |
| Feature catalogue edition | 2.0.0, `FC/131_FC_2.0.0.20260901.xml` (version date 2026-09-01) |
| Portrayal catalogue edition | 2.0.0, `PC/2.0.0` |
| Date copied | 2026-12-16 |

S-131 Edition 2.0.0 entered into force on 10 October 2026. Earlier copies of
this folder came from commit `46eb6c7`, which the IHO tagged `ed2.0.0` before
the final release and later re-tagged.

## Layout

```text
S131/
├── README.md                     ← this file
└── 2.0.0/
    ├── fc/
    │   └── FeatureCatalogue.xml      ← FC/131_FC_2.0.0.20260901.xml
    ├── pc/
    │   ├── portrayal_catalogue.xml   ← PC/2.0.0/portrayal_catalogue.xml
    │   ├── Rules/                    ← PC/2.0.0/Rules/*.lua (41 files)
    │   ├── Symbols/                  ← PC/2.0.0/Symbols/*.svg and *.css (9 files)
    │   ├── LineStyles/               ← PC/2.0.0/LineStyles/*.xml (1 file)
    │   └── ColorProfiles/            ← PC/2.0.0/ColorProfiles/*.xml (1 file)
```

## Changes

None. Every file is byte-identical to the upstream original, including its
line endings (upstream mixes CRLF and LF), so don't edit them here. If the Lua
engine (MoonSharp, Lua 5.2) needs an adaptation, put it in the dataset library
rather than in this folder, as S-411 does with its adapter in
[`src/EncDotNet.S100.Datasets.S411/Adapter`](https://github.com/philliphoff/EncDotNet.S100/tree/main/src/EncDotNet.S100.Datasets.S411/Adapter).

## Known defects in the published catalogue

Upstream fixed these after the `ed2.0.0` tag (commits `221946b`, `f0211d4`
and `8fe89bd`, 2026-11-10). The bundled files keep the published edition;
workarounds, if any, belong to the portrayal workaround registry
([#2087](https://github.com/philliphoff/EncDotNet.S100/issues/2087)).

- `Rules/MooringWarpingFacility.lua` adds no line instruction for curve and
  surface facilities, so they draw nothing (upstream issue #101).
- `LineStyles/QUESMRK1.xml` uses the symbol `EMQUESM1`, which the catalogue
  neither lists nor ships.
- Viewing group 36050 is used by a rule but not declared in
  `portrayal_catalogue.xml`.

This one is still present on upstream `main` (`8fe89bd`):

- `ProcessNauticalInformation` in `Rules/S100Scripting.lua` looks for an
  `information` attribute on information types reached through
  `AdditionalInformation`/`theInformation`. The feature catalogue binds that
  association only to `NauticalInformation`, which keeps its text under
  `textContent/information`, so associated information never raises the
  information indicator (viewing group 90020). Features that carry
  `information` themselves still raise it.
