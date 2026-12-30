-- IHO S-4 / INT 1 paper-chart depth contours: fine blue-grey contours + inline depth labels.
require 'SAFCON01'

function DEPCNT03(feature, featurePortrayal, contextParameters, viewingGroup)
	local dashedAssociations = {}
	local solidAssociations = {}

	for curveAssociation in feature:GetFlattenedSpatialAssociations() do
		local spatialQuality = curveAssociation:GetInformationAssociation(unpack(sqParams))
		local qualityOfPosition = spatialQuality and spatialQuality.qualityOfHorizontalMeasurement

		if qualityOfPosition and qualityOfPosition ~= 1 and qualityOfPosition ~= 10 and qualityOfPosition ~= 11 then
			dashedAssociations[#dashedAssociations + 1] = curveAssociation
		else
			solidAssociations[#solidAssociations + 1] = curveAssociation
		end
	end

	if #dashedAssociations > 0 then
		featurePortrayal:SimpleLineStyle('dash', 0.18, 'DEPCN')
		for _, assoc in ipairs(dashedAssociations) do
			featurePortrayal:AddSpatialReference(assoc)
		end
		featurePortrayal:AddInstructions('LineInstruction:_simple_;ClearGeometry')
	end

	if #solidAssociations > 0 then
		featurePortrayal:SimpleLineStyle('solid', 0.18, 'DEPCN')
		for _, assoc in ipairs(solidAssociations) do
			featurePortrayal:AddSpatialReference(assoc)
		end
		featurePortrayal:AddInstructions('LineInstruction:_simple_;ClearGeometry')
	end

	featurePortrayal:AddInstructions('ViewingGroup:' .. viewingGroup .. ',90031')
	featurePortrayal:AddInstructions('LinePlacement:Relative,0.5,,true')
	local instructions = SAFCON01(contextParameters, feature.valueOfDepthContour or scaledDecimalZero)
	for _, instruction in ipairs(instructions) do
		featurePortrayal:AddInstructions(instruction)
	end
end
