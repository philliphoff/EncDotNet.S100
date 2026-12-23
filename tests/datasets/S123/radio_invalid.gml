<?xml version="1.0" encoding="UTF-8"?>
<!-- Synthetic S-123 Edition 2.0.0 test dataset. Every name, position, frequency,
     number and address is invented; it describes no real service. -->
<S123:Dataset xmlns:S123="http://www.iho.int/S123/2.0"
    xmlns:S100="http://www.iho.int/s100gml/5.0"
    xmlns:gml="http://www.opengis.net/gml/3.2"
    xmlns:xlink="http://www.w3.org/1999/xlink"
    gml:id="SYNTH123.INVALID">
  <gml:boundedBy>
    <gml:Envelope srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
      <gml:lowerCorner>40.0 -30.0</gml:lowerCorner>
      <gml:upperCorner>46.0 -20.0</gml:upperCorner>
    </gml:Envelope>
  </gml:boundedBy>
  <S100:DatasetIdentificationInformation>
    <S100:encodingSpecification>S-100 Part 10b</S100:encodingSpecification>
    <S100:encodingSpecificationEdition>1.0</S100:encodingSpecificationEdition>
    <S100:productIdentifier>S-123</S100:productIdentifier>
    <S100:productEdition>2.0.0</S100:productEdition>
    <S100:applicationProfile>1</S100:applicationProfile>
    <S100:datasetFileIdentifier>123XX00INVALID.GML</S100:datasetFileIdentifier>
    <S100:datasetTitle>Synthetic marine radio services</S100:datasetTitle>
    <S100:datasetReferenceDate>2026-12-01</S100:datasetReferenceDate>
    <S100:datasetLanguage>eng</S100:datasetLanguage>
    <S100:datasetTopicCategory>transportation</S100:datasetTopicCategory>
    <S100:datasetPurpose>base</S100:datasetPurpose>
    <S100:updateNumber>0</S100:updateNumber>
  </S100:DatasetIdentificationInformation>
  <S123:members>
    <S123:ContactDetails gml:id="CONT.1">
      <S123:mMSICode>12345</S123:mMSICode>
    </S123:ContactDetails>
    <S123:ContactDetails gml:id="CONT.1">
      <S123:callSign>XXA98</S123:callSign>
    </S123:ContactDetails>
    <S123:RadioControlCentre gml:id="RCC.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic MRCC without mandatory attributes</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
    </S123:RadioControlCentre>
    <S123:NAVTEXServiceArea gml:id="NTX.1">
      <S123:typeOfNAVTEXService code="1">International NAVTEX</S123:typeOfNAVTEXService>
      <S123:idNAVAREA>XC</S123:idNAVAREA>
      <S123:transmitterIdentificationCharacter>q1</S123:transmitterIdentificationCharacter>
      <S123:theTransmissionDetails xlink:href="#CONT.1" xlink:title="TransmissionService"/>
      <S123:theContactDetails xlink:href="#CONT.404" xlink:title="ServiceContact"/>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="NTX.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>43.0 -24.0 43.0 -20.5 45.5 -20.5 45.5 -24.0 43.0 -24.0</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:NAVTEXServiceArea>
    <S123:NAVAREA gml:id="NAV.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>NAVAREA without an identifier</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:geometry>
        <S100:pointProperty>
          <S100:Point gml:id="NAV.1.P" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:pos>43.0 -25.0</gml:pos>
          </S100:Point>
        </S100:pointProperty>
      </S123:geometry>
    </S123:NAVAREA>
    <S123:RadioStation gml:id="RS.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Station without geometry</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
    </S123:RadioStation>
  </S123:members>
</S123:Dataset>
