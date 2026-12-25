using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Library;

namespace ClanBloodFeuds
{
    internal static class MapNameplatePatches
    {
        // Relation codes above vanilla's 0 (Neutral), 1 (Ally Green), 2 (Kingdom War Red)
        private const int RelationClanWarOrange = 3;
        private const int RelationClanAllyPurple = 4;

        // GauntletUI hex format (#RRGGBBAA) for floating Party Nameplates
        private static readonly string EnemyPartyOrangeHex = "#FF8C1AFF";
        private static readonly string AllyPartyLightPurpleHex = "#C98BFFFF";

        // 32-bit ARGB (0xAARRGGBBu) for Settlement Nameplate background bars
        private static readonly Color EnemySettlementOrangeBar = Color.FromUint(0xFFE05E00u);
        private static readonly Color AllySettlementLightPurpleBar = Color.FromUint(0xFF9B59E8u);

        private sealed class TintState
        {
            public ClanDiplomaticStance Stance;
        }

        private static readonly ConditionalWeakTable<object, TintState> TintedPartyVms =
            new ConditionalWeakTable<object, TintState>();

        private static readonly ConditionalWeakTable<object, TintState> TintedSettlementVms =
            new ConditionalWeakTable<object, TintState>();

        private static bool _partyVmPatched;
        private static bool _settlementVmPatched;
        private static bool _settlementWidgetPatched;

        private static Func<object, MobileParty> _getPartyFromVm;
        private static Func<object, string> _getPartyFactionColor;
        private static Action<object, string> _setPartyFactionColor;
        private static MethodInfo _partyRefreshBindingMethod;

        private static Func<object, Settlement> _getSettlementFromVm;
        private static Func<object, int> _getSettlementRelation;
        private static Action<object, int> _setSettlementRelation;
        private static Action<object, string> _setSettlementFactionColor;
        private static MethodInfo _settlementRefreshRelationMethod;

        private static FieldInfo _currentNameplateField;

        [ThreadStatic]
        private static bool _isRestoringVanillaState;

        public static void TryInstall(Harmony harmony, Action<MethodBase, MethodInfo> registerTrackedPostfix)
        {
            if (harmony == null || registerTrackedPostfix == null)
                return;

            try
            {
                if (!_partyVmPatched)
                    _partyVmPatched = TryPatchPartyNameplateVm(registerTrackedPostfix);

                if (!_settlementVmPatched)
                    _settlementVmPatched = TryPatchSettlementNameplateVm(registerTrackedPostfix);

                if (!_settlementWidgetPatched)
                    _settlementWidgetPatched = TryPatchSettlementNameplateWidget(registerTrackedPostfix);
            }
            catch
            {
            }
        }

        public static void ResetState()
        {
            _partyVmPatched = false;
            _settlementVmPatched = false;
            _settlementWidgetPatched = false;
        }

        private static Type FindTypeInLoadedAssemblies(string fullName)
        {
            Type found = AccessTools.TypeByName(fullName);
            if (found != null)
                return found;

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                try
                {
                    found = assemblies[i].GetType(fullName, throwOnError: false);
                    if (found != null)
                        return found;
                }
                catch
                {
                }
            }

            return null;
        }

        private static bool TryPatchPartyNameplateVm(Action<MethodBase, MethodInfo> registerPostfix)
        {
            Type partyVmType = FindTypeInLoadedAssemblies("SandBox.ViewModelCollection.Nameplate.PartyNameplateVM");
            if (partyVmType == null)
                return false;

            PropertyInfo partyProp = AccessTools.Property(partyVmType, "Party");
            FieldInfo partyField = AccessTools.Field(partyVmType, "_party");
            if (partyProp?.GetGetMethod(true) != null)
            {
                MethodInfo getter = partyProp.GetGetMethod(true);
                _getPartyFromVm = vm => getter.Invoke(vm, null) as MobileParty;
            }
            else if (partyField != null)
            {
                _getPartyFromVm = vm => partyField.GetValue(vm) as MobileParty;
            }

            PropertyInfo colorProp = AccessTools.Property(partyVmType, "FactionColor");
            if (colorProp?.GetGetMethod(true) != null && colorProp.GetSetMethod(true) != null)
            {
                MethodInfo cGet = colorProp.GetGetMethod(true);
                MethodInfo cSet = colorProp.GetSetMethod(true);
                _getPartyFactionColor = vm => cGet.Invoke(vm, null) as string;
                _setPartyFactionColor = (vm, hex) => cSet.Invoke(vm, new object[] { hex });
            }

            if (_getPartyFromVm == null || _setPartyFactionColor == null)
                return false;

            _partyRefreshBindingMethod = AccessTools.Method(partyVmType, "RefreshBinding");
            MethodInfo refreshDynamic = AccessTools.Method(partyVmType, "RefreshDynamicProperties");
            MethodInfo postfix = AccessTools.Method(typeof(MapNameplatePatches), nameof(PartyNameplatePostfix));

            bool any = false;
            if (_partyRefreshBindingMethod != null)
            {
                registerPostfix(_partyRefreshBindingMethod, postfix);
                any = true;
            }
            if (refreshDynamic != null)
            {
                registerPostfix(refreshDynamic, postfix);
                any = true;
            }

            return any;
        }

