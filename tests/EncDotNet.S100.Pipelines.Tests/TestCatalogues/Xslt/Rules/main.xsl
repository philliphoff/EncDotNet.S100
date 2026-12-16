<?xml version="1.0" encoding="utf-8"?>
<!--
  Entry rule of the synthetic XSLT test catalogue (S-100 Part 9 §9-13.3.28).
  Draws TESTSYM for every feature, whatever the product's FeatureXML shape:
  the neutral <Dataset><Features> form, S-101's <S100:Feature> form and the
  original GML S-411 passes through (members of a feature container).
-->
<xsl:transform xmlns:xsl="http://www.w3.org/1999/XSL/Transform" version="1.0">
  <xsl:output method="xml" encoding="UTF-8" indent="yes"/>
  <xsl:include href="point.xsl"/>

  <xsl:param name="SafetyContour"/>

  <xsl:template match="/">
    <displayList>
      <xsl:for-each select="/*/*[local-name()='Features']/*[@id]
                            | /*/*[local-name()='Feature'][@id]
                            | //*[local-name()='IceFeatureMember' or local-name()='members' or local-name()='member']/*[@*[local-name()='id']]">
        <xsl:call-template name="testPoint">
          <xsl:with-param name="featureReference" select="@*[local-name()='id']"/>
        </xsl:call-template>
      </xsl:for-each>
    </displayList>
  </xsl:template>
</xsl:transform>
