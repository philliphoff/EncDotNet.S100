<?xml version="1.0" encoding="utf-8"?>
<!-- Sub-template of the synthetic XSLT test catalogue: one point instruction (S-100 Part 9 §9-11). -->
<xsl:transform xmlns:xsl="http://www.w3.org/1999/XSL/Transform" version="1.0">
  <xsl:template name="testPoint">
    <xsl:param name="featureReference"/>
    <pointInstruction>
      <featureReference><xsl:value-of select="$featureReference"/></featureReference>
      <viewingGroup>1</viewingGroup>
      <displayPlane>OverRadar</displayPlane>
      <drawingPriority>1</drawingPriority>
      <symbol reference="TESTSYM"/>
    </pointInstruction>
  </xsl:template>
</xsl:transform>