        private static bool TryPatchSettlementNameplateVm(Action<MethodBase, MethodInfo> registerPostfix)
        {
            Type settlementVmType = FindTypeInLoadedAssemblies("SandBox.ViewModelCollection.Nameplate.SettlementNameplateVM");
            if (settlementVmType == null)
                return false;

            PropertyInfo settlementProp = AccessTools.Property(settlementVmType, "Settlement");
            FieldInfo settlementField = AccessTools.Field(settlementVmType, "_settlement");
            if (settlementProp?.GetGetMethod(true) != null)
            {
                MethodInfo getter = settlementProp.GetGetMethod(true);
                _getSettlementFromVm = vm => getter.Invoke(vm, null) as Settlement;
            }
            else if (settlementField != null)
            {
                _getSettlementFromVm = vm => settlementField.GetValue(vm) as Settlement;
            }

            PropertyInfo relationProp = AccessTools.Property(settlementVmType, "Relation");
            if (relationProp?.GetGetMethod(true) != null && relationProp.GetSetMethod(true) != null)
            {
                MethodInfo rGet = relationProp.GetGetMethod(true);
                MethodInfo rSet = relationProp.GetSetMethod(true);
                _getSettlementRelation = vm => (int)rGet.Invoke(vm, null);
                _setSettlementRelation = (vm, rel) => rSet.Invoke(vm, new object[] { rel });
            }

            PropertyInfo factionColorProp = AccessTools.Property(settlementVmType, "FactionColor");
            if (factionColorProp?.GetSetMethod(true) != null)
            {
                MethodInfo fcSet = factionColorProp.GetSetMethod(true);
                _setSettlementFactionColor = (vm, hex) => fcSet.Invoke(vm, new object[] { hex });
            }

            if (_getSettlementFromVm == null || _setSettlementRelation == null)
                return false;

            _settlementRefreshRelationMethod = AccessTools.Method(settlementVmType, "RefreshRelationStatus");
            MethodInfo refreshDynamic = AccessTools.Method(settlementVmType, "RefreshDynamicProperties");
            MethodInfo postfix = AccessTools.Method(typeof(MapNameplatePatches), nameof(SettlementNameplateVmPostfix));

            bool any = false;
            if (_settlementRefreshRelationMethod != null)
            {
                registerPostfix(_settlementRefreshRelationMethod, postfix);
                any = true;
            }
            if (refreshDynamic != null)
            {
                registerPostfix(refreshDynamic, postfix);
                any = true;
            }

            return any;
        }

