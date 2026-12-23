<?xml version="1.0" encoding="UTF-8"?>
<S127:Dataset xmlns:S127="http://www.iho.int/S127/2.0"
              xmlns:S100="http://www.iho.int/s100gml/5.0"
              xmlns:gml="http://www.opengis.net/gml/3.2"
              gml:id="DS_S127_Curve_Test">

  <gml:boundedBy>
    <gml:Envelope srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
      <gml:lowerCorner>29.30 -94.78</gml:lowerCorner>
      <gml:upperCorner>29.60 -94.30</gml:upperCorner>
    </gml:Envelope>
  </gml:boundedBy>

  <S100:DatasetIdentificationInformation>
    <S100:encodingSpecification>S-100 Part 10b</S100:encodingSpecification>
    <S100:encodingSpecificationEdition>1.0</S100:encodingSpecificationEdition>
    <S100:productIdentifier>S-127</S100:productIdentifier>
    <S100:productEdition>2.0.0</S100:productEdition>
    <S100:applicationProfile>1</S100:applicationProfile>
    <S100:datasetFileIdentifier>127XX00CURVE.GML</S100:datasetFileIdentifier>
    <S100:datasetTitle>Synthetic S-127 curves</S100:datasetTitle>
    <S100:datasetReferenceDate>2026-01-01</S100:datasetReferenceDate>
    <S100:datasetLanguage>eng</S100:datasetLanguage>
    <S100:datasetTopicCategory>transportation</S100:datasetTopicCategory>
    <S100:datasetPurpose>base</S100:datasetPurpose>
    <S100:updateNumber>0</S100:updateNumber>
  </S100:DatasetIdentificationInformation>

  <!-- Feature: RouteingMeasure as a directional traffic lane (curve, 4 vertices) -->
  <S127:member>
    <S127:RouteingMeasure gml:id="f1">
      <S127:geometry>
        <S100:curveProperty>
          <gml:Curve gml:id="cv1">
            <gml:segments>
              <gml:LineStringSegment>
                <gml:posList>29.31 -94.78 29.40 -94.70 29.50 -94.60 29.60 -94.50</gml:posList>
              </gml:LineStringSegment>
            </gml:segments>
          </gml:Curve>
        </S100:curveProperty>
      </S127:geometry>
      <S127:categoryOfRouteingMeasure>2</S127:categoryOfRouteingMeasure>
      <S127:trafficFlow>1</S127:trafficFlow>
    </S127:RouteingMeasure>
  </S127:member>

  <!-- Feature: RouteingMeasure as a 3-vertex outbound lane -->
  <S127:member>
    <S127:RouteingMeasure gml:id="f2">
      <S127:geometry>
        <S100:curveProperty>
          <gml:Curve gml:id="cv2">
            <gml:segments>
              <gml:LineStringSegment>
                <gml:posList>29.30 -94.50 29.40 -94.40 29.50 -94.30</gml:posList>
              </gml:LineStringSegment>
            </gml:segments>
          </gml:Curve>
        </S100:curveProperty>
      </S127:geometry>
      <S127:categoryOfRouteingMeasure>3</S127:categoryOfRouteingMeasure>
    </S127:RouteingMeasure>
  </S127:member>

</S127:Dataset>
