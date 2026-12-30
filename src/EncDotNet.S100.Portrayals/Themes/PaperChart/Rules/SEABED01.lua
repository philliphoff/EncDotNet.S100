-- IHO S-4 / INT 1 paper-chart depth-tint bands (fixed bands: drying, 0-2m, 2-5m, 5-10m, >=10m).
-- Omits the ECDIS DIAMOND1 shallow-water crosshatch pattern.
local sd2 = CreateScaledDecimal(2, 0)
local sd5 = CreateScaledDecimal(5, 0)
local sd10 = CreateScaledDecimal(10, 0)

function SEABED01(feature, featurePortrayal, contextParameters, depthRangeMinimumValue, depthRangeMaximumValue)
	local Colour = 'DEPIT'

	if depthRangeMinimumValue >= scaledDecimalZero and (not depthRangeMaximumValue or depthRangeMaximumValue > scaledDecimalZero) then
		if depthRangeMinimumValue >= sd10 then
			Colour = 'DEPDW'
		elseif depthRangeMinimumValue >= sd5 then
			Colour = 'DEPMD'
		elseif depthRangeMinimumValue >= sd2 then
			Colour = 'DEPMS'
		else
			Colour = 'DEPVS'
		end
	end

	featurePortrayal:AddInstructions('ColorFill:' .. Colour)
end