        private static bool TryPatchSettlementNameplateWidget(Action<MethodBase, MethodInfo> registerPostfix)
        {
            Type widgetType = FindTypeInLoadedAssemblies("TaleWorlds.MountAndBlade.GauntletUI.Widgets.Nameplate.SettlementNameplateWidget");
            if (widgetType == null)
                return false;

            _currentNameplateField = AccessTools.Field(widgetType, "_currentNameplate");
            if (_currentNameplateField == null)
            {
                List<FieldInfo> fields = AccessTools.GetDeclaredFields(widgetType);
                for (int i = 0; i < fields.Count; i++)
                {
                    if (typeof(Widget).IsAssignableFrom(fields[i].FieldType) &&
                        fields[i].Name.IndexOf("currentNameplate", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _currentNameplateField = fields[i];
                        break;
                    }
                }
            }

            MethodInfo setRelType = AccessTools.Method(widgetType, "SetNameplateRelationType", new[] { typeof(int) });
            if (setRelType == null || _currentNameplateField == null)
                return false;

            MethodInfo postfix = AccessTools.Method(typeof(MapNameplatePatches), nameof(SettlementWidgetRelationTypePostfix));
            registerPostfix(setRelType, postfix);
            return true;
        }

        public static void PartyNameplatePostfix(object __instance)
        {
            if (_isRestoringVanillaState || __instance == null || Campaign.Current == null || Clan.PlayerClan == null)
                return;

            try
            {
                var settings = ClanFeudSettings.Get();
                MobileParty party = _getPartyFromVm(__instance);
                if (party == null || party == MobileParty.MainParty)
                    return;

                Clan ownerClan = (settings.EnableMod && settings.EnableMapClanColors)
                    ? FeudManager.GetOwningClan(party)
                    : null;

                ClanDiplomaticStance stance = (ownerClan != null && ownerClan != Clan.PlayerClan)
                    ? FeudManager.GetStance(Clan.PlayerClan, ownerClan)
                    : ClanDiplomaticStance.Neutral;

                if (stance == ClanDiplomaticStance.Enemy)
                {
                    if (_getPartyFactionColor(__instance) != EnemyPartyOrangeHex)
                    {
                        _setPartyFactionColor(__instance, EnemyPartyOrangeHex);
                    }
                    RecordTint(TintedPartyVms, __instance, ClanDiplomaticStance.Enemy);
                }
                else if (stance == ClanDiplomaticStance.Ally)
                {
                    if (_getPartyFactionColor(__instance) != AllyPartyLightPurpleHex)
                    {
                        _setPartyFactionColor(__instance, AllyPartyLightPurpleHex);
                    }
                    RecordTint(TintedPartyVms, __instance, ClanDiplomaticStance.Ally);
                }
                else if (TintedPartyVms.TryGetValue(__instance, out _))
                {
                    TintedPartyVms.Remove(__instance);
                    if (_partyRefreshBindingMethod != null)
                    {
                        _isRestoringVanillaState = true;
                        try
                        {
                            _partyRefreshBindingMethod.Invoke(__instance, null);
                        }
                        finally
                        {
                            _isRestoringVanillaState = false;
                        }
                    }
                }
            }
            catch
            {
            }
        }

        public static void SettlementNameplateVmPostfix(object __instance)
        {
            if (_isRestoringVanillaState || __instance == null || Campaign.Current == null || Clan.PlayerClan == null)
                return;

            try
            {
                var settings = ClanFeudSettings.Get();
                Settlement settlement = _getSettlementFromVm(__instance);
                Clan ownerClan = (settings.EnableMod && settings.EnableMapClanColors)
                    ? settlement?.OwnerClan
                    : null;

                ClanDiplomaticStance stance = (ownerClan != null && ownerClan != Clan.PlayerClan)
                    ? FeudManager.GetStance(Clan.PlayerClan, ownerClan)
                    : ClanDiplomaticStance.Neutral;

                if (stance == ClanDiplomaticStance.Enemy)
                {
                    if (_getSettlementRelation(__instance) != RelationClanWarOrange)
                    {
                        _setSettlementRelation(__instance, RelationClanWarOrange);
                    }
                    _setSettlementFactionColor?.Invoke(__instance, EnemyPartyOrangeHex);
                    RecordTint(TintedSettlementVms, __instance, ClanDiplomaticStance.Enemy);
                }
                else if (stance == ClanDiplomaticStance.Ally)
                {
                    if (_getSettlementRelation(__instance) != RelationClanAllyPurple)
                    {
                        _setSettlementRelation(__instance, RelationClanAllyPurple);
                    }
                    _setSettlementFactionColor?.Invoke(__instance, AllyPartyLightPurpleHex);
                    RecordTint(TintedSettlementVms, __instance, ClanDiplomaticStance.Ally);
                }
                else
                {
                    bool hadTint = TintedSettlementVms.TryGetValue(__instance, out _);
                    int currentRel = _getSettlementRelation(__instance);
                    if (hadTint || currentRel == RelationClanWarOrange || currentRel == RelationClanAllyPurple)
                    {
                        TintedSettlementVms.Remove(__instance);
                        if (_settlementRefreshRelationMethod != null)
                        {
                            _isRestoringVanillaState = true;
                            try
                            {
                                _settlementRefreshRelationMethod.Invoke(__instance, null);
                            }
                            finally
                            {
                                _isRestoringVanillaState = false;
                            }
                        }
                        else
                        {
                            _setSettlementRelation(__instance, 0);
                        }
                    }
                }
            }
            catch
            {
            }
        }

        public static void SettlementWidgetRelationTypePostfix(object __instance, int type)
        {
            if (__instance == null || _currentNameplateField == null)
                return;

            if (type != RelationClanWarOrange && type != RelationClanAllyPurple)
                return;

            try
            {
                if (_currentNameplateField.GetValue(__instance) is Widget currentPlate)
                {
                    currentPlate.Color = type == RelationClanWarOrange
                        ? EnemySettlementOrangeBar
                        : AllySettlementLightPurpleBar;
                }
            }
            catch
            {
            }
        }

        private static void RecordTint(ConditionalWeakTable<object, TintState> table, object key, ClanDiplomaticStance stance)
        {
            if (table.TryGetValue(key, out TintState existing))
            {
                existing.Stance = stance;
            }
            else
            {
                table.Add(key, new TintState { Stance = stance });
            }
        }
    }
}