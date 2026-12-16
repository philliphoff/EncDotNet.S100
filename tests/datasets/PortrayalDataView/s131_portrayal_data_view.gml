<?xml version="1.0" encoding="UTF-8"?>
<!--
  Synthetic S-131 2.0.0 dataset for the encoding-neutral portrayal data view
  (GmlPortrayalDataView). Not portrayed by the snapshot tests.
  - b1 defines surface s.shared inline, with an interior ring; b2 references
    it with xlink:href only (S-100 Part 10b §10b-10.1.4).
  - p1 is a point whose spatial object carries an informationAssociation to a
    SpatialQuality (role theQualityInformation, Part 10b §10b-11.3), a scale
    range and a mask reference.
  - b1 carries a multi-valued simple attribute, repeated and nested complex
    attributes, an information association by role only (xlink:title absent),
    a feature association with xlink:title, and a dangling reference.
-->
<S131:Dataset xmlns:S131="http://www.iho.int/S131/2.0"
              xmlns:S100="http://www.iho.int/s100gml/5.0"
              xmlns:gml="http://www.opengis.net/gml/3.2"
              xmlns:xlink="http://www.w3.org/1999/xlink"
              gml:id="DS_S131_PortrayalDataView">

  <gml:boundedBy>
    <gml:Envelope srsName="EPSG:4326">
      <gml:lowerCorner>44.60 -63.60</gml:lowerCorner>
      <gml:upperCorner>44.70 -63.50</gml:upperCorner>
    </gml:Envelope>
  </gml:boundedBy>

  <S100:DatasetIdentificationInformation>
    <S100:productIdentifier>S-131</S100:productIdentifier>
  </S100:DatasetIdentificationInformation>

  <S131:members>
    <S131:NauticalInformation gml:id="info1">
      <S131:information>
        <S131:language>eng</S131:language>
        <S131:text>Pilot required</S131:text>
      </S131:information>
    </S131:NauticalInformation>

    <S131:SpatialQuality gml:id="q1">
      <S131:qualityOfHorizontalMeasurement>4</S131:qualityOfHorizontalMeasurement>
    </S131:SpatialQuality>

    <S131:Berth gml:id="b1">
      <S131:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="s.shared" srsName="EPSG:4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>44.61 -63.59 44.61 -63.55 44.65 -63.55 44.65 -63.59 44.61 -63.59</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
                <gml:interior>
                  <gml:LinearRing>
                    <gml:posList>44.62 -63.58 44.63 -63.58 44.63 -63.57 44.62 -63.58</gml:posList>
                  </gml:LinearRing>
                </gml:interior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S131:geometry>
      <S131:status>1</S131:status>
      <S131:status>7</S131:status>
      <S131:featureName>
        <S131:name>North Berth</S131:name>
        <S131:language>eng</S131:language>
      </S131:featureName>
      <S131:featureName>
        <S131:name>Quai Nord</S131:name>
        <S131:language>fra</S131:language>
      </S131:featureName>
      <S131:periodicDateRange>
        <S131:dateRange>
          <S131:dateStart>--04-01</S131:dateStart>
        </S131:dateRange>
      </S131:periodicDateRange>
      <S131:theInformation xlink:href="#info1"/>
      <S131:theComponent xlink:href="#p1" xlink:title="StructureEquipment"/>
      <S131:theInformation xlink:href="#missing"/>
    </S131:Berth>

    <S131:Berth gml:id="b2">
      <S131:geometry>
        <S100:surfaceProperty xlink:href="#s.shared"/>
      </S131:geometry>
    </S131:Berth>

    <S131:Bollard gml:id="p1">
      <S131:geometry>
        <S100:pointProperty scaleMinimum="90000" scaleMaximum="5000">
          <S100:Point gml:id="pt1" srsName="EPSG:4326">
            <gml:pos>44.6475 -63.5713</gml:pos>
            <S100:informationAssociation xlink:href="#q1" xlink:arcrole="data:theQualityInformation"/>
          </S100:Point>
          <S100:maskReference xlink:href="#s.shared" xlink:role="suppressed"/>
        </S100:pointProperty>
      </S131:geometry>
    </S131:Bollard>
  </S131:members>
</S131:Dataset>
