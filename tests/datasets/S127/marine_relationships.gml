<?xml version="1.0" encoding="UTF-8"?>
<!--
  Synthetic S-127 2.0.0 dataset exercising information types and
  associations (S-127 Edition 2.0.0 Annex A; S-100 Part 10b §10b-9.3,
  §10b-11.4.1):
  - auth1 (Authority), cd1 (ContactDetails), sh1 (ServiceHours) and
    ni1 (NauticalInformation) are information types in <imember>.
  - vts1 and ps1 reference auth1 through controlAuthority (ServiceControl),
    ps1 references sh1 through theServiceHours (LocationHours), pbp1
    references cd1 through theContactDetails (ServiceContact) and ni1
    through theInformation (AdditionalInformation).
  - ps1 references pbp1 through serviceArea (ServiceProvisionArea), a
    feature association.
  - ra1 references a missing authority, to drive the xlink.unresolved
    diagnostic.
  - vts1 and ps1 carry a featureName, so their Lua rules place a name.
  Used by the typed data-model, Lua host and portrayal tests.
-->
<S127:Dataset xmlns:S127="http://www.iho.int/S127/2.0"
              xmlns:S100="http://www.iho.int/s100gml/5.0"
              xmlns:gml="http://www.opengis.net/gml/3.2"
              xmlns:xlink="http://www.w3.org/1999/xlink"
              gml:id="DS_S127_Relationships_Test">

  <S100:DatasetIdentificationInformation>
    <S100:productIdentifier>S-127</S100:productIdentifier>
    <S100:productEdition>2.0.0</S100:productEdition>
  </S100:DatasetIdentificationInformation>

  <!-- Pilot boarding place: contact details and nautical information. -->
  <S127:member>
    <S127:PilotBoardingPlace gml:id="pbp1">
      <S127:geometry>
        <S100:pointProperty>
          <gml:Point gml:id="pt-pbp1"><gml:pos>40.7000 -74.0500</gml:pos></gml:Point>
        </S100:pointProperty>
      </S127:geometry>
      <S127:categoryOfPilotBoardingPlace>1</S127:categoryOfPilotBoardingPlace>
      <S127:theContactDetails xlink:href="#cd1"/>
      <S127:theInformation xlink:href="#ni1"/>
    </S127:PilotBoardingPlace>
  </S127:member>

  <!-- VTS area controlled by auth1. -->
  <S127:member>
    <S127:VesselTrafficServiceArea gml:id="vts1">
      <S127:featureName>
        <S127:language>eng</S127:language>
        <S127:name>Synthetic Harbour VTS</S127:name>
        <S127:nameUsage>1</S127:nameUsage>
      </S127:featureName>
      <S127:geometry>
        <S100:surfaceProperty>
          <gml:Surface gml:id="sf-vts1"><gml:patches><gml:PolygonPatch>
            <gml:exterior><gml:LinearRing>
              <gml:posList>40.50 -74.20 40.50 -74.10 40.55 -74.10 40.55 -74.20 40.50 -74.20</gml:posList>
            </gml:LinearRing></gml:exterior>
          </gml:PolygonPatch></gml:patches></gml:Surface>
        </S100:surfaceProperty>
      </S127:geometry>
      <S127:controlAuthority xlink:href="#auth1"/>
    </S127:VesselTrafficServiceArea>
  </S127:member>

  <!-- Restricted area carrying a category code and an unresolved xlink. -->
  <S127:member>
    <S127:RestrictedArea gml:id="ra1">
      <S127:geometry>
        <S100:surfaceProperty>
          <gml:Surface gml:id="sf-ra1"><gml:patches><gml:PolygonPatch>
            <gml:exterior><gml:LinearRing>
              <gml:posList>40.60 -74.30 40.60 -74.20 40.65 -74.20 40.65 -74.30 40.60 -74.30</gml:posList>
            </gml:LinearRing></gml:exterior>
          </gml:PolygonPatch></gml:patches></gml:Surface>
        </S100:surfaceProperty>
      </S127:geometry>
      <S127:categoryOfRestrictedArea>14</S127:categoryOfRestrictedArea>
      <S127:controlAuthority xlink:href="#missing"/>
    </S127:RestrictedArea>
  </S127:member>

  <!-- Signal-station (traffic). No associations. -->
  <S127:member>
    <S127:SignalStationTraffic gml:id="ss1">
      <S127:geometry>
        <S100:pointProperty>
          <gml:Point gml:id="pt-ss1"><gml:pos>40.71 -74.06</gml:pos></gml:Point>
        </S100:pointProperty>
      </S127:geometry>
    </S127:SignalStationTraffic>
  </S127:member>

  <!-- Pilot service area: authority, service hours and the boarding place it serves. -->
  <S127:member>
    <S127:PilotService gml:id="ps1">
      <S127:featureName>
        <S127:language>eng</S127:language>
        <S127:name>Synthetic Pilots</S127:name>
        <S127:nameUsage>1</S127:nameUsage>
      </S127:featureName>
      <S127:geometry>
        <S100:surfaceProperty>
          <gml:Surface gml:id="sf-ps1"><gml:patches><gml:PolygonPatch>
            <gml:exterior><gml:LinearRing>
              <gml:posList>40.68 -74.10 40.68 -74.02 40.74 -74.02 40.74 -74.10 40.68 -74.10</gml:posList>
            </gml:LinearRing></gml:exterior>
          </gml:PolygonPatch></gml:patches></gml:Surface>
        </S100:surfaceProperty>
      </S127:geometry>
      <S127:controlAuthority xlink:href="#auth1"/>
      <S127:theServiceHours xlink:href="#sh1"/>
      <S127:serviceArea xlink:href="#pbp1"/>
    </S127:PilotService>
  </S127:member>

  <!-- Information types. -->
  <S127:imember>
    <S127:Authority gml:id="auth1">
      <S127:featureName>
        <S127:language>eng</S127:language>
        <S127:name>Port Authority of New York</S127:name>
        <S127:nameUsage>1</S127:nameUsage>
      </S127:featureName>
      <S127:categoryOfAuthority>4</S127:categoryOfAuthority>
      <S127:theContactDetails xlink:href="#cd1"/>
      <S127:theServiceHours xlink:href="#sh1"/>
    </S127:Authority>
  </S127:imember>

  <S127:imember>
    <S127:ContactDetails gml:id="cd1">
      <S127:callSign>SYNTH PILOTS</S127:callSign>
      <S127:communicationChannel>14</S127:communicationChannel>
      <S127:theAuthority xlink:href="#auth1"/>
    </S127:ContactDetails>
  </S127:imember>

  <S127:imember>
    <S127:ServiceHours gml:id="sh1">
      <S127:information>
        <S127:language>eng</S127:language>
        <S127:text>Pilots available 0600-2200 local time.</S127:text>
      </S127:information>
      <S127:theAuthority_srvHrs xlink:href="#auth1"/>
    </S127:ServiceHours>
  </S127:imember>

  <S127:imember>
    <S127:NauticalInformation gml:id="ni1">
      <S127:categoryOfAuthority>4</S127:categoryOfAuthority>
      <S127:textContent>
        <S127:information>
          <S127:language>eng</S127:language>
          <S127:text>Board on the lee side.</S127:text>
        </S127:information>
      </S127:textContent>
    </S127:NauticalInformation>
  </S127:imember>

</S127:Dataset>
