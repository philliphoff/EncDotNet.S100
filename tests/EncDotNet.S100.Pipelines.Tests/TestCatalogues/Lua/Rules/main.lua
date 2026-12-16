-- Entry rule of the synthetic Lua test catalogue (S-100 Part 9a §9a-13).
-- Defines the context-parameter functions the host calls (§9a-14.1) and a
-- PortrayalMain that draws TESTSYM for every feature through the Part 13
-- host API (§13-8.2.1, §13-8.2.4).

local contextParameters = {}

function PortrayalCreateContextParameter(id, parameterType, defaultValue)
	return { Name = id, Type = parameterType, Value = defaultValue }
end

function PortrayalInitializeContextParameters(parameters)
	for _, parameter in ipairs(parameters) do
		contextParameters[parameter.Name] = parameter.Value
	end
end

function PortrayalSetContextParameter(id, value)
	contextParameters[id] = value
end

function PortrayalMain(featureIDs)
	featureIDs = featureIDs or HostGetFeatureIDs()
	for _, id in ipairs(featureIDs) do
		if HostFeatureGetCode(id) ~= '' then
			HostPortrayalEmit(tostring(id), 'ViewingGroup:1;DrawingPriority:1;DisplayPlane:OverRadar;PointInstruction:TESTSYM', '')
		end
	end
	return true
end
