
namespace EncDotNet.S100.Datasets.S57;

/// <summary>
/// Compiled-in seed data for the default <see cref="S57S101Mapping"/>.
/// </summary>
/// <remarks>
/// <para>
/// OBJL/ATTL numeric codes are sourced from the IHO S-57 Object &amp; Attribute
/// Catalogues (Appendix A, Edition 3.1). S-101 codes are taken from the
/// IHO S-101 Feature Catalogue (Edition 1.x) and reconciled against the
/// IHO draft "S-57 to S-101 Conversion Guidance" (S-100WG / S-101 PT 6,
/// January 2021).
/// </para>
/// <para>
/// Most rules are flat 1:1 mappings. Cross-class redirects, per-feature
/// attribute overrides and per-value enum remaps are encoded in-line for
/// the specific cases called out by the IHO conversion guidance.
/// </para>
/// </remarks>
internal static class DefaultRules
{
    public static IEnumerable<S57FeatureRule> FeatureRules()
    {
        // Format: F(OBJL, S57 acronym, S-101 Feature Catalogue code).
        yield return F(2, "AIRARE", "AirportAirfield");
        yield return F(3, "ACHBRT", "AnchorBerth");
        yield return F(4, "ACHARE", "AnchorageArea");
        yield return F(5, "BCNCAR", "CardinalBeacon");
        yield return F(6, "BCNISD", "IsolatedDangerBeacon");
        yield return F(7, "BCNLAT", "LateralBeacon");
        yield return F(8, "BCNSAW", "SafeWaterBeacon");
        yield return F(9, "BCNSPP", "SpecialPurposeGeneralBeacon");
        yield return F(10, "BERTHS", "Berth");
        // BRIDGE — S-65 Annex B (S-57 ENC to S-101 Conversion Guidance,
        // Ed 1.2.0) § 4.8.10: the S-57 list attribute CATBRG is remodelled in
        // S-101 into the enumerations bridgeConstruction, bridgeFunction and
        // categoryOfOpeningBridge plus the Boolean openingBridge, all bound on
        // Bridge only. The CATBRG attribute rule targets
        // categoryOfOpeningBridge (swing 3, lifting 4, bascule 5 and draw 7
        // keep their S-57 codes); this override redirects the remaining
        // values. The translator derives the single openingBridge value from
        // the whole CATBRG list (true when any value denotes an opening
        // bridge), so the per-value openingBridge entries here only record
        // which way values 1 and 2 point.
        //
        // CATBRG 13 (bridge arch) is an IENC extension of the attribute (IENC
        // Feature Catalogue Ed. 2.4, data dictionary IENC, accepted
        // 2012-08-03), so S-65 Annex B does not rule on it. The IEHG "S-57 ENC
        // to S-401 Conversion Guidance" (Ed 1.3.0 draft 2) does, in its Bridge
        // and Span Fixed clauses (3.7 and 3.144): value 13 becomes
        // bridgeConstruction 1. Its rule is applied here rather than only for
        // S-401 because bridgeConstruction 1 is "Arch" in both the S-101 and
        // the S-401 Feature Catalogue, so the mapping is equally correct for a
        // maritime cell that encodes the value.
        //
        // Point is not a permitted Bridge primitive, so a point BRIDGE
        // converts to Landmark (the translator supplies categoryOfLandmark =
        // 26 (bridge)); the bridge-only attributes Landmark does not bind are
        // dropped there. The span decomposition of curve/surface bridges
        // (SpanFixed / SpanOpening + BridgeAggregation) is performed by
        // S57ToS101Translator.
        yield return new S57FeatureRule
        {
            Objl = 11,
            S57Acronym = "BRIDGE",
            DefaultS101Code = "Bridge",
            AttributeOverrides = new Dictionary<string, S57AttributeOverride>(StringComparer.OrdinalIgnoreCase)
            {
                ["CATBRG"] = new S57AttributeOverride
                {
                    S101CodeByValue = new Dictionary<string, string>
                    {
                        ["1"] = "openingBridge",
                        ["2"] = "openingBridge",
                        ["6"] = "bridgeConstruction",
                        ["8"] = "bridgeConstruction",
                        ["9"] = "bridgeFunction",
                        ["10"] = "bridgeConstruction",
                        ["11"] = "bridgeFunction",
                        ["12"] = "bridgeConstruction",
                        ["13"] = "bridgeConstruction",
                    },
                    ValueRemap = new Dictionary<string, string?>
                    {
                        ["1"] = "false", // fixed bridge → openingBridge = False
                        ["2"] = "true",  // opening bridge → openingBridge = True
                        ["6"] = "3",     // pontoon bridge → Pontoon Bridge
                        ["8"] = "5",     // transporter bridge → Transporter Bridge
                        ["9"] = "3",     // footbridge → Pedestrian
                        ["10"] = "2",    // viaduct → Viaduct
                        ["11"] = "4",    // aqueduct → Aqueduct
                        ["12"] = "4",    // suspension bridge → Suspension Bridge
                        ["13"] = "1",    // bridge arch (IENC) → Arch
                    },
                },
            },
            Redirects = [new S57FeatureRedirect
            {
                ConditionPrimitives = [S57GeometryPrimitive.Point],
                TargetS101Code = "Landmark",
                AttributeOverrides = new Dictionary<string, S57AttributeOverride>(StringComparer.OrdinalIgnoreCase)
                {
                    ["CATBRG"] = new S57AttributeOverride { Drop = true },
                    ["VERCLR"] = new S57AttributeOverride { Drop = true },
                    ["VERCCL"] = new S57AttributeOverride { Drop = true },
                    ["VERCOP"] = new S57AttributeOverride { Drop = true },
                    ["VERDAT"] = new S57AttributeOverride { Drop = true },
                },
            }],
        };
        yield return F(13, "BUAARE", "BuiltUpArea");
        yield return F(14, "BOYCAR", "CardinalBuoy");
        yield return F(15, "BOYINB", "InstallationBuoy");
        yield return F(16, "BOYISD", "IsolatedDangerBuoy");
        yield return F(17, "BOYLAT", "LateralBuoy");
        yield return F(18, "BOYSAW", "SafeWaterBuoy");
        yield return F(19, "BOYSPP", "SpecialPurposeGeneralBuoy");
        yield return F(28, "CHKPNT", "Checkpoint");
        // COALNE — IHO Conversion Guidance § 4.5.1: default is Coastline;
        // CATCOA is selectively redirected to natureOfSurface for surface-type
        // values (sandy/stony/shingly/coral/shelly shore). Other CATCOA
        // values pass through to categoryOfCoastline (the rule default).
        yield return new S57FeatureRule
        {
            Objl = 30,
            S57Acronym = "COALNE",
            DefaultS101Code = "Coastline",
            AttributeOverrides = new Dictionary<string, S57AttributeOverride>(StringComparer.OrdinalIgnoreCase)
            {
                ["CATCOA"] = new S57AttributeOverride
                {
                    S101CodeByValue = new Dictionary<string, string>
                    {
                        ["3"] = "natureOfSurface",
                        ["4"] = "natureOfSurface",
                        ["5"] = "natureOfSurface",
                        ["9"] = "natureOfSurface",
                        ["11"] = "natureOfSurface",
                    },
                    ValueRemap = new Dictionary<string, string?>
                    {
                        ["3"] = "4",   // sandy → sand
                        ["4"] = "5",   // stony → stone
                        ["5"] = "7",   // shingly → pebbles
                        ["9"] = "14",  // coral reef → coral
                        ["11"] = "17", // shelly → shells
                    },
                },
            },
        };
        // CTRPNT — IHO Conversion Guidance § 4.3: drop in general; redirect
        // CATCTR ∈ {1, 5} to Landmark with value-remapped categoryOfLandmark.
        yield return new S57FeatureRule
        {
            Objl = 33,
            S57Acronym = "CTRPNT",
            DefaultS101Code = null,
            Redirects = [new S57FeatureRedirect
            {
                ConditionAttribute = "CATCTR",
                ConditionValues = ["1", "5"],
                TargetS101Code = "Landmark",
                AttributeOverrides = new Dictionary<string, S57AttributeOverride>(StringComparer.OrdinalIgnoreCase)
                {
                    ["CATCTR"] = new S57AttributeOverride
                    {
                        S101Code = "categoryOfLandmark",
                        ValueRemap = new Dictionary<string, string?>
                        {
                            ["1"] = "22", // triangulation mark
                            ["5"] = "23", // boundary mark
                        },
                    },
                },
            }],
        };
        yield return F(35, "CRANES", "Crane");
        yield return F(42, "DEPARE", "DepthArea");
        yield return F(43, "DEPCNT", "DepthContour");
        yield return F(44, "DISMAR", "DistanceMark");
        yield return F(45, "DOCARE", "DockArea");
        yield return F(46, "DRGARE", "DredgedArea");
        yield return F(47, "DRYDOC", "DryDock");
        yield return F(51, "FAIRWY", "Fairway");
        yield return F(57, "FLODOC", "FloatingDock");
        yield return F(61, "GATCON", "Gate");
        yield return F(62, "GRIDRN", "Gridiron");
        yield return F(64, "HRBFAC", "HarbourFacility");
        yield return F(65, "HULKES", "Hulk");
        yield return F(69, "LAKARE", "Lake");
        yield return F(71, "LNDARE", "LandArea");
        yield return F(72, "LNDELV", "LandElevation");
        yield return F(73, "LNDRGN", "LandRegion");
        yield return F(74, "LNDMRK", "Landmark");
        // LIGHTS defaults to LightAllAround, but a light object carrying a
        // sector arc (SECTR1/SECTR2 present) is a sectored light and maps to
        // LightSectored, whose mandatory sectorCharacteristics complex the
        // translator assembles from LITCHR/COLOUR/SECTR1/SECTR2/VALNMR/LITVIS/
        // SIGGRP/SIGPER/SIGSEQ (S-101 FC: LightSectored / sectorCharacteristics
        // [1..*]). A directional light (CATLIT contains 1 directional function
        // or 16 moiré effect) maps to LightSectored too, with ORIENT carried in
        // lightSector/directionalCharacter (S-65 Annex B 12.8.6.1).
        yield return new S57FeatureRule
        {
            Objl = 75,
            S57Acronym = "LIGHTS",
            DefaultS101Code = "LightAllAround",
            Redirects = [
                new S57FeatureRedirect
                {
                    ConditionAttribute = "CATLIT",
                    ConditionValues = ["1", "16"],
                    ConditionMatchesListItem = true,
                    TargetS101Code = "LightSectored",
                },
                new S57FeatureRedirect
                {
                    ConditionAttribute = "SECTR1",
                    ConditionPresent = true,
                    TargetS101Code = "LightSectored",
                },
                new S57FeatureRedirect
                {
                    ConditionAttribute = "SECTR2",
                    ConditionPresent = true,
                    TargetS101Code = "LightSectored",
                },
            ],
        };
        yield return F(79, "LOKBSN", "LockBasin");
        // MORFAC — S-101 removed the generic S-57 MooringWarpingFacility class
        // (it survives only in the sister product S-131). The S-101 portrayal
        // catalogue wires the MORFAC symbols to Dolphin.lua (point) and
        // ShorelineConstruction.lua (line/area), which fixes the geometry
        // default: point MORFAC → Dolphin, line/area MORFAC → ShorelineConstruction.
        // CATMOR (ATTL 40) refines specific point facilities that DO have a
        // dedicated S-101 class — bollard → Bollard, post/pile → Pile, mooring
        // buoy → MooringBuoy — so those redirect regardless of the geometry
        // default (all such instances are points in practice). On the remaining
        // point Dolphins, CATMOR maps to categoryOfDolphin, but the S-57 and
        // S-101 enumerations diverge (S-101 has Mooring/Deviation/Berthing/Fender
        // dolphins, S-57 has dolphin/deviation-dolphin/bollard/tie-up-wall/pile/
        // chain/mooring-buoy); only the two coincident meanings are carried —
        // dolphin → Mooring Dolphin (1), deviation dolphin → Deviation Dolphin
        // (2) — via the CATMOR attribute rule's value remap. CATMOR is dropped
        // wherever MORFAC redirects to a class that does not bind
        // categoryOfDolphin.
        yield return new S57FeatureRule
        {
            Objl = 84,
            S57Acronym = "MORFAC",
            DefaultS101Code = "Dolphin",
            Redirects =
            [
                new S57FeatureRedirect
                {
                    ConditionAttribute = "CATMOR",
                    ConditionValues = ["3"], // bollard
                    ConditionPrimitives = [S57GeometryPrimitive.Point],
                    TargetS101Code = "Bollard",
                    AttributeOverrides = DropCatmor,
                },
                new S57FeatureRedirect
                {
                    ConditionAttribute = "CATMOR",
                    ConditionValues = ["5"], // post or pile
                    ConditionPrimitives = [S57GeometryPrimitive.Point],
                    TargetS101Code = "Pile",
                    AttributeOverrides = DropCatmor,
                },
                new S57FeatureRedirect
                {
                    ConditionAttribute = "CATMOR",
                    ConditionValues = ["7"], // mooring buoy
                    ConditionPrimitives = [S57GeometryPrimitive.Point],
                    TargetS101Code = "MooringBuoy",
                    AttributeOverrides = DropCatmor,
                },
                new S57FeatureRedirect
                {
                    ConditionPrimitives = [S57GeometryPrimitive.Curve, S57GeometryPrimitive.Surface],
                    TargetS101Code = "ShorelineConstruction",
                    AttributeOverrides = DropCatmor,
                },
            ],
        };
        yield return F(85, "NAVLNE", "NavigationLine");
        yield return F(86, "OBSTRN", "Obstruction");
        yield return F(90, "PILPNT", "Pile");
        yield return F(95, "PONTON", "Pontoon");
        yield return F(106, "RAILWY", "Railway");
        yield return F(107, "RAPIDS", "Rapids");
        yield return F(112, "RESARE", "RestrictedArea");
        yield return F(114, "RIVERS", "River");
        yield return F(116, "ROADWY", "Road");
        yield return F(122, "SLCONS", "ShorelineConstruction");
        yield return F(126, "SLOTOP", "SlopeTopline");
        yield return F(127, "SLOGRD", "SlopingGround");
        yield return F(128, "SMCFAC", "SmallCraftFacility");
        yield return F(129, "SOUNDG", "Sounding");
        yield return F(153, "UWTROC", "UnderwaterAwashRock");
        yield return F(157, "WATFAL", "Waterfall");
        yield return F(159, "WRECKS", "Wreck");

        // --- Gap coverage: S-57 classes with a direct S-101 FC alias ---
        // Each target is the S-101 Feature Catalogue code declared by that
        // feature type's <S100FC:alias> (= the originating S-57 acronym), and
        // was validated as a concrete (non-abstract) feature type. The set was
        // derived from a 3,636-cell NOAA ENC corpus audit of classes the
        // translator was silently dropping (no mapping rule). See the
        // IHO "S-57 to S-101 Conversion Guidance" for the authoritative
        // conversions; the FC alias is used here as the machine-readable bridge.
        yield return F(1, "ADMARE", "AdministrationArea");
        yield return F(12, "BUISGL", "Building");
        yield return F(20, "CBLARE", "CableArea");
        yield return F(21, "CBLOHD", "CableOverhead");
        yield return F(22, "CBLSUB", "CableSubmarine");
        yield return F(23, "CANALS", "Canal");
        yield return F(25, "CTSARE", "CargoTranshipmentArea");
        yield return F(26, "CAUSWY", "Causeway");
        // CTNARE aliases two S-101 features (DiscolouredWater, CautionArea);
        // CautionArea is the general-case conversion for S-57 caution areas.
        yield return F(27, "CTNARE", "CautionArea");
        yield return F(29, "CGUSTA", "CoastGuardStation");
        yield return F(31, "CONZNE", "ContiguousZone");
        // COSARE: S-65 Annex C §16.14 converts ContinentalShelfArea back;
        // the S-101 class permits the S-57 area primitive.
        yield return F(32, "COSARE", "ContinentalShelfArea");
        yield return F(34, "CONVYR", "Conveyor");
        yield return F(36, "CURENT", "CurrentNonGravitational");
        // CUSZNE — S-65 Annex B (Ed 2.0.0) § 11.2.2.
        yield return F(37, "CUSZNE", "CustomZone");
        // DAMCON — S-65 Annex B (Ed 2.0.0) § 4.8.5: point is not a permitted
        // Dam primitive, so a point DAMCON converts to Landmark (the
        // translator supplies categoryOfLandmark = 27 (dam) and, when CONVIS
        // is absent, visualProminence = 2).
        yield return new S57FeatureRule
        {
            Objl = 38,
            S57Acronym = "DAMCON",
            DefaultS101Code = "Dam",
            Redirects = [new S57FeatureRedirect
            {
                ConditionPrimitives = [S57GeometryPrimitive.Point],
                TargetS101Code = "Landmark",
            }],
        };
        yield return F(39, "DAYMAR", "Daymark");
        yield return F(40, "DWRTCL", "DeepWaterRouteCentreline");
        yield return F(41, "DWRTPT", "DeepWaterRoutePart");
        yield return F(48, "DMPGRD", "DumpingGround");
        yield return F(49, "DYKCON", "Dyke");
        yield return F(50, "EXEZNE", "ExclusiveEconomicZone");
        yield return F(52, "FNCLNE", "FenceWall");
        yield return F(53, "FERYRT", "FerryRoute");
        yield return F(54, "FSHZNE", "FisheryZone");
        yield return F(55, "FSHFAC", "FishingFacility");
        yield return F(56, "FSHGRD", "FishingGround");
        yield return F(58, "FOGSIG", "FogSignal");
        yield return F(59, "FORSTC", "FortifiedStructure");
        yield return F(63, "HRBARE", "HarbourAreaAdministrative");
        yield return F(66, "ICEARE", "IceArea");
        yield return F(68, "ISTZNE", "InshoreTrafficZone");
        yield return F(76, "LITFLT", "LightFloat");
        yield return F(77, "LITVES", "LightVessel");
        yield return F(78, "LOCMAG", "LocalMagneticAnomaly");
        yield return F(80, "LOGPON", "LogPond");
        yield return F(81, "MAGVAR", "MagneticVariation");
        yield return F(82, "MARCUL", "MarineFarmCulture");
        yield return F(83, "MIPARE", "MilitaryPracticeArea");
        yield return F(87, "OFSPLF", "OffshorePlatform");
        // OSPARE — OffshoreProductionArea binds `categoryOfOffshoreProductionArea`
        // (NOT `categoryOfProductionArea`), a distinct S-101 enumeration
        // (1=Wind Farm, 2=Wave Farm, 3=Current Farm, 4=Tank Farm,
        // 5=Seabed Material Extraction Area, 6=Solar Farm). Redirect CATPRA to
        // that attribute and remap the S-57 codes; S-57 production categories
        // with no offshore equivalent (quarry, mine, stockpile, power station,
        // refinery, timber yard, factory, slag/spoil, production plant) are
        // dropped (no conformant home on this feature).
        yield return new S57FeatureRule
        {
            Objl = 88,
            S57Acronym = "OSPARE",
            DefaultS101Code = "OffshoreProductionArea",
            AttributeOverrides = new Dictionary<string, S57AttributeOverride>(StringComparer.OrdinalIgnoreCase)
            {
                ["CATPRA"] = new S57AttributeOverride
                {
                    S101Code = "categoryOfOffshoreProductionArea",
                    ValueRemap = new Dictionary<string, string?>
                    {
                        ["1"] = null,  // quarry — no offshore equivalent
                        ["2"] = null,  // mine — no offshore equivalent
                        ["3"] = null,  // stockpile — no offshore equivalent
                        ["4"] = null,  // power station area — no offshore equivalent
                        ["5"] = null,  // refinery area — no offshore equivalent
                        ["6"] = null,  // timber yard — no offshore equivalent
                        ["7"] = null,  // factory area — no offshore equivalent
                        ["8"] = "4",   // tank farm → Tank Farm
                        ["9"] = "1",   // wind farm → Wind Farm
                        ["10"] = null, // slag heap/spoil heap — no offshore equivalent
                        ["11"] = null, // production plant — no offshore equivalent
                        ["12"] = "6",  // solar farm → Solar Farm
                    },
                },
            },
        };
        yield return F(89, "OILBAR", "OilBarrier");
        yield return F(91, "PILBOP", "PilotBoardingPlace");
        yield return F(92, "PIPARE", "SubmarinePipelineArea");
        yield return F(93, "PIPOHD", "PipelineOverhead");
        // PIPSOL — S-65 Annex B (Ed 2.0.0) § 11.6.1: point is not a permitted
        // PipelineSubmarineOnLand primitive. A point PIPSOL converts to
        // Obstruction when it extends from the seabed and to Landmark when it
        // is on land. The rule table cannot see the skin of the earth, so the
        // point redirects to Obstruction here and S57ToS101Translator moves it
        // to Landmark when no depth or dredged area covers it.
        yield return new S57FeatureRule
        {
            Objl = 94,
            S57Acronym = "PIPSOL",
            DefaultS101Code = "PipelineSubmarineOnLand",
            Redirects = [new S57FeatureRedirect
            {
                ConditionPrimitives = [S57GeometryPrimitive.Point],
                TargetS101Code = "Obstruction",
            }],
        };
        yield return F(96, "PRCARE", "PrecautionaryArea");
        yield return F(97, "PRDARE", "ProductionStorageArea");
        yield return F(98, "PYLONS", "PylonBridgeSupport");
        yield return F(102, "RADSTA", "RadarStation");
        yield return F(103, "RTPBCN", "RadarTransponderBeacon");
        yield return F(104, "RDOCAL", "RadioCallingInPoint");
        yield return F(105, "RDOSTA", "RadioStation");
        yield return F(108, "RCRTCL", "RecommendedRouteCentreline");
        // RECTRC — S-65 Annex B (Ed 2.0.0) § 10.1.1: surface is not a
        // permitted RecommendedTrack primitive, and an area RECTRC is not
        // converted (producers are to re-encode it as a routeing area or a
        // line before conversion).
        yield return new S57FeatureRule
        {
            Objl = 109,
            S57Acronym = "RECTRC",
            DefaultS101Code = "RecommendedTrack",
            DroppedPrimitives = [S57GeometryPrimitive.Surface],
        };
        yield return F(110, "RCTLPT", "RecommendedTrafficLanePart");
        yield return F(111, "RSCSTA", "RescueStation");
        yield return F(113, "RETRFL", "Retroreflector");
        // RUNWAY — S-65 Annex B (Ed 2.0.0) § 4.8.12: point is not a permitted
        // Runway primitive. A point RUNWAY that is a helicopter landing pad
        // (CATRUN = 2) converts to Helipad; any other point RUNWAY is not
        // converted.
        yield return new S57FeatureRule
        {
            Objl = 117,
            S57Acronym = "RUNWAY",
            DefaultS101Code = "Runway",
            Redirects = [new S57FeatureRedirect
            {
                ConditionPrimitives = [S57GeometryPrimitive.Point],
                ConditionAttribute = "CATRUN",
                ConditionValues = ["2"],
                TargetS101Code = "Helipad",
            }],
            DroppedPrimitives = [S57GeometryPrimitive.Point],
        };
        yield return F(118, "SNDWAV", "Sandwave");
        yield return F(119, "SEAARE", "SeaAreaNamedWaterArea");
        yield return F(120, "SPLARE", "SeaplaneLandingArea");
        yield return F(121, "SBDARE", "SeabedArea");
        yield return F(123, "SISTAT", "SignalStationTraffic");
        yield return F(124, "SISTAW", "SignalStationWarning");
        yield return F(125, "SILTNK", "SiloTank");
        yield return F(130, "SPRING", "Spring");
        yield return F(133, "SUBTLN", "SubmarineTransitLane");
        yield return F(134, "SWPARE", "HighConfidenceDepthArea"); // SweptArea before S-101 FC 2.1.0
        yield return F(135, "TESARE", "TerritorialSeaArea");
        yield return F(143, "TIDEWY", "Tideway");
        yield return F(146, "TSSBND", "TrafficSeparationSchemeBoundary");
        yield return F(148, "TSSLPT", "TrafficSeparationSchemeLanePart");
        // TSEZNE — S-65 Annex B (Ed 2.0.0) § 10.2.1.4: its CATTSS isn't converted,
        // and SeparationZoneOrLine doesn't bind iMOAdopted.
        yield return F(150, "TSEZNE", "SeparationZoneOrLine");
        // TSELNE — § 10.2.1.3: the line form of the same feature; its CATTSS
        // isn't converted either.
        yield return F(145, "TSELNE", "SeparationZoneOrLine");
        yield return F(151, "TUNNEL", "Tunnel");
        yield return F(152, "TWRTPT", "TwoWayRoutePart");
        yield return F(154, "UNSARE", "UnsurveyedArea");
        yield return F(155, "VEGATN", "Vegetation");
        yield return F(156, "WATTUR", "WaterTurbulence");
        yield return F(158, "WEDKLP", "WeedKelp");
        yield return F(160, "TS_FEB", "TidalStreamFloodEbb");

        // Meta (M_*) objects. In S-101 several S-57 meta objects become
        // first-class features carrying data-quality / coverage information.
        // M_QUAL carries CATZOC (a bathymetric-quality concept) and therefore
        // converts to QualityOfBathymetricData; QualityOfNonBathymetricData is
        // sourced from M_ACCY (S-57 → S-101 Conversion Guidance; the bundled
        // S-101 FC aliases QualityOfNonBathymetricData to M_ACCY).
        yield return F(300, "M_ACCY", "QualityOfNonBathymetricData");
        // Meta objects S-101 has no feature for. They're dropped on purpose,
        // so they don't draw as unknown objects ("?", S57UnknownObject):
        // M_HOPA isn't converted (S-65 Annex B § 2.1.1); M_CSCL cuts the
        // DataCoverage made from M_COVR and sets its display scales
        // (§ 2.2.6, S57ToS101Translator.Coverage.cs) rather than becoming a
        // feature of its own; and S-65 Annex B converts no M_HDAT, M_PROD or
        // M_UNIT (their content is dataset-level metadata in S-101, § 2.2.1).
        yield return F(301, "M_CSCL", null);
        yield return F(303, "M_HDAT", null);
        yield return F(304, "M_HOPA", null);
        yield return F(307, "M_PROD", null);
        yield return F(311, "M_UNIT", null);
        yield return F(302, "M_COVR", "DataCoverage");
        yield return F(305, "M_NPUB", "InformationArea");
        // M_NSYS — S-65 Annex B § 12.2: an M_NSYS with a value in ORIENT is
        // converted to LocalDirectionOfBuoyage, which binds both
        // marksNavigationalSystemOf (MARSYS) and orientationValue (ORIENT)
        // directly, so the default attribute rules apply there unchanged. The
        // IEHG S-57 ENC to S-401 Conversion Guidance (3.77 / 3.88) splits the
        // inland twin m_nsys the same way. NavigationalSystemOfMarks binds no
        // orientation at all, so ORIENT is dropped on the default path (where
        // it can only be an empty, i.e. unknown, value) and restored on the
        // redirect.
        yield return new S57FeatureRule
        {
            Objl = 306,
            S57Acronym = "M_NSYS",
            DefaultS101Code = "NavigationalSystemOfMarks",
            AttributeOverrides = new Dictionary<string, S57AttributeOverride>(StringComparer.OrdinalIgnoreCase)
            {
                ["ORIENT"] = new S57AttributeOverride { Drop = true },
            },
            Redirects = [new S57FeatureRedirect
            {
                ConditionAttribute = "ORIENT",
                ConditionPresent = true,
                TargetS101Code = "LocalDirectionOfBuoyage",
                AttributeOverrides = new Dictionary<string, S57AttributeOverride>(StringComparer.OrdinalIgnoreCase)
                {
                    // An empty override keeps the default ORIENT → orientationValue rule.
                    ["ORIENT"] = new S57AttributeOverride(),
                },
            }],
        };
        yield return F(308, "M_QUAL", "QualityOfBathymetricData");
        yield return F(309, "M_SDAT", "SoundingDatum");
        yield return F(310, "M_SREL", "QualityOfSurvey");
        yield return F(312, "M_VDAT", "VerticalDatumOfData");
    }

