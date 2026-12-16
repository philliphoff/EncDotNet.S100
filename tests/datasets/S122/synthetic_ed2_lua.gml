<?xml version="1.0" encoding="UTF-8"?>
<!-- SYNTHETIC S-122 Edition 2.0.0 dataset for portrayal tests. Fictitious
     area and values; not for navigation. Covers every feature type the
     bundled Lua portrayal catalogue draws (S-122 2.0.0 PC), plus a feature
     name, a fixed date range, a NauticalInformation association and a
     TextPlacement. -->
<S122:Dataset xmlns:S122="http://www.iho.int/S122/2.0" xmlns:S100="http://www.iho.int/s100gml/5.0" xmlns:gml="http://www.opengis.net/gml/3.2" xmlns:xlink="http://www.w3.org/1999/xlink" gml:id="ZZ00S122LUA">
	<gml:boundedBy>
		<gml:Envelope srsName="EPSG:4326" srsDimension="2">
			<gml:lowerCorner>50.00 -1.20</gml:lowerCorner>
			<gml:upperCorner>50.10 -1.00</gml:upperCorner>
		</gml:Envelope>
	</gml:boundedBy>
	<S100:DatasetIdentificationInformation>
		<S100:encodingSpecification>S-100 Part 10b</S100:encodingSpecification>
		<S100:encodingSpecificationEdition>1.0</S100:encodingSpecificationEdition>
		<S100:productIdentifier>S-122</S100:productIdentifier>
		<S100:productEdition>2.0.0</S100:productEdition>
		<S100:applicationProfile>1</S100:applicationProfile>
		<S100:datasetFileIdentifier>synthetic_ed2_lua.gml</S100:datasetFileIdentifier>
		<S100:datasetTitle>SYNTHETIC S-122 Lua portrayal fixture</S100:datasetTitle>
		<S100:datasetReferenceDate>2026-12-01</S100:datasetReferenceDate>
		<S100:datasetLanguage>eng</S100:datasetLanguage>
		<S100:datasetAbstract>SYNTHETIC. Not for navigation.</S100:datasetAbstract>
		<S100:datasetTopicCategory>environment</S100:datasetTopicCategory>
		<S100:datasetPurpose>base</S100:datasetPurpose>
		<S100:updateNumber>0</S100:updateNumber>
	</S100:DatasetIdentificationInformation>
	<S122:members>
		<S122:DataCoverage gml:id="DC1">
			<S122:maximumDisplayScale>3000</S122:maximumDisplayScale>
			<S122:minimumDisplayScale>90000</S122:minimumDisplayScale>
			<S122:geometry>
				<S100:surfaceProperty>
					<S100:Surface gml:id="DC1.G">
						<gml:patches><gml:PolygonPatch><gml:exterior><gml:LinearRing>
							<gml:posList>50.00 -1.20 50.10 -1.20 50.10 -1.00 50.00 -1.00 50.00 -1.20</gml:posList>
						</gml:LinearRing></gml:exterior></gml:PolygonPatch></gml:patches>
					</S100:Surface>
				</S100:surfaceProperty>
			</S122:geometry>
		</S122:DataCoverage>
		<S122:QualityOfNonBathymetricData gml:id="QN1">
			<S122:geometry>
				<S100:surfaceProperty>
					<S100:Surface gml:id="QN1.G">
						<gml:patches><gml:PolygonPatch><gml:exterior><gml:LinearRing>
							<gml:posList>50.00 -1.20 50.10 -1.20 50.10 -1.00 50.00 -1.00 50.00 -1.20</gml:posList>
						</gml:LinearRing></gml:exterior></gml:PolygonPatch></gml:patches>
					</S100:Surface>
				</S100:surfaceProperty>
			</S122:geometry>
		</S122:QualityOfNonBathymetricData>
		<S122:MarineProtectedArea gml:id="MPA1">
			<S122:featureName>
				<S122:language>eng</S122:language>
				<S122:name>Synthetic Seal Sanctuary</S122:name>
				<S122:nameUsage>1</S122:nameUsage>
			</S122:featureName>
			<S122:fixedDateRange>
				<S122:dateStart><S100:date>2026-01-01</S100:date></S122:dateStart>
				<S122:dateEnd><S100:date>2027-12-31</S100:date></S122:dateEnd>
			</S122:fixedDateRange>
			<S122:categoryOfMarineProtectedArea>5</S122:categoryOfMarineProtectedArea>
			<S122:categoryOfRestrictedArea>7</S122:categoryOfRestrictedArea>
			<S122:jurisdiction>2</S122:jurisdiction>
			<S122:restriction>27</S122:restriction>
			<S122:status>1</S122:status>
			<S122:theInformation xlink:href="#NI1" xlink:arcrole="http://www.iho.int/S122/2.0/roles/theInformation"/>
			<S122:geometry>
				<S100:surfaceProperty>
					<S100:Surface gml:id="MPA1.G">
						<gml:patches><gml:PolygonPatch><gml:exterior><gml:LinearRing>
							<gml:posList>50.02 -1.18 50.05 -1.18 50.05 -1.12 50.02 -1.12 50.02 -1.18</gml:posList>
						</gml:LinearRing></gml:exterior></gml:PolygonPatch></gml:patches>
					</S100:Surface>
				</S100:surfaceProperty>
			</S122:geometry>
		</S122:MarineProtectedArea>
		<S122:MarineProtectedArea gml:id="MPA2">
			<S122:categoryOfMarineProtectedArea>5</S122:categoryOfMarineProtectedArea>
			<S122:geometry>
				<S100:curveProperty>
					<S100:Curve gml:id="MPA2.G">
						<gml:segments><gml:LineString>
							<gml:posList>50.06 -1.18 50.08 -1.15 50.06 -1.12</gml:posList>
						</gml:LineString></gml:segments>
					</S100:Curve>
				</S100:curveProperty>
			</S122:geometry>
		</S122:MarineProtectedArea>
		<S122:RestrictedArea gml:id="RA1">
			<S122:categoryOfRestrictedArea>7</S122:categoryOfRestrictedArea>
			<S122:restriction>27</S122:restriction>
			<S122:geometry>
				<S100:surfaceProperty>
					<S100:Surface gml:id="RA1.G">
						<gml:patches><gml:PolygonPatch><gml:exterior><gml:LinearRing>
							<gml:posList>50.02 -1.10 50.05 -1.10 50.05 -1.05 50.02 -1.05 50.02 -1.10</gml:posList>
						</gml:LinearRing></gml:exterior></gml:PolygonPatch></gml:patches>
					</S100:Surface>
				</S100:surfaceProperty>
			</S122:geometry>
		</S122:RestrictedArea>
		<S122:InformationArea gml:id="IA1">
			<S122:featureName>
				<S122:language>eng</S122:language>
				<S122:name>Synthetic Information Area</S122:name>
			</S122:featureName>
			<S122:geometry>
				<S100:surfaceProperty>
					<S100:Surface gml:id="IA1.G">
						<gml:patches><gml:PolygonPatch><gml:exterior><gml:LinearRing>
							<gml:posList>50.06 -1.10 50.09 -1.10 50.09 -1.05 50.06 -1.05 50.06 -1.10</gml:posList>
						</gml:LinearRing></gml:exterior></gml:PolygonPatch></gml:patches>
					</S100:Surface>
				</S100:surfaceProperty>
			</S122:geometry>
		</S122:InformationArea>
		<S122:VesselTrafficServiceArea gml:id="VTS1">
			<S122:geometry>
				<S100:surfaceProperty>
					<S100:Surface gml:id="VTS1.G">
						<gml:patches><gml:PolygonPatch><gml:exterior><gml:LinearRing>
							<gml:posList>50.01 -1.04 50.09 -1.04 50.09 -1.01 50.01 -1.01 50.01 -1.04</gml:posList>
						</gml:LinearRing></gml:exterior></gml:PolygonPatch></gml:patches>
					</S100:Surface>
				</S100:surfaceProperty>
			</S122:geometry>
		</S122:VesselTrafficServiceArea>
		<S122:TextPlacement gml:id="TP1">
			<S122:textType>1</S122:textType>
			<S122:thePositionProvider xlink:href="#MPA1" xlink:arcrole="http://www.iho.int/S122/2.0/roles/thePositionProvider"/>
			<S122:geometry>
				<S100:pointProperty>
					<S100:Point gml:id="TP1.G">
						<gml:pos>50.035 -1.15</gml:pos>
					</S100:Point>
				</S100:pointProperty>
			</S122:geometry>
		</S122:TextPlacement>
		<S122:NauticalInformation gml:id="NI1">
			<S122:textContent>
				<S122:information>
					<S122:language>eng</S122:language>
					<S122:text>Synthetic note: speed limit 6 kn.</S122:text>
				</S122:information>
			</S122:textContent>
		</S122:NauticalInformation>
	</S122:members>
</S122:Dataset>
