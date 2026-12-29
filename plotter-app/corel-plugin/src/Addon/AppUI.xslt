<?xml version="1.0"?>
<!-- Registers the Cutter button and docker with CorelDRAW. -->
<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:frmwrk="Corel Framework Data" exclude-result-prefixes="frmwrk">
  <xsl:output method="xml" encoding="UTF-8" indent="yes"/>
  <frmwrk:uiconfig>
    <frmwrk:applicationInfo userConfiguration="true"/>
  </frmwrk:uiconfig>
  <xsl:template match="node()|@*">
    <xsl:copy><xsl:apply-templates select="node()|@*"/></xsl:copy>
  </xsl:template>
  <xsl:template match="uiConfig/items">
    <xsl:copy>
      <xsl:apply-templates select="node()|@*"/>
      <itemData guid="d2fae6f5-e296-4c00-ace8-d629a4be5c84" type="wpfhost" hostedType="Addons\CutterPlugin\CutterPlugin.dll,CutterPlugin.ToolbarButton" enable="true"/>
      <itemData guid="389fa105-955a-441f-9745-db5ed6905ca5" type="wpfhost" hostedType="Addons\CutterPlugin\CutterPlugin.dll,CutterPlugin.DockerPanel" enable="true"/>
      <itemData guid="5f03a41f-4119-4921-a5c4-a225f90e0838" type="checkButton" noBmpOnMenu="true" check="*Docker('805de318-a566-44b9-b006-86acce10994a')" dynamicCategory="2cc24a3e-fe24-4708-9a74-9c75406eebcd" userCaption="Cutter" enable="true"/>
    </xsl:copy>
  </xsl:template>
  <xsl:template match="uiConfig/dockers">
    <xsl:copy>
      <xsl:apply-templates select="node()|@*"/>
      <dockerData guid="805de318-a566-44b9-b006-86acce10994a" userCaption="Cutter" wantReturn="true" focusStyle="noThrow">
        <container><item dock="fill" margin="0,0,0,0" guidRef="389fa105-955a-441f-9745-db5ed6905ca5"/></container>
      </dockerData>
    </xsl:copy>
  </xsl:template>
</xsl:stylesheet>
