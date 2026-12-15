<?xml version="1.0" encoding="UTF-8"?>
<!--
  Synthetic S-127 2.0.0 dataset exercising geometry given by reference
  (S-100 Part 10b §10b-10.1.4; shared geometry instances, Part 3 §3-6.5.4.5).
  - a1 defines surface s.shared inline.
  - a2 references s.shared with xlink:href only.
  - a3 carries both inline geometry and a reference; the inline wins
    (S-100 Part 10b §10b-11.3.1).
  - a4 references a geometry that does not exist (dangling).
  - c1 is a composite curve whose member is a curve defined on c0.
-->
<S127:Dataset xmlns:S127="http://www.iho.int/S127/2.0"
              xmlns:S100="http://www.iho.int/s100gml/5.0"
              xmlns:gml="http://www.opengis.net/gml/3.2"
              xmlns:xlink="http://www.w3.org/1999/xlink"
              gml:id="DS_S127_GeometryByReference">

  <gml:boundedBy>
    <gml:Envelope srsName="EPSG:4326">
      <gml:lowerCorner>29.0 -95.0</gml:lowerCorner>
      <gml:upperCorner>30.0 -94.0</gml:upperCorner>
    </gml:Envelope>
  </gml:boundedBy>

  <S100:DatasetIdentificationInformation>
    <S100:productIdentifier>S-127</S100:productIdentifier>
  </S100:DatasetIdentificationInformation>

  <S127:member>
    <S127:RestrictedArea gml:id="a1">
      <S127:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="s.shared" srsName="EPSG:4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>29.1 -94.9 29.1 -94.5 29.5 -94.5 29.5 -94.9 29.1 -94.9</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S127:geometry>
    </S127:RestrictedArea>
  </S127:member>

  <S127:member>
    <S127:ShipReportingServiceArea gml:id="a2">
      <S127:geometry>
        <S100:surfaceProperty xlink:href="#s.shared"/>
      </S127:geometry>
    </S127:ShipReportingServiceArea>
  </S127:member>

  <S127:member>
    <S127:ShipReportingServiceArea gml:id="a3">
      <S127:geometry>
        <S100:surfaceProperty xlink:href="#s.shared">
          <S100:Surface gml:id="s.inline" srsName="EPSG:4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>29.6 -94.4 29.6 -94.1 29.9 -94.1 29.9 -94.4 29.6 -94.4</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S127:geometry>
    </S127:ShipReportingServiceArea>
  </S127:member>

  <S127:member>
    <S127:ShipReportingServiceArea gml:id="a4">
      <S127:geometry>
        <S100:surfaceProperty xlink:href="#s.missing"/>
      </S127:geometry>
    </S127:ShipReportingServiceArea>
  </S127:member>

  <S127:member>
    <S127:RouteingMeasure gml:id="c0">
      <S127:geometry>
        <S100:curveProperty>
          <gml:Curve gml:id="cv.shared">
            <gml:segments>
              <gml:LineStringSegment>
                <gml:posList>29.2 -94.8 29.3 -94.7 29.4 -94.6</gml:posList>
              </gml:LineStringSegment>
            </gml:segments>
          </gml:Curve>
        </S100:curveProperty>
      </S127:geometry>
    </S127:RouteingMeasure>
  </S127:member>

  <S127:member>
    <S127:RouteingMeasure gml:id="c1">
      <S127:geometry>
        <S100:curveProperty>
          <gml:CompositeCurve gml:id="cc1">
            <gml:curveMember xlink:href="#cv.shared"/>
          </gml:CompositeCurve>
        </S100:curveProperty>
      </S127:geometry>
    </S127:RouteingMeasure>
  </S127:member>

</S127:Dataset>