    public static IEnumerable<S57AttributeRule> AttributeRules()
    {
        // Format: A(ATTL, S57 acronym, S-101 attribute name).
        // CATBRG: S-101 has no categoryOfBridge. Values 3, 4, 5 and 7 map
        // code-for-code onto categoryOfOpeningBridge; the BRIDGE feature rule
        // redirects the other values (S-65 Annex B § 4.8.10, and for the IENC
        // value 13 the IEHG conversion guidance clauses 3.7 and 3.144).
        yield return A(9, "CATBRG", "categoryOfOpeningBridge");
        yield return A(13, "CATCAM", "categoryOfCardinalMark");
        yield return A(14, "CATCHP", "categoryOfCheckpoint");
        yield return A(15, "CATCOA", "categoryOfCoastline");
        // CATCOV (attribute code 18 in the EncDotNet.S57 catalogue): S-57
        // M_COVR coverage indicator. S-101 has no categoryOfCoverage attribute
        // (its DataCoverage feature always means "coverage available"), so this
        // maps to null — it is never emitted as an S-101 attribute. It is
        // registered here only so the acronym is visible to BuildAcronymView,
        // letting the translator drop M_COVR records flagged "no coverage
        // available" (CATCOV = 2) rather than converting them to spurious
        // DataCoverage features (issue #438).
        yield return A(18, "CATCOV", null);
        // CATCTR: appears on CTRPNT only, which is dropped in S-101 unless
        // redirected to Landmark (see CTRPNT feature rule). The default
        // mapping is therefore null; the redirect supplies the override.
        yield return A(16, "CATCTR", null);
        // CATRUN: S-101 Runway and Helipad have no category; registered only
        // so the RUNWAY rule can tell a helicopter landing pad (CATRUN = 2).
        yield return A(58, "CATRUN", null);
        yield return A(19, "CATCRN", "categoryOfCrane");
        yield return A(29, "CATGAT", "categoryOfGate");
        yield return A(30, "CATHAF", "categoryOfHarbourFacility");
        yield return A(31, "CATHLK", "categoryOfHulk");
        yield return A(34, "CATLND", "categoryOfLandRegion");
        yield return A(36, "CATLAM", "categoryOfLateralMark");
        yield return A(37, "CATLIT", "categoryOfLight");
        yield return A(38, "CATMFA", "categoryOfMarineFarmCulture");
        yield return A(42, "CATOBS", "categoryOfObstruction");
        yield return A(57, "CATROD", "categoryOfRoad");
        yield return A(60, "CATSLC", "categoryOfShorelineConstruction");
        yield return A(64, "CATSLO", "categoryOfSlope");
        yield return A(65, "CATSCF", "categoryOfSmallCraftFacility");
        yield return A(71, "CATWRK", "categoryOfWreck");
        yield return A(75, "COLOUR", "colour");
        yield return A(76, "COLPAT", "colourPattern");
        yield return A(77, "COMCHA", "communicationChannel");
        yield return A(81, "CONDTN", "condition");
        // CONRAD, CATDIS, CATTRK and CATTSS are S-57 enumerations that S-101
        // remodels as Booleans; the remaps write "true"/"false" (as the
        // openingBridge remap does), since the S-100 Lua framework reads a
        // Boolean as true only for "1" or "true". S-65 Annex C §27.146,
        // §27.90, §27.1 and §27.112 give the inverses.
        yield return Boolean(82, "CONRAD", "radarConspicuous", whenTrue: ["1", "3"], whenFalse: ["2"]);
        yield return A(83, "CONVIS", "visualProminence");
        yield return A(87, "DRVAL1", "depthRangeMinimumValue");
        yield return A(88, "DRVAL2", "depthRangeMaximumValue");
        yield return A(90, "ELEVAT", "elevation");
        yield return A(93, "EXPSOU", "expositionOfSounding");
        yield return A(95, "HEIGHT", "height");
        yield return A(112, "NATCON", "natureOfConstruction");
        yield return A(113, "NATSUR", "natureOfSurface");
        yield return A(125, "QUASOU", "qualityOfVerticalMeasurement");
        yield return A(133, "SCAMIN", "scaleMinimum");
        yield return A(149, "STATUS", "status");
        yield return A(174, "VALDCO", "valueOfDepthContour");
        yield return A(179, "VALSOU", "valueOfSounding");
        // The vertical clearances target their S-101 complex; the translator
        // builds it (value in verticalClearanceValue) where the feature binds it.
        yield return A(181, "VERCLR", "verticalClearanceFixed");
        yield return A(182, "VERCCL", "verticalClearanceClosed");
        yield return A(183, "VERCOP", "verticalClearanceOpen");
        yield return A(184, "VERCSA", "verticalClearanceSafe");
        yield return A(186, "VERLEN", "verticalLength");
        yield return A(187, "WATLEV", "waterLevelEffect");

        // --- Gap coverage: S-57 attributes with a direct S-101 FC alias ---
        // Each target is the S-101 simple-attribute code declared by that
        // attribute's <S100FC:alias> (= the originating S-57 acronym), AND is
        // directly bound to one or more feature types in the FC (verified
        // against the FC feature bindings). Derived from the same corpus audit
        // as the feature gap coverage above.
        //
        // Deliberately NOT mapped here (they are sub-attributes of an S-101
        // *complex* attribute, so a flat emission would be non-conformant;
        // they need complex-attribute assembly, like OBJNAM → featureName).
        // Several complexes are now assembled in the translator directly
        // (information, featureName, rhythmOfLight, the date ranges,
        // zoneOfConfidence/CATZOC, and surfaceCharacteristics/NATSUR+NATQUA).
        // Still deferred:
        //   SORIND (source indication — no general S-101 equivalent; the FC's
        //   `source` attribute binds only UpdateInformation).
        //
        // Assembled into S-101 complex attributes by S57ToS101Translator (feature
        // binding-gated), NOT emitted here as flat simple attributes:
        //   DATSTA/DATEND → fixedDateRange, PERSTA/PEREND → periodicDateRange,
        //   SURSTA/SUREND → surveyDateRange (each with dateStart/dateEnd);
        //   NATSUR/NATQUA → surfaceCharacteristics (natureOfSurface plus
        //   natureOfSurfaceQualifyingTerms) on SeabedArea;
        //   HORCLR → horizontalClearanceValue of horizontalClearanceOpen (Gate)
        //   or horizontalClearanceFixed (spans/tunnels/shoreline/canals/etc.);
        //   SORDAT → reportedDate (top-level simple attribute, feature
        //   binding-gated — SORDAT is near-universal in S-57 but reportedDate
        //   binds only ~50 feature types);
        //   VALLMA → valueOfLocalMagneticAnomaly (magneticAnomalyValue) on
        //   LocalMagneticAnomaly;
        //   RADWAL → radarWaveLength (waveLengthValue + radarBand, one instance
        //   per "value-band" pair) on RadarTransponderBeacon;
        //   CURVEL → speed (speedMaximum) on CurrentNonGravitational /
        //   TidalStreamFloodEbb;
        //   MLTYLT → numberOfFeatures on the light classes (S-101 FC 2.1.0; a
        //   2.0.0 catalogue nests it in multiplicityOfFeatures with
        //   multiplicityKnown);
        //   LITCHR/SIGGRP/SIGPER/SIGSEQ → rhythmOfLight (non-sectored lights);
        //   LITCHR/COLOUR/SECTR1/SECTR2/VALNMR/LITVIS/SIGGRP/SIGPER/SIGSEQ →
        //   sectorCharacteristics/lightSector/sectorLimit (sectored lights →
        //   LightSectored).
        //
        // NOTE: enum (E/L) attributes still pass their values through the
        // FC-driven S101AllowedEnumValues check; S-57 enum values that have no
        // S-101 equivalent are reported by the translation diagnostics rather
        // than silently dropping the whole attribute.
        yield return A(2, "BCNSHP", "beaconShape");
        yield return A(4, "BOYSHP", "buoyShape");
        yield return A(7, "CATAIR", "categoryOfAirportAirfield");
        yield return A(8, "CATACH", "categoryOfAnchorage");
        yield return A(10, "CATBUA", "categoryOfBuiltUpArea");
        yield return Boolean(21, "CATDIS", "distanceMarkVisible", whenTrue: ["2", "3", "4"], whenFalse: ["1"]);
        yield return A(35, "CATLMK", "categoryOfLandmark");
        yield return A(41, "CATNAV", "categoryOfNavigationLine");
        yield return A(45, "CATPLE", "categoryOfPile");
        yield return A(56, "CATREA", "categoryOfRestrictedArea");
        yield return A(66, "CATSPM", "categoryOfSpecialPurposeMark");
        yield return A(92, "EXCLIT", "exhibitionConditionOfLight");
        yield return A(94, "FUNCTN", "function");
        yield return A(99, "HORLEN", "horizontalLength");
        yield return A(100, "HORWID", "horizontalWidth");
        yield return A(106, "LIFCAP", "liftingCapacity");
        yield return A(108, "LITVIS", "lightVisibility");
        yield return A(109, "MARSYS", "marksNavigationalSystemOf");
        yield return A(117, "ORIENT", "orientationValue");
        yield return A(120, "PICREP", "pictorialRepresentation");
        yield return A(123, "PRODCT", "product");
        yield return A(127, "RADIUS", "radius");
        yield return A(131, "RESTRN", "restriction");
        yield return A(141, "SIGGRP", "signalGroup");
        yield return A(142, "SIGPER", "signalPeriod");
        yield return A(156, "TECSOU", "techniqueOfVerticalMeasurement");
        yield return A(172, "TRAFIC", "trafficFlow");
        yield return A(178, "VALNMR", "valueOfNominalRange");
        // SECTR1/SECTR2 are registered so the feature-redirect condition can
        // see them in the acronym view (S57S101Mapping.BuildAcronymView only
        // exposes attributes that carry a rule). Their nominal S-101 target is
        // `sectorBearing`, but on the only feature that carries them — a
        // sectored LIGHTS, which redirects to LightSectored — the translator
        // diverts them into the `sectorCharacteristics` complex and suppresses
        // this top-level pass-through, so they never leak as flat attributes.
        yield return A(136, "SECTR1", "sectorBearing");
        yield return A(137, "SECTR2", "sectorBearing");
        yield return A(185, "VERDAT", "verticalDatum");

        // --- Gap coverage (2nd wave): simple attributes surfaced once the
        // feature classes above began translating. Same provenance rules:
        // FC <S100FC:alias> = S-57 acronym, single-match, directly feature
        // bound. Mostly the categoryOf* discriminators of the new features.
        yield return A(3, "BUISHP", "buildingShape");
        yield return A(5, "BURDEP", "buriedDepth");
        yield return A(6, "CALSGN", "callSign");
        yield return A(11, "CATCBL", "categoryOfCable");
        yield return A(12, "CATCAN", "categoryOfCanal");
        yield return A(17, "CATCON", "categoryOfConveyor");
        yield return A(20, "CATDAM", "categoryOfDam");
        yield return A(23, "CATDPG", "categoryOfDumpingGround");
        yield return A(24, "CATFNC", "categoryOfFence");
        yield return A(25, "CATFRY", "categoryOfFerry");
        yield return A(26, "CATFIF", "categoryOfFishingFacility");
        yield return A(27, "CATFOG", "categoryOfFogSignal");
        yield return A(28, "CATFOR", "categoryOfFortifiedStructure");
        yield return A(32, "CATICE", "categoryOfIce");
        yield return A(39, "CATMPA", "categoryOfMilitaryPracticeArea");
        yield return A(43, "CATOFP", "categoryOfOffshorePlatform");
        yield return A(44, "CATOLB", "categoryOfOilBarrier");
        yield return A(46, "CATPIL", "categoryOfPilotBoardingPlace");
        yield return A(47, "CATPIP", "categoryOfPipelinePipe");
        // CATPRA — the S-57 category-of-production-area code maps 1:1 to the
        // S-101 `categoryOfProductionArea` enumeration (both share codes
        // 1=Quarry … 9=Wind Farm), which is bound to ProductionStorageArea.
        // On OffshoreProductionArea the FC binds a *different* attribute
        // (`categoryOfOffshoreProductionArea`, a distinct enumeration); that
        // feature carries a per-feature override below to redirect and remap.
        yield return A(48, "CATPRA", "categoryOfProductionArea");
        yield return A(49, "CATPYL", "categoryOfPylon");
        yield return A(51, "CATRAS", "categoryOfRadarStation");
        yield return A(52, "CATRTB", "categoryOfRadarTransponderBeacon");
        yield return A(53, "CATROS", "categoryOfRadioStation");
        yield return Boolean(54, "CATTRK", "basedOnFixedMarks", whenTrue: ["1"], whenFalse: ["2"]);
        yield return A(55, "CATRSC", "categoryOfRescueStation");
        yield return A(59, "CATSEA", "categoryOfSeaArea");
        yield return A(61, "CATSIT", "categoryOfSignalStationTraffic");
        yield return A(62, "CATSIW", "categoryOfSignalStationWarning");
        yield return A(63, "CATSIL", "categoryOfSiloTank");
        yield return Boolean(67, "CATTSS", "iMOAdopted", whenTrue: ["1"], whenFalse: ["2"]);
        yield return A(68, "CATVEG", "categoryOfVegetation");
        yield return A(69, "CATWAT", "categoryOfWaterTurbulence");
        yield return A(70, "CATWED", "categoryOfWeedKelp");
        yield return A(103, "JRSDTN", "jurisdiction");
        yield return A(111, "NATION", "nationality");
        yield return A(130, "RYRMGV", "referenceYearForMagneticVariation");
        yield return A(139, "SIGFRQ", "signalFrequency");
        // The class definition, name and symbol instruction of a NEWOBJ
        // (OBJL 163). A virtual AIS aid to navigation's are replaced by its
        // virtualAISAidToNavigationType (S57ToS101Translator.VirtualAisType),
        // from which S-65 Annex C §27.199 re-creates them.
        yield return A(190, "CLSDEF", null);
        yield return A(191, "CLSNAM", null);
        yield return A(192, "SYMINS", null);
        yield return A(140, "SIGGEN", "signalGeneration");
        yield return A(150, "SURATH", "surveyAuthority");
        yield return A(153, "SURTYP", "surveyType");
        yield return A(171, "TOPSHP", "topmarkDaymarkShape");
        yield return A(173, "VALACM", "valueOfAnnualChangeInMagneticVariation");
        yield return A(176, "VALMAG", "valueOfMagneticVariation");
        yield return A(188, "CAT_TS", "categoryOfTidalStream");
        // CATMOR (Category of mooring/warping facility) → categoryOfDolphin on
        // the Dolphin target of MORFAC. The S-57 and S-101 enumerations do not
        // align, so only the two coincident meanings are carried (1 → 1 Mooring
        // Dolphin, 2 → 2 Deviation Dolphin). Values that select a different
        // S-101 class (3 bollard, 5 pile, 7 mooring buoy) or have no dolphin
        // category (4 tie-up wall, 6 chain/wire/cable) are dropped; on the
        // redirected classes CATMOR is additionally dropped via the MORFAC
        // redirect overrides.
        yield return new S57AttributeRule
        {
            Attl = 40,
            S57Acronym = "CATMOR",
            DefaultS101Code = "categoryOfDolphin",
            DefaultValueRemap = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["1"] = "1",  // dolphin → Mooring Dolphin
                ["2"] = "2",  // deviation dolphin → Deviation Dolphin
                ["3"] = null, // bollard → Bollard (no dolphin category)
                ["4"] = null, // tie-up wall → no dolphin category
                ["5"] = null, // post or pile → Pile (no dolphin category)
                ["6"] = null, // chain/wire/cable → no dolphin category
                ["7"] = null, // mooring buoy → MooringBuoy (no dolphin category)
            },
        };
    }

    // Shared override that removes CATMOR entirely on a MORFAC redirect target
    // that does not bind categoryOfDolphin (Bollard, Pile, MooringBuoy,
    // ShorelineConstruction).
    private static readonly IReadOnlyDictionary<string, S57AttributeOverride> DropCatmor =
        new Dictionary<string, S57AttributeOverride>(StringComparer.OrdinalIgnoreCase)
        {
            ["CATMOR"] = new S57AttributeOverride { Drop = true },
        };

    private static S57FeatureRule F(ushort objl, string acronym, string? s101)
        => new() { Objl = objl, S57Acronym = acronym, DefaultS101Code = s101 };

    private static S57AttributeRule A(ushort attl, string acronym, string? s101)
        => new() { Attl = attl, S57Acronym = acronym, DefaultS101Code = s101 };

    // An S-57 enumeration that S-101 models as a Boolean attribute.
    private static S57AttributeRule Boolean(ushort attl, string acronym, string s101, string[] whenTrue, string[] whenFalse)
    {
        var remap = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var value in whenTrue) remap[value] = "true";
        foreach (var value in whenFalse) remap[value] = "false";
        return A(attl, acronym, s101) with { DefaultValueRemap = remap };
    }
}
