-- IHO S-4 / INT 1 paper-chart depth area CSP: fixed S-4 depth tints without
-- ECDIS bold safety-contour edge highlighting or heavy dredged-area stippling.
require 'RESCSP03'
require 'SEABED01'

local sdMinus1 = CreateScaledDecimal(-1, 0)

function DEPARE03(feature, featurePortrayal, contextParameters, viewingGroup)
	local depthRangeMinimumValue = feature.depthRangeMinimumValue or sdMinus1
	local depthRangeMaximumValue = feature.depthRangeMaximumValue

	SEABED01(feature, featurePortrayal, contextParameters, depthRangeMinimumValue, depthRangeMaximumValue)

	if feature.Code == 'DredgedArea' then
		featurePortrayal:SimpleLineStyle('dash', 0.20, 'CHGRD')
		featurePortrayal:AddInstructions('LineInstruction:_simple_')

		if #feature.restriction > 0 then
			RESCSP03(feature, featurePortrayal, contextParameters)
		end
	end
end
