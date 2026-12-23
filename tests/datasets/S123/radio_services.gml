<?xml version="1.0" encoding="UTF-8"?>
<!-- Synthetic S-123 Edition 2.0.0 test dataset. Every name, position, frequency,
     number and address is invented; it describes no real service. -->
<S123:Dataset xmlns:S123="http://www.iho.int/S123/2.0"
    xmlns:S100="http://www.iho.int/s100gml/5.0"
    xmlns:gml="http://www.opengis.net/gml/3.2"
    xmlns:xlink="http://www.w3.org/1999/xlink"
    gml:id="SYNTH123.RADIO">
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
    <S100:datasetFileIdentifier>123XX00SYNTH.GML</S100:datasetFileIdentifier>
    <S100:datasetTitle>Synthetic marine radio services</S100:datasetTitle>
    <S100:datasetReferenceDate>2026-12-01</S100:datasetReferenceDate>
    <S100:datasetLanguage>eng</S100:datasetLanguage>
    <S100:datasetTopicCategory>transportation</S100:datasetTopicCategory>
    <S100:datasetPurpose>base</S100:datasetPurpose>
    <S100:updateNumber>0</S100:updateNumber>
  </S100:DatasetIdentificationInformation>
  <S123:members>
    <S123:Authority gml:id="AUTH.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic Maritime Authority</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:categoryOfAuthority code="15">Maritime</S123:categoryOfAuthority>
      <S123:theContactDetails xlink:href="#CONT.3" xlink:title="AuthorityContact"/>
      <S123:theServiceHours xlink:href="#HOURS.1" xlink:title="AuthorityHours"/>
    </S123:Authority>
    <S123:ContactDetails gml:id="CONT.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic Radio</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:contactInstructions>Call on VHF channel 16, then work on channel 67.</S123:contactInstructions>
      <S123:telecommunications>
        <S123:telecommunicationIdentifier>+000 1111 2222</S123:telecommunicationIdentifier>
        <S123:telecommunicationService code="1">Voice</S123:telecommunicationService>
      </S123:telecommunications>
      <S123:telecommunications>
        <S123:telecommunicationIdentifier>radio@example.invalid</S123:telecommunicationIdentifier>
        <S123:telecommunicationService code="8">Email</S123:telecommunicationService>
      </S123:telecommunications>
      <S123:onlineResource>
        <S123:linkage>https://radio.example.invalid</S123:linkage>
      </S123:onlineResource>
      <S123:callName>Synthetic Radio</S123:callName>
      <S123:callSign>XXA99</S123:callSign>
      <S123:communicationChannel>16</S123:communicationChannel>
      <S123:communicationChannel>67</S123:communicationChannel>
      <S123:mMSICode>009990001</S123:mMSICode>
      <S123:language>eng</S123:language>
    </S123:ContactDetails>
    <S123:ContactDetails gml:id="CONT.2">
      <S123:telecommunications>
        <S123:telecommunicationIdentifier>+000 1111 9999</S123:telecommunicationIdentifier>
        <S123:telecommunicationService code="1">Voice</S123:telecommunicationService>
      </S123:telecommunications>
      <S123:mMSICode>009990002</S123:mMSICode>
    </S123:ContactDetails>
    <S123:ContactDetails gml:id="CONT.3">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic Maritime Authority duty office</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:telecommunications>
        <S123:telecommunicationIdentifier>+000 3333 4444</S123:telecommunicationIdentifier>
        <S123:telecommunicationService code="2">Facsimile</S123:telecommunicationService>
      </S123:telecommunications>
    </S123:ContactDetails>
    <S123:ServiceHours gml:id="HOURS.1">
      <S123:scheduleByDayOfWeek>
        <S123:categoryOfSchedule code="1">Normal Operation</S123:categoryOfSchedule>
        <S123:timeIntervalsByDayOfWeek>
          <S123:dayOfWeek code="2">Monday</S123:dayOfWeek>
          <S123:dayOfWeek code="6">Friday</S123:dayOfWeek>
          <S123:dayOfWeekIsRange>true</S123:dayOfWeekIsRange>
          <S123:timeOfDayStart>08:00:00Z</S123:timeOfDayStart>
          <S123:timeOfDayEnd>17:00:00Z</S123:timeOfDayEnd>
        </S123:timeIntervalsByDayOfWeek>
      </S123:scheduleByDayOfWeek>
      <S123:scheduleByDayOfWeek>
        <S123:categoryOfSchedule code="2">Closure</S123:categoryOfSchedule>
        <S123:timeIntervalsByDayOfWeek>
          <S123:dayOfWeek code="1">Sunday</S123:dayOfWeek>
        </S123:timeIntervalsByDayOfWeek>
      </S123:scheduleByDayOfWeek>
      <S123:partialWorkingDay xlink:href="#NSWD.1" xlink:title="ExceptionalWorkday"/>
    </S123:ServiceHours>
    <S123:NonStandardWorkingDay gml:id="NSWD.1">
      <S123:dateFixed>2026-12-25</S123:dateFixed>
    </S123:NonStandardWorkingDay>
    <S123:TransmissionDetails gml:id="TRAN.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>VHF working channels</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:typeOfRadioService code="1">Digital Selective Calling</S123:typeOfRadioService>
      <S123:typeOfRadioService code="2">Radio Telephony</S123:typeOfRadioService>
      <S123:frequencyBand code="5">VHF</S123:frequencyBand>
      <S123:radioChannelDetails>
        <S123:communicationChannel>70</S123:communicationChannel>
        <S123:frequencyPair>
          <S123:frequencyShoreStationReceives>156525000</S123:frequencyShoreStationReceives>
          <S123:frequencyShoreStationTransmits>156525000</S123:frequencyShoreStationTransmits>
        </S123:frequencyPair>
        <S123:hoursOfWatch>H24</S123:hoursOfWatch>
      </S123:radioChannelDetails>
      <S123:radioChannelDetails>
        <S123:communicationChannel>16</S123:communicationChannel>
        <S123:frequencyPair>
          <S123:frequencyShoreStationReceives>156800000</S123:frequencyShoreStationReceives>
          <S123:frequencyShoreStationTransmits>156800000</S123:frequencyShoreStationTransmits>
        </S123:frequencyPair>
        <S123:hoursOfWatch>H24</S123:hoursOfWatch>
      </S123:radioChannelDetails>
    </S123:TransmissionDetails>
    <S123:TransmissionDetails gml:id="TRAN.2">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>NAVTEX 518 kHz</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:typeOfRadioService code="9">NAVTEX</S123:typeOfRadioService>
      <S123:frequencyBand code="2">MF</S123:frequencyBand>
      <S123:classOfEmission>F1B</S123:classOfEmission>
      <S123:radioChannelDetails>
        <S123:frequencyPair>
          <S123:frequencyShoreStationTransmits>518000</S123:frequencyShoreStationTransmits>
        </S123:frequencyPair>
      </S123:radioChannelDetails>
      <S123:theBroadcastDetails xlink:href="#BCST.1" xlink:title="BroadcastTransmission"/>
    </S123:TransmissionDetails>
    <S123:BroadcastDetails gml:id="BCST.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>NAVTEX broadcasts</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:language>eng</S123:language>
      <S123:categoryOfBroadcastCommunication code="3">Public</S123:categoryOfBroadcastCommunication>
      <S123:broadcastContent>
        <S123:typeOfBroadcastContent code="1">Navigational Warning</S123:typeOfBroadcastContent>
      </S123:broadcastContent>
      <S123:broadcastContent>
        <S123:typeOfBroadcastContent code="2">Meteorological Warnings and Forecasts</S123:typeOfBroadcastContent>
      </S123:broadcastContent>
      <S123:timesOfTransmission>
        <S123:transmissionTime>00:40:00Z</S123:transmissionTime>
        <S123:transmissionTime>04:40:00Z</S123:transmissionTime>
        <S123:transmissionTime>08:40:00Z</S123:transmissionTime>
      </S123:timesOfTransmission>
      <S123:theTransmissionDetails xlink:href="#TRAN.2" xlink:title="BroadcastTransmission"/>
    </S123:BroadcastDetails>
    <S123:RadioControlCentre gml:id="RCC.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic MRCC</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:isMRCC>true</S123:isMRCC>
      <S123:acceptAMVER>true</S123:acceptAMVER>
      <S123:hoursOfWatch>H24</S123:hoursOfWatch>
      <S123:theContactDetails xlink:href="#CONT.2" xlink:title="AuthorityContact"/>
      <S123:theTMAS xlink:href="#TMAS.1" xlink:title="TMAS"/>
    </S123:RadioControlCentre>
    <S123:TelemedicalAssistanceService gml:id="TMAS.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic TMAS</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:contactInstructions>Request medical advice through any coast station.</S123:contactInstructions>
      <S123:telecommunications>
        <S123:telecommunicationIdentifier>+000 5555 6666</S123:telecommunicationIdentifier>
        <S123:telecommunicationService code="1">Voice</S123:telecommunicationService>
      </S123:telecommunications>
      <S123:languageInformation>English</S123:languageInformation>
    </S123:TelemedicalAssistanceService>
    <S123:ConnectivityQualityOfService gml:id="QOS.1">
      <S123:uplinkBandwidth>64</S123:uplinkBandwidth>
      <S123:downlinkBandwidth>256</S123:downlinkBandwidth>
    </S123:ConnectivityQualityOfService>
    <S123:Applicability gml:id="APPL.1">
      <S123:inBallast>false</S123:inBallast>
    </S123:Applicability>
    <S123:Regulations gml:id="REGS.1">
      <S123:textContent>
        <S123:information>
          <S123:language>eng</S123:language>
          <S123:text>Vessels over 300 GT report on entering the area.</S123:text>
        </S123:information>
      </S123:textContent>
      <S123:isApplicableTo xlink:href="#APPL.1" xlink:title="InclusionType"/>
    </S123:Regulations>
    <S123:Restrictions gml:id="REST.1">
      <S123:textContent>
        <S123:information>
          <S123:language>eng</S123:language>
          <S123:text>No transmissions on channel 70 except DSC.</S123:text>
        </S123:information>
      </S123:textContent>
    </S123:Restrictions>
    <S123:Recommendations gml:id="RECO.1">
      <S123:textContent>
        <S123:information>
          <S123:language>eng</S123:language>
          <S123:text>Keep a listening watch on channel 16.</S123:text>
        </S123:information>
      </S123:textContent>
    </S123:Recommendations>
    <S123:NauticalInformation gml:id="NINF.1">
      <S123:textContent>
        <S123:information>
          <S123:language>eng</S123:language>
          <S123:text>Synthetic test data.</S123:text>
        </S123:information>
      </S123:textContent>
    </S123:NauticalInformation>
    <S123:SpatialQuality gml:id="SQ.1">
      <S123:qualityOfHorizontalMeasurement code="4">Approximate</S123:qualityOfHorizontalMeasurement>
    </S123:SpatialQuality>
    <S123:DataCoverage gml:id="DC.1">
      <S123:maximumDisplayScale>10000</S123:maximumDisplayScale>
      <S123:minimumDisplayScale>10000000</S123:minimumDisplayScale>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="DC.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>40.0 -30.0 40.0 -20.0 46.0 -20.0 46.0 -30.0 40.0 -30.0</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:DataCoverage>
    <S123:QualityOfNonBathymetricData gml:id="QNB.1">
      <S123:categoryOfTemporalVariation code="5">Unlikely to Change</S123:categoryOfTemporalVariation>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="QNB.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>40.0 -30.0 40.0 -20.0 46.0 -20.0 46.0 -30.0 40.0 -30.0</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:QualityOfNonBathymetricData>
    <S123:RadioStation gml:id="RS.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic Radio</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:categoryOfRadioStation code="19">Radio Telephone Station</S123:categoryOfRadioStation>
      <S123:estimatedRangeOfTransmission>40</S123:estimatedRangeOfTransmission>
      <S123:status code="1">Permanent</S123:status>
      <S123:radiocommunicationIdentifier>
        <S123:callSign>XXA99</S123:callSign>
        <S123:mMSICode>009990001</S123:mMSICode>
      </S123:radiocommunicationIdentifier>
      <S123:sectorLimit>
        <S123:sectorLimitOne>
          <S123:sectorBearing>200</S123:sectorBearing>
          <S123:sectorLineLength>5</S123:sectorLineLength>
        </S123:sectorLimitOne>
        <S123:sectorLimitTwo>
          <S123:sectorBearing>340</S123:sectorBearing>
          <S123:sectorLineLength>5</S123:sectorLineLength>
        </S123:sectorLimitTwo>
      </S123:sectorLimit>
      <S123:hoursOfWatch>H24</S123:hoursOfWatch>
      <S123:theTransmissionDetails xlink:href="#TRAN.1" xlink:title="TransmissionService"/>
      <S123:theContactDetails xlink:href="#CONT.1" xlink:title="ServiceContact"/>
      <S123:theControlCentre xlink:href="#RCC.1" xlink:title="RadioServiceControl"/>
      <S123:coordinatingAuthority xlink:href="#AUTH.1" xlink:title="ServiceCoordination"/>
      <S123:theRxN xlink:href="#RECO.1" xlink:title="AssociatedRxN"/>
      <S123:serviceArea xlink:href="#CSA.1" xlink:title="ServiceProvisionArea"/>
      <S123:geometry>
        <S100:pointProperty>
          <S100:Point gml:id="RS.1.P" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:pos>43.0 -25.0</gml:pos>
          </S100:Point>
        </S100:pointProperty>
      </S123:geometry>
    </S123:RadioStation>
    <S123:RadioStation gml:id="RS.2">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic NAVTEX</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:categoryOfRadioStation code="10">Differential GNSS</S123:categoryOfRadioStation>
      <S123:transmissionContent>NAVTEX and DGNSS corrections</S123:transmissionContent>
      <S123:remoteControlled>true</S123:remoteControlled>
      <S123:radiocommunicationIdentifier>
        <S123:coastStationIdentificationCode>999</S123:coastStationIdentificationCode>
      </S123:radiocommunicationIdentifier>
      <S123:theTransmissionDetails xlink:href="#TRAN.2" xlink:title="TransmissionService"/>
      <S123:theBroadcastDetails xlink:href="#BCST.1" xlink:title="BroadcastService"/>
      <S123:geometry>
        <S100:pointProperty>
          <S100:Point gml:id="RS.2.P" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:pos>44.5 -22.0</gml:pos>
          </S100:Point>
        </S100:pointProperty>
      </S123:geometry>
    </S123:RadioStation>
    <S123:NAVAREA gml:id="NAV.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>NAVAREA XC</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:idNAVAREA>XC</S123:idNAVAREA>
      <S123:coordinatingAuthority xlink:href="#AUTH.1" xlink:title="ServiceCoordination"/>
      <S123:theBroadcastDetails xlink:href="#BCST.1" xlink:title="BroadcastService"/>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="NAV.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>40.2 -29.8 40.2 -20.2 45.8 -20.2 45.8 -29.8 40.2 -29.8</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:NAVAREA>
    <S123:METAREA gml:id="MET.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>METAREA XC</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:idMETAREA>XC</S123:idMETAREA>
      <S123:theServiceHours xlink:href="#HOURS.1" xlink:title="LocationHours"/>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="MET.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>40.4 -29.6 40.4 -20.4 45.6 -20.4 45.6 -29.6 40.4 -29.6</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:METAREA>
    <S123:GMDSSArea gml:id="GMD.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic GMDSS sea area A1</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:idNAVAREA>XC</S123:idNAVAREA>
      <S123:categoryOfGMDSSArea code="1">Area A1</S123:categoryOfGMDSSArea>
      <S123:theControlCentre xlink:href="#RCC.1" xlink:title="RadioServiceControl"/>
      <S123:serviceProvider xlink:href="#RS.1" xlink:title="ServiceProvisionArea"/>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="GMD.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>42.4 -26.0 42.4 -24.0 43.6 -24.0 43.6 -26.0 42.4 -26.0</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:GMDSSArea>
    <S123:NAVTEXServiceArea gml:id="NTX.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic NAVTEX service area</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:typeOfNAVTEXService code="1">International NAVTEX</S123:typeOfNAVTEXService>
      <S123:idNAVAREA>XC</S123:idNAVAREA>
      <S123:transmitterIdentificationCharacter>Q</S123:transmitterIdentificationCharacter>
      <S123:status code="1">Permanent</S123:status>
      <S123:theTransmissionDetails xlink:href="#TRAN.2" xlink:title="TransmissionService"/>
      <S123:serviceProvider xlink:href="#RS.2" xlink:title="ServiceProvisionArea"/>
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
    <S123:RadioServiceArea gml:id="RSA.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic VHF coverage</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:languageInformation>English</S123:languageInformation>
      <S123:hoursOfWatch>H24</S123:hoursOfWatch>
      <S123:theTransmissionDetails xlink:href="#TRAN.1" xlink:title="TransmissionService"/>
      <S123:theContactDetails xlink:href="#CONT.1" xlink:title="ServiceContact"/>
      <S123:serviceProvider xlink:href="#RS.1" xlink:title="ServiceProvisionArea"/>
      <S123:theCollection xlink:href="#RSAA.1" xlink:title="coreAggregation"/>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="RSA.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>42.6 -25.6 42.6 -24.4 43.4 -24.4 43.4 -25.6 42.6 -25.6</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:RadioServiceArea>
    <S123:RadioServiceAreaAggregate gml:id="RSAA.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic VHF coverage aggregate</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:theComponent xlink:href="#RSA.1" xlink:title="coreAggregation"/>
    </S123:RadioServiceAreaAggregate>
    <S123:SearchAndRescueRegion gml:id="SRR.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic SRR</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:theControlCentre xlink:href="#RCC.1" xlink:title="RadioServiceControl"/>
      <S123:theTMAS xlink:href="#TMAS.1" xlink:title="TMAS"/>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="SRR.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>40.6 -29.4 40.6 -20.6 45.4 -20.6 45.4 -29.4 40.6 -29.4</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:SearchAndRescueRegion>
    <S123:WeatherForecastAndWarningArea gml:id="WFA.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic coastal forecast area</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:categoryOfForecastOrWarningArea code="4">National Coastal</S123:categoryOfForecastOrWarningArea>
      <S123:idMETAREA>XC</S123:idMETAREA>
      <S123:theBroadcastDetails xlink:href="#BCST.1" xlink:title="BroadcastService"/>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="WFA.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>41.0 -28.0 41.0 -26.0 42.0 -26.0 42.0 -28.0 41.0 -28.0</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:WeatherForecastAndWarningArea>
    <S123:ConnectivitySubscriptionArea gml:id="CSA.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic cellular coverage</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:categoryOfConnectivitySubscription code="3">Cellular Communication</S123:categoryOfConnectivitySubscription>
      <S123:connectivityServiceProvider xlink:href="#AUTH.1" xlink:title="ConnectivityService"/>
      <S123:theQoS xlink:href="#QOS.1" xlink:title="AvailableQoS"/>
      <S123:serviceProvider xlink:href="#RS.1" xlink:title="ServiceProvisionArea"/>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="CSA.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>41.0 -24.0 41.0 -22.0 42.0 -22.0 42.0 -24.0 41.0 -24.0</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:ConnectivitySubscriptionArea>
    <S123:IndeterminateZone gml:id="IZ.1">
      <S123:featureName>
        <S123:language>eng</S123:language>
        <S123:name>Synthetic indeterminate zone</S123:name>
        <S123:nameUsage code="1">Default Name Display</S123:nameUsage>
      </S123:featureName>
      <S123:informationConfidence code="4">Low Likelihood</S123:informationConfidence>
      <S123:geometry>
        <S100:surfaceProperty>
          <S100:Surface gml:id="IZ.1.S" srsName="http://www.opengis.net/def/crs/EPSG/0/4326">
            <gml:patches>
              <gml:PolygonPatch>
                <gml:exterior>
                  <gml:LinearRing>
                    <gml:posList>44.0 -29.0 44.0 -27.0 45.0 -27.0 45.0 -29.0 44.0 -29.0</gml:posList>
                  </gml:LinearRing>
                </gml:exterior>
              </gml:PolygonPatch>
            </gml:patches>
          </S100:Surface>
        </S100:surfaceProperty>
      </S123:geometry>
    </S123:IndeterminateZone>
  </S123:members>
</S123:Dataset>
