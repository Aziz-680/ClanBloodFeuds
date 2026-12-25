using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.Prefabs2;
using TaleWorlds.Library;

namespace ClanBloodFeuds.UI
{
    internal static class NativePrefabHelper
    {
        private static XmlDocument _clanScreenDoc;
        private static List<XmlDocument> _clanSubDocs;
        private static bool _loaded;

        private static void EnsureLoaded()
        {
            if (_loaded)
                return;

            _loaded = true;
            _clanSubDocs = new List<XmlDocument>();

            try
            {
                string baseDir = BasePath.Name ?? "";
                string clanPrefabDir = Path.Combine(baseDir, "Modules", "SandBox", "GUI", "Prefabs", "Clan");

                string clanScreenPath = Path.Combine(clanPrefabDir, "ClanScreen.xml");
                if (File.Exists(clanScreenPath))
                {
                    var doc = new XmlDocument();
                    doc.Load(clanScreenPath);
                    _clanScreenDoc = doc;
                }

                if (Directory.Exists(clanPrefabDir))
                {
                    string[] xmlFiles = Directory.GetFiles(clanPrefabDir, "*.xml", SearchOption.AllDirectories);
                    for (int i = 0; i < xmlFiles.Length; i++)
                    {
                        try
                        {
                            var subDoc = new XmlDocument();
                            subDoc.Load(xmlFiles[i]);
                            _clanSubDocs.Add(subDoc);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
        }

        // Extracts the genuine dark stone/bronze selectable tuple brush from installed Clan prefabs (never green ButtonBrush2)
        public static string GetNativeTupleBrush()
        {
            EnsureLoaded();
            if (_clanSubDocs != null)
            {
                for (int i = 0; i < _clanSubDocs.Count; i++)
                {
                    XmlNodeList nodes = _clanSubDocs[i].SelectNodes("//ButtonWidget[@Brush]");
                    if (nodes == null)
                        continue;

                    foreach (XmlNode node in nodes)
                    {
                        if (node is not XmlElement el)
                            continue;

                        string brush = el.GetAttribute("Brush");
                        string isSel = el.GetAttribute("IsSelected");
                        if (string.IsNullOrEmpty(brush) ||
                            brush.StartsWith("ButtonBrush", StringComparison.OrdinalIgnoreCase) ||
                            brush.StartsWith("Header.Tab", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (isSel == "@IsSelected" || brush.IndexOf("Tuple", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return brush;
                        }
                    }
                }
            }

            return "Header.Tab.Center";
        }

        // Extracts the genuine collapsible left-panel category header brush from installed Clan prefabs
        public static string GetNativeCollapsibleHeaderBrush()
        {
            EnsureLoaded();
            if (_clanSubDocs != null)
            {
                for (int i = 0; i < _clanSubDocs.Count; i++)
                {
                    XmlNodeList nodes = _clanSubDocs[i].SelectNodes("//ButtonWidget[@Brush]");
                    if (nodes == null)
                        continue;

                    foreach (XmlNode node in nodes)
                    {
                        if (node is not XmlElement el)
                            continue;

                        string brush = el.GetAttribute("Brush");
                        if (string.IsNullOrEmpty(brush) ||
                            brush.StartsWith("Header.Tab", StringComparison.OrdinalIgnoreCase) ||
                            brush.StartsWith("ButtonBrush", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (brush.IndexOf("Collapsible", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            brush.IndexOf("LeftPanel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            brush.IndexOf("Header", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return brush;
                        }
                    }
                }
            }

            return "Header.Tab.Center";
        }

        public static string BuildShieldBannerXml(string dataSourceName, int width, int height)
        {
            EnsureLoaded();
            try
            {
                XmlElement maskNode = (_clanScreenDoc?.SelectSingleNode("//MaskedTextureWidget[@DataSource='{ClanBanner}']")
                                    ?? _clanScreenDoc?.SelectSingleNode("//*[@DataSource='{ClanBanner}']//MaskedTextureWidget")
                                    ?? _clanScreenDoc?.SelectSingleNode("//MaskedTextureWidget[contains(@Brush,'Banner')]")) as XmlElement;

                if (maskNode != null)
                {
                    XmlElement clone = (XmlElement)maskNode.CloneNode(deep: false);
                    clone.RemoveAll();

                    foreach (XmlAttribute attr in maskNode.Attributes)
                    {
                        if (attr.Name.StartsWith("Margin", StringComparison.Ordinal) ||
                            attr.Name.StartsWith("Position", StringComparison.Ordinal) ||
                            attr.Name.StartsWith("Command", StringComparison.Ordinal) ||
                            attr.Name == "Id")
                        {
                            continue;
                        }
                        clone.SetAttribute(attr.Name, attr.Value);
                    }

                    clone.SetAttribute("DataSource", "{" + dataSourceName + "}");
                    clone.SetAttribute("WidthSizePolicy", "Fixed");
                    clone.SetAttribute("HeightSizePolicy", "Fixed");
                    clone.SetAttribute("SuggestedWidth", width.ToString());
                    clone.SetAttribute("SuggestedHeight", height.ToString());
                    clone.SetAttribute("HorizontalAlignment", "Center");
                    clone.SetAttribute("VerticalAlignment", "Center");
                    return clone.OuterXml;
                }
            }
            catch
            {
            }

            return $@"<ImageIdentifierWidget DataSource=""{{{dataSourceName}}}"" WidthSizePolicy=""Fixed"" HeightSizePolicy=""Fixed"" SuggestedWidth=""{width}"" SuggestedHeight=""{height}"" HorizontalAlignment=""Center"" VerticalAlignment=""Center"" ImageId=""@Id"" AdditionalArgs=""@AdditionalArgs"" TextureProviderName=""@TextureProviderName"" />";
        }

        public static string BuildHeroPortraitXml(string heroVmName, int width, int height)
        {
            EnsureLoaded();
            string innerImageXml = @"<ImageIdentifierWidget DataSource=""{ImageIdentifier}"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginLeft=""2"" MarginRight=""2"" MarginTop=""2"" MarginBottom=""2"" ImageId=""@Id"" AdditionalArgs=""@AdditionalArgs"" TextureProviderName=""@TextureProviderName"" />";

            try
            {
                XmlElement portraitImg = (_clanScreenDoc?.SelectSingleNode("//*[@DataSource='{Leader}']//ImageIdentifierWidget")
                                       ?? _clanScreenDoc?.SelectSingleNode("//ImageIdentifierWidget[@DataSource='{ImageIdentifier}']")) as XmlElement;

                if (portraitImg != null)
                {
                    XmlElement clone = (XmlElement)portraitImg.CloneNode(deep: false);
                    clone.RemoveAll();

                    foreach (XmlAttribute attr in portraitImg.Attributes)
                    {
                        if (attr.Name.StartsWith("Margin", StringComparison.Ordinal) ||
                            attr.Name.StartsWith("Position", StringComparison.Ordinal) ||
                            attr.Name == "Id")
                        {
                            continue;
                        }
                        clone.SetAttribute(attr.Name, attr.Value);
                    }

                    clone.SetAttribute("DataSource", "{ImageIdentifier}");
                    clone.SetAttribute("WidthSizePolicy", "StretchToParent");
                    clone.SetAttribute("HeightSizePolicy", "StretchToParent");
                    clone.SetAttribute("MarginLeft", "2");
                    clone.SetAttribute("MarginRight", "2");
                    clone.SetAttribute("MarginTop", "2");
                    clone.SetAttribute("MarginBottom", "2");
                    innerImageXml = clone.OuterXml;
                }
            }
            catch
            {
            }

            return $@"
<ButtonWidget DataSource=""{{{heroVmName}}}"" DoNotPassEventsToChildren=""true"" WidthSizePolicy=""Fixed"" HeightSizePolicy=""Fixed"" SuggestedWidth=""{width}"" SuggestedHeight=""{height}"" VerticalAlignment=""Bottom"" Command.Click=""ExecuteLink"" Sprite=""BlankWhiteSquare_9"" Color=""#5A4935FF"">
  <Children>
    <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginLeft=""1"" MarginRight=""1"" MarginTop=""1"" MarginBottom=""1"" Sprite=""BlankWhiteSquare_9"" Color=""#14110EFF"">
      <Children>
        {innerImageXml}
      </Children>
    </Widget>
  </Children>
</ButtonWidget>";
        }

        // Kingdom-Diplomacy WarTuple style: Dual Opposing Clan Shields (Your Shield VS Enemy Shield)
        public static string BuildWarTupleTemplateXml(string tupleBrush)
        {
            string ourMiniShield = BuildShieldBannerXml("PlayerClanBanner", 32, 40);
            string enemyMiniShield = BuildShieldBannerXml("ClanBanner", 32, 40);

            return $@"
<ItemTemplate>
  <ButtonWidget DoNotPassEventsToChildren=""true"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""64"" MarginBottom=""4"" Brush=""{tupleBrush}"" Command.Click=""ExecuteSelect"" IsSelected=""@IsSelected"">
    <Children>
      <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginLeft=""10"" MarginRight=""12"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
        <Children>
          <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""36"" HeightSizePolicy=""StretchToParent"">
            <Children>
              {ourMiniShield}
            </Children>
          </Widget>
          <TextWidget WidthSizePolicy=""Fixed"" SuggestedWidth=""24"" HeightSizePolicy=""StretchToParent"" Brush=""Popup.Button.Text"" Brush.FontSize=""13"" Brush.FontColor=""#D9534FFF"" Text=""VS"" />
          <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""36"" HeightSizePolicy=""StretchToParent"" MarginRight=""10"">
            <Children>
              {enemyMiniShield}
            </Children>
          </Widget>
          <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" VerticalAlignment=""Center"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
            <Children>
              <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""23"" Brush=""Popup.Description.Text"" Brush.FontSize=""17"" Brush.FontColor=""#FFE8C2FF"" Brush.TextHorizontalAlignment=""Left"" Text=""@ClanNameText"" />
              <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""18"" Brush=""Popup.Description.Text"" Brush.FontSize=""13"" Brush.FontColor=""#B8A78DFF"" Brush.TextHorizontalAlignment=""Left"" Text=""@KingdomNameText"" />
            </Children>
          </ListPanel>
          <ListPanel WidthSizePolicy=""Fixed"" SuggestedWidth=""86"" HeightSizePolicy=""CoverChildren"" VerticalAlignment=""Center"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
            <Children>
              <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""20"" Brush=""Popup.Description.Text"" Brush.FontSize=""14"" Brush.FontColor=""#E25D52FF"" Brush.TextHorizontalAlignment=""Right"" Text=""@RelationText"" />
              <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""17"" Brush=""Popup.Description.Text"" Brush.FontSize=""13"" Brush.FontColor=""#C4B299FF"" Brush.TextHorizontalAlignment=""Right"" Text=""@SubDetailText"" />
            </Children>
          </ListPanel>
        </Children>
      </ListPanel>
    </Children>
  </ButtonWidget>
</ItemTemplate>";
        }

        // Kingdom-Diplomacy TruceTuple style: Clean dark bronze/slate ledger row
        public static string BuildPeaceTupleTemplateXml(string tupleBrush)
        {
            string tupleShield = BuildShieldBannerXml("ClanBanner", 38, 48);

            return $@"
<ItemTemplate>
  <ButtonWidget DoNotPassEventsToChildren=""true"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""60"" MarginBottom=""3"" Brush=""{tupleBrush}"" Command.Click=""ExecuteSelect"" IsSelected=""@IsSelected"">
    <Children>
      <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginLeft=""12"" MarginRight=""14"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
        <Children>
          <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""44"" HeightSizePolicy=""StretchToParent"" MarginRight=""10"">
            <Children>
              {tupleShield}
            </Children>
          </Widget>
          <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" VerticalAlignment=""Center"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
            <Children>
              <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""23"" Brush=""Popup.Description.Text"" Brush.FontSize=""18"" Brush.FontColor=""#F4E4C8FF"" Brush.TextHorizontalAlignment=""Left"" Text=""@ClanNameText"" />
              <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""18"" Brush=""Popup.Description.Text"" Brush.FontSize=""13"" Brush.FontColor=""#B8A78DFF"" Brush.TextHorizontalAlignment=""Left"" Text=""@KingdomNameText"" />
            </Children>
          </ListPanel>
          <ListPanel WidthSizePolicy=""Fixed"" SuggestedWidth=""92"" HeightSizePolicy=""CoverChildren"" VerticalAlignment=""Center"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
            <Children>
              <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""20"" Brush=""Popup.Description.Text"" Brush.FontSize=""14"" Brush.FontColor=""#E6C98FFF"" Brush.TextHorizontalAlignment=""Right"" Text=""@RelationText"" />
              <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""17"" Brush=""Popup.Description.Text"" Brush.FontSize=""13"" Brush.FontColor=""#9E8E76FF"" Brush.TextHorizontalAlignment=""Right"" Text=""@SubDetailText"" />
            </Children>
          </ListPanel>
        </Children>
      </ListPanel>
    </Children>
  </ButtonWidget>
</ItemTemplate>";
        }
    }

    // 1. Keep the Diplomacy tab seamlessly seated between Fiefs and Other in the Clan header bar
    [PrefabExtension("ClanScreen", "//*[@Command.Click='SetSelectedCategory' and @CommandParameter.Click='2']")]
    internal sealed class ClanScreenDiplomacyTabButtonPatch : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Append;

        [PrefabExtensionText]
        public string Content => @"
<ButtonWidget Id=""ClanDiplomacyHeaderTabButton"" DoNotPassEventsToChildren=""true"" WidthSizePolicy=""Fixed"" HeightSizePolicy=""Fixed"" SuggestedWidth=""162"" SuggestedHeight=""47"" VerticalAlignment=""Top"" Brush=""Header.Tab.Center"" Command.Click=""ExecuteSelectClanDiplomacy"" IsSelected=""@IsClanDiplomacySelected"" UpdateChildrenStates=""true"">
  <Children>
    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Brush=""Clan.TabControl.Text"" Text=""@ClanDiplomacyTabText"" />
  </Children>
</ButtonWidget>";
    }

    // 2. Native Kingdom-Diplomacy Page Layout (Dual-Shield War Tuples, Noble Portrait Strips, Opposing Tug-of-War Bars, Bottom Proposal Bar)
    [PrefabExtension("ClanScreen", "//ClanIncome")]
    internal sealed class ClanScreenDiplomacyPanelPatch : PrefabExtensionInsertPatch
    {
        public override InsertType Type => InsertType.Append;

        [PrefabExtensionText]
        public string Content
        {
            get
            {
                string tupleBrush = NativePrefabHelper.GetNativeTupleBrush();
                string sectionHeaderBrush = NativePrefabHelper.GetNativeCollapsibleHeaderBrush();

                string warTupleTemplate = NativePrefabHelper.BuildWarTupleTemplateXml(tupleBrush);
                string peaceTupleTemplate = NativePrefabHelper.BuildPeaceTupleTemplateXml(tupleBrush);

                string playerShield = NativePrefabHelper.BuildShieldBannerXml("PlayerClanBanner", 80, 102);
                string targetShield = NativePrefabHelper.BuildShieldBannerXml("SelectedClanBanner", 80, 102);

                string playerLeaderPortrait = NativePrefabHelper.BuildHeroPortraitXml("PlayerLeader", 88, 68);
                string targetLeaderPortrait = NativePrefabHelper.BuildHeroPortraitXml("SelectedClanLeader", 88, 68);
                string miniNoblePortrait = NativePrefabHelper.BuildHeroPortraitXml("NobleHero", 54, 42);

                string ourBrideGroomPortrait = NativePrefabHelper.BuildHeroPortraitXml("OurMarriageHero", 56, 44);
                string theirBrideGroomPortrait = NativePrefabHelper.BuildHeroPortraitXml("TheirMarriageHero", 56, 44);

                return $@"
<Widget Id=""ClanDiplomacyRootPanel"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" IsVisible=""@IsClanDiplomacySelected"">
  <Children>
    <ListPanel DataSource=""{{ClanDiplomacy}}"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""6"" MarginBottom=""6"" MarginLeft=""22"" MarginRight=""22"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
      <Children>

        <!-- ================= LEFT SIDEBAR (NATIVE KINGDOM DIPLOMACY LEDGER) ================= -->
        <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""435"" HeightSizePolicy=""StretchToParent"" MarginRight=""16"" Sprite=""BlankWhiteSquare_9"" Color=""#473929FF"">
          <Children>
            <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""1"" MarginBottom=""1"" MarginLeft=""1"" MarginRight=""1"" Sprite=""BlankWhiteSquare_9"" Color=""#110E0BF2"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
              <Children>

                <!-- Realm Filter Header -->
                <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""46"" Sprite=""BlankWhiteSquare_9"" Color=""#1A1510FF"">
                  <Children>
                    <ButtonWidget DoNotPassEventsToChildren=""true"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""36"" VerticalAlignment=""Center"" MarginLeft=""8"" MarginRight=""8"" Brush=""Header.Tab.Center"" Command.Click=""ExecuteCycleKingdomFilter"">
                      <Children>
                        <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Brush=""Clan.TabControl.Text"" Brush.FontSize=""16"" Text=""@KingdomFilterButtonText"" />
                      </Children>
                    </ButtonWidget>
                  </Children>
                </Widget>

                <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""1"" Sprite=""BlankWhiteSquare_9"" Color=""#5A4832AA"" />

                <!-- Scrollable Collapsible Lists: Clan Wars | Allied Clans | Other Clans -->
                <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"">
                  <Children>
                    <ScrollablePanel Id=""ClanDiplomacyScrollPanel"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""6"" MarginBottom=""6"" MarginLeft=""6"" MarginRight=""16"" AutoHideScrollBars=""true"" ClipRect=""ClanDiplomacyClipRect"" InnerPanel=""ClanDiplomacyClipRect\ClanDiplomacyInnerList"" VerticalScrollbar=""..\ClanDiplomacyScrollbar"">
                      <Children>
                        <Widget Id=""ClanDiplomacyClipRect"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" ClipContents=""true"">
                          <Children>
                            <ListPanel Id=""ClanDiplomacyInnerList"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                              <Children>

                                <!-- Group 1: Clan Wars (Dual-Shield WarTuple) -->
                                <ButtonWidget DoNotPassEventsToChildren=""true"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""38"" MarginBottom=""4"" Brush=""{sectionHeaderBrush}"" Command.Click=""ExecuteToggleWarsSection"">
                                  <Children>
                                    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginLeft=""14"" Brush=""Popup.Description.Text"" Brush.FontSize=""17"" Brush.FontColor=""#E8C98FFF"" Brush.TextHorizontalAlignment=""Left"" Text=""@WarsHeaderText"" />
                                  </Children>
                                </ButtonWidget>
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""30"" MarginLeft=""12"" MarginRight=""12"" MarginBottom=""6"" Brush=""Popup.Description.Text"" Brush.FontSize=""14"" Brush.FontColor=""#9A8B75FF"" Text=""@NoWarsHintText"" IsVisible=""@ShowNoWarsHint"" />
                                <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" MarginBottom=""8"" IsVisible=""@ShowWarsList"">
                                  <Children>
                                    <ListPanel DataSource=""{{EnemyClans}}"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                                      {warTupleTemplate}
                                    </ListPanel>
                                  </Children>
                                </Widget>

                                <!-- Group 2: Allied Clans -->
                                <ButtonWidget DoNotPassEventsToChildren=""true"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""38"" MarginBottom=""4"" Brush=""{sectionHeaderBrush}"" Command.Click=""ExecuteToggleAlliesSection"">
                                  <Children>
                                    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginLeft=""14"" Brush=""Popup.Description.Text"" Brush.FontSize=""17"" Brush.FontColor=""#E8C98FFF"" Brush.TextHorizontalAlignment=""Left"" Text=""@AlliesHeaderText"" />
                                  </Children>
                                </ButtonWidget>
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""30"" MarginLeft=""12"" MarginRight=""12"" MarginBottom=""6"" Brush=""Popup.Description.Text"" Brush.FontSize=""14"" Brush.FontColor=""#9A8B75FF"" Text=""@NoAlliesHintText"" IsVisible=""@ShowNoAlliesHint"" />
                                <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" MarginBottom=""8"" IsVisible=""@ShowAlliesList"">
                                  <Children>
                                    <ListPanel DataSource=""{{AlliedClans}}"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                                      {peaceTupleTemplate}
                                    </ListPanel>
                                  </Children>
                                </Widget>

                                <!-- Group 3: Other Clans -->
                                <ButtonWidget DoNotPassEventsToChildren=""true"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""38"" MarginBottom=""4"" Brush=""{sectionHeaderBrush}"" Command.Click=""ExecuteToggleNeutralsSection"">
                                  <Children>
                                    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginLeft=""14"" Brush=""Popup.Description.Text"" Brush.FontSize=""17"" Brush.FontColor=""#E8C98FFF"" Brush.TextHorizontalAlignment=""Left"" Text=""@NeutralsHeaderText"" />
                                  </Children>
                                </ButtonWidget>
                                <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" IsVisible=""@ShowNeutralsList"">
                                  <Children>
                                    <ListPanel DataSource=""{{NeutralClans}}"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                                      {peaceTupleTemplate}
                                    </ListPanel>
                                  </Children>
                                </Widget>

                              </Children>
                            </ListPanel>
                          </Children>
                        </Widget>
                      </Children>
                    </ScrollablePanel>

                    <ScrollbarWidget Id=""ClanDiplomacyScrollbar"" WidthSizePolicy=""Fixed"" SuggestedWidth=""7"" HeightSizePolicy=""StretchToParent"" HorizontalAlignment=""Right"" MarginTop=""6"" MarginBottom=""6"" MarginRight=""4"" AlignmentAxis=""Vertical"" Handle=""ClanDiplomacyScrollbarHandle"" MaxValue=""100"" MinValue=""0"">
                      <Children>
                        <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Sprite=""BlankWhiteSquare_9"" Color=""#241E17FF"" />
                        <Widget Id=""ClanDiplomacyScrollbarHandle"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""60"" Sprite=""BlankWhiteSquare_9"" Color=""#8C7355FF"" />
                      </Children>
                    </ScrollbarWidget>
                  </Children>
                </Widget>

              </Children>
            </ListPanel>
          </Children>
        </Widget>

        <!-- ================= RIGHT PANEL (KINGDOM DIPLOMACY OVERVIEW & COMPARISON BARS) ================= -->
        <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Sprite=""BlankWhiteSquare_9"" Color=""#473929FF"">
          <Children>
            <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""1"" MarginBottom=""1"" MarginLeft=""1"" MarginRight=""1"" Sprite=""BlankWhiteSquare_9"" Color=""#110E0BF2"">
              <Children>
                <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""14"" MarginBottom=""14"" MarginLeft=""20"" MarginRight=""20"" IsVisible=""@HasSelectedClan"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                  <Children>

                    <!-- 1. TOP DUAL-FACTION BANNER & NOBLE PORTRAIT STRIP (KINGDOM DIPLOMACY HEADER) -->
                    <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""172"" Sprite=""BlankWhiteSquare_9"" Color=""#191410F5"">
                      <Children>
                        <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginLeft=""18"" MarginRight=""18"" MarginTop=""12"" MarginBottom=""12"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                          <Children>

                            <!-- Left Faction: Your Clan Shield, Name & Noble Portraits -->
                            <ListPanel WidthSizePolicy=""Fixed"" SuggestedWidth=""455"" HeightSizePolicy=""StretchToParent"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                              <Children>
                                <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""86"" HeightSizePolicy=""StretchToParent"" MarginRight=""14"">
                                  <Children>
                                    {playerShield}
                                  </Children>
                                </Widget>
                                <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" VerticalAlignment=""Center"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                                  <Children>
                                    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""30"" Brush=""Popup.Description.Text"" Brush.FontSize=""24"" Brush.FontColor=""#FFE8BFFF"" Brush.TextHorizontalAlignment=""Left"" Text=""@PlayerClanNameText"" />
                                    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""20"" MarginBottom=""8"" Brush=""Popup.Description.Text"" Brush.FontSize=""14"" Brush.FontColor=""#BFAEA0FF"" Brush.TextHorizontalAlignment=""Left"" Text=""@PlayerKingdomNameText"" />
                                    <ListPanel WidthSizePolicy=""CoverChildren"" HeightSizePolicy=""Fixed"" SuggestedHeight=""68"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                                      <Children>
                                        {playerLeaderPortrait}
                                        <ListPanel DataSource=""{{PlayerOtherLords}}"" WidthSizePolicy=""CoverChildren"" HeightSizePolicy=""StretchToParent"" MarginLeft=""8"" IsVisible=""@HasPlayerOtherLords"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                                          <ItemTemplate>
                                            <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""58"" HeightSizePolicy=""StretchToParent"">
                                              <Children>
                                                {miniNoblePortrait}
                                              </Children>
                                            </Widget>
                                          </ItemTemplate>
                                        </ListPanel>
                                      </Children>
                                    </ListPanel>
                                  </Children>
                                </ListPanel>
                              </Children>
                            </ListPanel>

                            <!-- Center Emblem: Diplomatic Stance Badge & Relation Summary -->
                            <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" VerticalAlignment=""Center"" MarginLeft=""12"" MarginRight=""12"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                              <Children>
                                <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""190"" HeightSizePolicy=""Fixed"" SuggestedHeight=""36"" HorizontalAlignment=""Center"" Sprite=""BlankWhiteSquare_9"" Color=""#665238FF"">
                                  <Children>
                                    <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""1"" MarginBottom=""1"" MarginLeft=""1"" MarginRight=""1"" Sprite=""BlankWhiteSquare_9"" Color=""@SelectedStatusBadgeColor"">
                                      <Children>
                                        <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Brush=""Popup.Button.Text"" Brush.FontSize=""18"" Text=""@SelectedStatusBadgeText"" />
                                      </Children>
                                    </Widget>
                                  </Children>
                                </Widget>
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""26"" MarginTop=""10"" Brush=""Popup.Button.Text"" Brush.FontSize=""19"" Text=""@CenterRelationSummaryText"" />
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""22"" MarginTop=""4"" Brush=""Popup.Description.Text"" Brush.FontSize=""14"" Brush.FontColor=""#D6C4A8FF"" Text=""@SelectedStanceReasonText"" />
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""20"" MarginTop=""4"" Brush=""Popup.Description.Text"" Brush.FontSize=""13"" Brush.FontColor=""#9E8E76FF"" Text=""@CenterPactBonusText"" />
                              </Children>
                            </ListPanel>

                            <!-- Right Faction: Target Clan Name, Noble Portraits & Shield -->
                            <ListPanel WidthSizePolicy=""Fixed"" SuggestedWidth=""455"" HeightSizePolicy=""StretchToParent"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                              <Children>
                                <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" VerticalAlignment=""Center"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                                  <Children>
                                    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""30"" Brush=""Popup.Description.Text"" Brush.FontSize=""24"" Brush.FontColor=""#FFE8BFFF"" Brush.TextHorizontalAlignment=""Right"" Text=""@SelectedClanTitle"" />
                                    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""20"" MarginBottom=""8"" Brush=""Popup.Description.Text"" Brush.FontSize=""14"" Brush.FontColor=""#BFAEA0FF"" Brush.TextHorizontalAlignment=""Right"" Text=""@SelectedKingdomAndLeaderText"" />
                                    <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""68"">
                                      <Children>
                                        <ListPanel WidthSizePolicy=""CoverChildren"" HeightSizePolicy=""StretchToParent"" HorizontalAlignment=""Right"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                                          <Children>
                                            <ListPanel DataSource=""{{SelectedOtherLords}}"" WidthSizePolicy=""CoverChildren"" HeightSizePolicy=""StretchToParent"" MarginRight=""6"" IsVisible=""@HasSelectedOtherLords"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                                              <ItemTemplate>
                                                <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""58"" HeightSizePolicy=""StretchToParent"">
                                                  <Children>
                                                    {miniNoblePortrait}
                                                  </Children>
                                                </Widget>
                                              </ItemTemplate>
                                            </ListPanel>
                                            {targetLeaderPortrait}
                                          </Children>
                                        </ListPanel>
                                      </Children>
                                    </Widget>
                                  </Children>
                                </ListPanel>
                                <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""86"" HeightSizePolicy=""StretchToParent"" MarginLeft=""14"">
                                  <Children>
                                    {targetShield}
                                  </Children>
                                </Widget>
                              </Children>
                            </ListPanel>

                          </Children>
                        </ListPanel>
                      </Children>
                    </Widget>

                    <!-- Ornamental Gold Divider -->
                    <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""1"" MarginTop=""10"" MarginBottom=""10"" Sprite=""BlankWhiteSquare_9"" Color=""#635036BB"" />

                    <!-- 2. MIDDLE CENTERPIECE: OPPOSING TUG-OF-WAR STAT COMPARISON BARS (VANILLA KINGDOM DIPLOMACY) -->
                    <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Sprite=""BlankWhiteSquare_9"" Color=""#16120EE6"">
                      <Children>
                        <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" VerticalAlignment=""Center"" MarginLeft=""30"" MarginRight=""30"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                          <Children>

                            <!-- Section Ribbon -->
                            <ListPanel WidthSizePolicy=""CoverChildren"" HeightSizePolicy=""Fixed"" SuggestedHeight=""24"" HorizontalAlignment=""Center"" MarginBottom=""10"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                              <Children>
                                <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""140"" HeightSizePolicy=""Fixed"" SuggestedHeight=""1"" VerticalAlignment=""Center"" MarginRight=""16"" Sprite=""BlankWhiteSquare_9"" Color=""#5E4C33AA"" />
                                <TextWidget WidthSizePolicy=""Fixed"" SuggestedWidth=""240"" HeightSizePolicy=""StretchToParent"" Brush=""Popup.Description.Text"" Brush.FontSize=""15"" Brush.FontColor=""#DEC598FF"" Text=""COMPARING CLAN STRENGTH"" />
                                <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""140"" HeightSizePolicy=""Fixed"" SuggestedHeight=""1"" VerticalAlignment=""Center"" MarginLeft=""16"" Sprite=""BlankWhiteSquare_9"" Color=""#5E4C33AA"" />
                              </Children>
                            </ListPanel>

                            <!-- 6 Opposing Center-Outward Comparison Bars -->
                            <ListPanel DataSource=""{{StatComparisons}}"" WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""CoverChildren"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                              <ItemTemplate>
                                <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""46"" MarginBottom=""5"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                                  <Children>
                                    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""19"" Brush=""Popup.Description.Text"" Brush.FontSize=""15"" Brush.FontColor=""#D8C6A8FF"" Text=""@StatLabelText"" />
                                    <ListPanel WidthSizePolicy=""CoverChildren"" HeightSizePolicy=""Fixed"" SuggestedHeight=""24"" HorizontalAlignment=""Center"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                                      <Children>
                                        <!-- Player Numeric Value -->
                                        <TextWidget WidthSizePolicy=""Fixed"" SuggestedWidth=""115"" HeightSizePolicy=""StretchToParent"" MarginRight=""14"" Brush=""Popup.Button.Text"" Brush.FontSize=""18"" Brush.TextHorizontalAlignment=""Right"" Text=""@PlayerValueText"" />

                                        <!-- Left Bar Trough (Grows from Center Spine outward to the Left) -->
                                        <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""338"" HeightSizePolicy=""Fixed"" SuggestedHeight=""14"" VerticalAlignment=""Center"" Sprite=""BlankWhiteSquare_9"" Color=""#382E22FF"">
                                          <Children>
                                            <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""1"" MarginBottom=""1"" MarginLeft=""1"" Sprite=""BlankWhiteSquare_9"" Color=""#0C0A08FF"">
                                              <Children>
                                                <Widget WidthSizePolicy=""Fixed"" HeightSizePolicy=""StretchToParent"" SuggestedWidth=""@PlayerBarWidth"" HorizontalAlignment=""Right"" MarginTop=""1"" MarginBottom=""1"" Sprite=""BlankWhiteSquare_9"" Color=""@PlayerBarColor"" />
                                              </Children>
                                            </Widget>
                                          </Children>
                                        </Widget>

                                        <!-- Golden Center Spine -->
                                        <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""3"" HeightSizePolicy=""Fixed"" SuggestedHeight=""20"" VerticalAlignment=""Center"" Sprite=""BlankWhiteSquare_9"" Color=""#C8A464FF"" />

                                        <!-- Right Bar Trough (Grows from Center Spine outward to the Right) -->
                                        <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""338"" HeightSizePolicy=""Fixed"" SuggestedHeight=""14"" VerticalAlignment=""Center"" Sprite=""BlankWhiteSquare_9"" Color=""#382E22FF"">
                                          <Children>
                                            <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""1"" MarginBottom=""1"" MarginRight=""1"" Sprite=""BlankWhiteSquare_9"" Color=""#0C0A08FF"">
                                              <Children>
                                                <Widget WidthSizePolicy=""Fixed"" HeightSizePolicy=""StretchToParent"" SuggestedWidth=""@TargetBarWidth"" HorizontalAlignment=""Left"" MarginTop=""1"" MarginBottom=""1"" Sprite=""BlankWhiteSquare_9"" Color=""@TargetBarColor"" />
                                              </Children>
                                            </Widget>
                                          </Children>
                                        </Widget>

                                        <!-- Target Numeric Value -->
                                        <TextWidget WidthSizePolicy=""Fixed"" SuggestedWidth=""115"" HeightSizePolicy=""StretchToParent"" MarginLeft=""14"" Brush=""Popup.Button.Text"" Brush.FontSize=""18"" Brush.TextHorizontalAlignment=""Left"" Text=""@TargetValueText"" />
                                      </Children>
                                    </ListPanel>
                                  </Children>
                                </ListPanel>
                              </ItemTemplate>
                            </ListPanel>

                          </Children>
                        </ListPanel>
                      </Children>
                    </Widget>

                    <!-- Ornamental Gold Divider -->
                    <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""1"" MarginTop=""10"" MarginBottom=""10"" Sprite=""BlankWhiteSquare_9"" Color=""#635036BB"" />

                    <!-- 3. BOTTOM 3-COLUMN DIPLOMATIC PROPOSAL BAR (WAR/PEACE | MARRIAGE | ALLIANCE) -->
                    <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""132"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                      <Children>

                        <!-- Slot 1: War and Peace Proposal -->
                        <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginRight=""10"" Sprite=""BlankWhiteSquare_9"" Color=""#1B1612F5"">
                          <Children>
                            <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""10"" MarginBottom=""10"" MarginLeft=""16"" MarginRight=""16"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                              <Children>
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""22"" Brush=""Popup.Description.Text"" Brush.FontSize=""16"" Brush.FontColor=""#E6C98FFF"" Text=""WAR AND PEACE"" />
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""36"" MarginTop=""2"" MarginBottom=""6"" Brush=""Popup.Description.Text"" Brush.FontSize=""13"" Brush.FontColor=""#C4B59EFF"" Text=""@WarActionStatusText"" />
                                <ButtonWidget DoNotPassEventsToChildren=""true"" WidthSizePolicy=""Fixed"" SuggestedWidth=""250"" HeightSizePolicy=""Fixed"" SuggestedHeight=""44"" HorizontalAlignment=""Center"" Brush=""ButtonBrush1"" Command.Click=""ExecutePrimaryWarAction"" IsEnabled=""@CanExecuteWarAction"">
                                  <Children>
                                    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Brush=""Popup.Button.Text"" Brush.FontSize=""16"" Text=""@WarActionButtonText"" />
                                  </Children>
                                </ButtonWidget>
                              </Children>
                            </ListPanel>
                          </Children>
                        </Widget>

                        <!-- Slot 2: Marriage Alliance Proposal -->
                        <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginRight=""10"" Sprite=""BlankWhiteSquare_9"" Color=""#1B1612F5"">
                          <Children>
                            <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""10"" MarginBottom=""10"" MarginLeft=""16"" MarginRight=""16"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                              <Children>
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""22"" Brush=""Popup.Description.Text"" Brush.FontSize=""16"" Brush.FontColor=""#E6C98FFF"" Text=""MARRIAGE ALLIANCE"" />
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""28"" MarginTop=""2"" MarginBottom=""6"" Brush=""Popup.Description.Text"" Brush.FontSize=""13"" Brush.FontColor=""#C4B59EFF"" Text=""@MarriageCandidateText"" />
                                <ListPanel WidthSizePolicy=""CoverChildren"" HeightSizePolicy=""Fixed"" SuggestedHeight=""46"" HorizontalAlignment=""Center"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                                  <Children>
                                    <ListPanel WidthSizePolicy=""CoverChildren"" HeightSizePolicy=""StretchToParent"" MarginRight=""10"" IsVisible=""@HasMarriageMatch"" StackLayout.LayoutMethod=""HorizontalLeftToRight"">
                                      <Children>
                                        {ourBrideGroomPortrait}
                                        <Widget WidthSizePolicy=""Fixed"" SuggestedWidth=""6"" HeightSizePolicy=""StretchToParent"" />
                                        {theirBrideGroomPortrait}
                                      </Children>
                                    </ListPanel>
                                    <ButtonWidget DoNotPassEventsToChildren=""true"" WidthSizePolicy=""Fixed"" SuggestedWidth=""84"" HeightSizePolicy=""Fixed"" SuggestedHeight=""44"" VerticalAlignment=""Center"" MarginRight=""8"" Brush=""ButtonBrush1"" Command.Click=""ExecuteNextMarriageMatch"" IsEnabled=""@CanCycleMarriageMatch"">
                                      <Children>
                                        <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Brush=""Popup.Button.Text"" Brush.FontSize=""15"" Text=""Next"" />
                                      </Children>
                                    </ButtonWidget>
                                    <ButtonWidget DoNotPassEventsToChildren=""true"" WidthSizePolicy=""Fixed"" SuggestedWidth=""175"" HeightSizePolicy=""Fixed"" SuggestedHeight=""44"" VerticalAlignment=""Center"" Brush=""ButtonBrush1"" Command.Click=""ExecuteArrangeMarriage"" IsEnabled=""@CanExecuteMarriage"">
                                      <Children>
                                        <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Brush=""Popup.Button.Text"" Brush.FontSize=""16"" Text=""@MarriageButtonText"" />
                                      </Children>
                                    </ButtonWidget>
                                  </Children>
                                </ListPanel>
                              </Children>
                            </ListPanel>
                          </Children>
                        </Widget>

                        <!-- Slot 3: Allied Clan Influence Support -->
                        <Widget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Sprite=""BlankWhiteSquare_9"" Color=""#1B1612F5"">
                          <Children>
                            <ListPanel WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" MarginTop=""10"" MarginBottom=""10"" MarginLeft=""16"" MarginRight=""16"" StackLayout.LayoutMethod=""VerticalTopToBottom"">
                              <Children>
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""22"" Brush=""Popup.Description.Text"" Brush.FontSize=""16"" Brush.FontColor=""#E6C98FFF"" Text=""ALLIANCE SUPPORT"" />
                                <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""Fixed"" SuggestedHeight=""36"" MarginTop=""2"" MarginBottom=""6"" Brush=""Popup.Description.Text"" Brush.FontSize=""13"" Brush.FontColor=""#C4B59EFF"" Text=""@InfluenceSupportInfoText"" />
                                <ButtonWidget DoNotPassEventsToChildren=""true"" WidthSizePolicy=""Fixed"" SuggestedWidth=""250"" HeightSizePolicy=""Fixed"" SuggestedHeight=""44"" HorizontalAlignment=""Center"" Brush=""ButtonBrush1"" Command.Click=""ExecuteRequestInfluenceSupport"" IsEnabled=""@CanRequestInfluenceSupport"">
                                  <Children>
                                    <TextWidget WidthSizePolicy=""StretchToParent"" HeightSizePolicy=""StretchToParent"" Brush=""Popup.Button.Text"" Brush.FontSize=""16"" Text=""@InfluenceSupportButtonText"" />
                                  </Children>
                                </ButtonWidget>
                              </Children>
                            </ListPanel>
                          </Children>
                        </Widget>

                      </Children>
                    </ListPanel>

                  </Children>
                </ListPanel>
              </Children>
            </Widget>
          </Children>
        </Widget>

      </Children>
    </ListPanel>
  </Children>
</Widget>";
            }
        }
    }
}