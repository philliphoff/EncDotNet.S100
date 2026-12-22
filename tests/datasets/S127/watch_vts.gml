<?xml version="1.0" encoding="UTF-8"?>
<!--
  SYNTHETIC S-127 Edition 2.0.0 test data. Not for navigation.
  A vessel traffic service area (with a hole) that consistsOf two radio
  calling-in points (one a point, one a curve), a ship reporting service
  area, and a calling-in point that names its area through componentOf.
  Used by the shore-watch chart-feature tests (issue #2042).
-->
<S127:Dataset xmlns:S127="http://www.iho.int/S127/2.0"
              xmlns:S100="http://www.iho.int/s100gml/5.0"
              xmlns:gml="http://www.opengis.net/gml/3.2"
              xmlns:xlink="http://www.w3.org/1999/xlink"
              gml:id="DS_S127_Watch_Test">

  <S100:DatasetIdentificationInformation>
    <S100:productIdentifier>S-127</S100:productIdentifier>
  </S100:DatasetIdentificationInformation>

  <S127:member>
    <S127:VesselTrafficServiceArea gml:id="vts1">
      <S127:featureName>
        <S127:language>eng</S127:language>
        <S127:name>Synthetic VTS</S127:name>
        <S127:nameUsage>1</S127:nameUsage>
      </S127:featureName>
      <S127:requirementsForMaintenanceOfListeningWatch>Channel 14</S127:requirementsForMaintenanceOfListeningWatch>
      <S127:geometry>
        <S100:surfaceProperty>
          <gml:Surface gml:id="sf-vts1"><gml:patches><gml:PolygonPatch>
            <gml:exterior><gml:LinearRing>
              <gml:posList>50.00 0.00 50.00 0.20 50.10 0.20 50.10 0.00 50.00 0.00</gml:posList>
            </gml:LinearRing></gml:exterior>
            <gml:interior><gml:LinearRing>
              <gml:posList>50.04 0.08 50.06 0.08 50.06 0.12 50.04 0.12 50.04 0.08</gml:posList>
            </gml:LinearRing></gml:interior>
          </gml:PolygonPatch></gml:patches></gml:Surface>
        </S100:surfaceProperty>
      </S127:geometry>
      <S127:consistsOf xlink:href="#rcp1"/>
      <S127:consistsOf xlink:href="#rcp2"/>
    </S127:VesselTrafficServiceArea>
  </S127:member>

  <S127:member>
    <S127:RadioCallingInPoint gml:id="rcp1">
      <S127:featureName>
        <S127:language>eng</S127:language>
        <S127:name>Calling-in point Alpha</S127:name>
        <S127:nameUsage>1</S127:nameUsage>
      </S127:featureName>
      <S127:callSign>SYNTH VTS</S127:callSign>
      <S127:communicationChannel>14</S127:communicationChannel>
      <S127:communicationChannel>16</S127:communicationChannel>
      <S127:categoryOfVessel>3</S127:categoryOfVessel>
      <S127:categoryOfVessel>5</S127:categoryOfVessel>
      <S127:categoryOfCargo>7</S127:categoryOfCargo>
      <S127:orientationValue>45</S127:orientationValue>
      <S127:orientationValue>225</S127:orientationValue>
      <S127:trafficFlow>1</S127:trafficFlow>
      <S127:geometry>
        <S100:pointProperty>
          <gml:Point gml:id="pt-rcp1"><gml:pos>50.02 0.05</gml:pos></gml:Point>
        </S100:pointProperty>
      </S127:geometry>
    </S127:RadioCallingInPoint>
  </S127:member>

  <S127:member>
    <S127:RadioCallingInPoint gml:id="rcp2">
      <S127:communicationChannel>14</S127:communicationChannel>
      <S127:trafficFlow>4</S127:trafficFlow>
      <S127:geometry>
        <S100:curveProperty>
          <gml:Curve gml:id="cv-rcp2"><gml:segments><gml:LineStringSegment>
            <gml:posList>50.08 0.15 50.08 0.19</gml:posList>
          </gml:LineStringSegment></gml:segments></gml:Curve>
        </S100:curveProperty>
      </S127:geometry>
    </S127:RadioCallingInPoint>
  </S127:member>

  <S127:member>
    <S127:ShipReportingService gml:id="srs1">
      <S127:featureName>
        <S127:language>eng</S127:language>
        <S127:name>Synthetic reporting area</S127:name>
        <S127:nameUsage>1</S127:nameUsage>
      </S127:featureName>
      <S127:requirementsForMaintenanceOfListeningWatch>Channel 12</S127:requirementsForMaintenanceOfListeningWatch>
      <S127:geometry>
        <S100:surfaceProperty>
          <gml:Surface gml:id="sf-srs1"><gml:patches><gml:PolygonPatch>
            <gml:exterior><gml:LinearRing>
              <gml:posList>50.20 0.00 50.20 0.20 50.30 0.20 50.30 0.00 50.20 0.00</gml:posList>
            </gml:LinearRing></gml:exterior>
          </gml:PolygonPatch></gml:patches></gml:Surface>
        </S100:surfaceProperty>
      </S127:geometry>
    </S127:ShipReportingService>
  </S127:member>

  <S127:member>
    <S127:RadioCallingInPoint gml:id="rcp3">
      <S127:trafficFlow>2</S127:trafficFlow>
      <S127:geometry>
        <S100:pointProperty>
          <gml:Point gml:id="pt-rcp3"><gml:pos>50.25 0.10</gml:pos></gml:Point>
        </S100:pointProperty>
      </S127:geometry>
      <S127:componentOf xlink:href="#srs1"/>
    </S127:RadioCallingInPoint>
  </S127:member>

  <!-- Not a watch feature. -->
  <S127:member>
    <S127:PilotBoardingPlace gml:id="pbp1">
      <S127:geometry>
        <S100:pointProperty>
          <gml:Point gml:id="pt-pbp1"><gml:pos>50.05 0.01</gml:pos></gml:Point>
        </S100:pointProperty>
      </S127:geometry>
    </S127:PilotBoardingPlace>
  </S127:member>
</S127:Dataset>
