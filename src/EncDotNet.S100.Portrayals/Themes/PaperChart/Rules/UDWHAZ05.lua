-- IHO S-4 / INT 1 paper-chart underwater hazard CSP: suppress ECDIS dynamic
-- ISODGR01 magenta X-cross so wrecks, rocks and obstructions render with classic
-- INT 1 dotted danger circles and swept-depth symbology.
function UDWHAZ05(feature, featurePortrayal, contextParameters, DEPTH_VALUE, originalViewingGroup)
	return nil, originalViewingGroup
end
