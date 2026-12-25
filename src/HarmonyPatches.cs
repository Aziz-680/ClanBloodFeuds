using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using ClanBloodFeuds.UI;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.ClanManagement;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace ClanBloodFeuds
{
    internal sealed class FeudActionScope : IDisposable
    {
        private static int _depth;
        private static long _pendingBattleExpiresTicks;

        public static bool IsActive => _depth > 0;

        public static bool HasPendingPlayerFeudBattle =>
            _pendingBattleExpiresTicks > 0 && Stopwatch.GetTimestamp() <= _pendingBattleExpiresTicks;

        public static void ArmPendingPlayerFeudBattle()
        {
            _pendingBattleExpiresTicks = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * 3L);
        }

        public static void ClearPendingPlayerFeudBattle()
        {
            _pendingBattleExpiresTicks = 0;
        }

        public static FeudActionScope Enter()
        {
            _depth++;
            return new FeudActionScope();
        }

        public static void ExitOne()
        {
            if (_depth > 0)
                _depth--;
        }

        public static void ResetAll()
        {
            _depth = 0;
            _pendingBattleExpiresTicks = 0;
        }

        public void Dispose()
        {
            ExitOne();
        }
    }

    // Scopes virtual war-stance checks strictly to active Feud battle ticks (MapEvent.Update, StartBattleAction, HandleEncounterForMobileParty)
    // so AI and auto-resolved feud battles fight to completion while Kingdoms remain officially at peace everywhere else.
    internal sealed class FeudBattleWarScope : IDisposable
    {
        private struct FactionPair
        {
            public IFaction FactionA;
            public IFaction FactionB;
            public Clan ClanA;
            public Clan ClanB;
        }

        [ThreadStatic]
        private static List<FactionPair> _stack;

        [ThreadStatic]
        private static int _pauseDepth;

        public static bool IsActive => _pauseDepth == 0 && _stack != null && _stack.Count > 0;

        public static bool HasAnyContextEvenIfPaused => _stack != null && _stack.Count > 0;

        public static FeudBattleWarScope Enter(IFaction factionA, IFaction factionB, Clan clanA = null, Clan clanB = null)
        {
            Push(factionA, factionB, clanA, clanB);
            return new FeudBattleWarScope();
        }

        public static void Push(IFaction factionA, IFaction factionB, Clan clanA = null, Clan clanB = null)
        {
            _stack ??= new List<FactionPair>(4);
            _stack.Add(new FactionPair
            {
                FactionA = factionA,
                FactionB = factionB,
                ClanA = clanA,
                ClanB = clanB
            });
            FeudActionScope.Enter();
        }

        public static void Pop()
        {
            if (_stack != null && _stack.Count > 0)
            {
                _stack.RemoveAt(_stack.Count - 1);
            }
            FeudActionScope.ExitOne();
        }

        public static void Pause()
        {
            _pauseDepth++;
        }

        public static void Resume()
        {
            if (_pauseDepth > 0)
                _pauseDepth--;
        }

        public static bool TryGetTopClans(out Clan clanA, out Clan clanB)
        {
            clanA = null;
            clanB = null;
            if (_stack == null || _stack.Count == 0)
                return false;

            FactionPair top = _stack[_stack.Count - 1];
            clanA = top.ClanA;
            clanB = top.ClanB;
            return clanA != null && clanB != null;
        }

        public static bool IsWarActiveFor(IFaction f1, IFaction f2)
        {
            if (!IsActive || f1 == null || f2 == null || ReferenceEquals(f1, f2))
                return false;

            for (int i = _stack.Count - 1; i >= 0; i--)
            {
                FactionPair p = _stack[i];
                if ((ReferenceEquals(p.FactionA, f1) && ReferenceEquals(p.FactionB, f2)) ||
                    (ReferenceEquals(p.FactionA, f2) && ReferenceEquals(p.FactionB, f1)))
                {
                    return true;
                }
            }

            return false;
        }

        public static void ResetAll()
        {
            _stack?.Clear();
            _pauseDepth = 0;
        }

        public void Dispose()
        {
            Pop();
        }
    }

    internal static class HarmonyPatches
    {
        private static Harmony _harmony;
        private static bool _installed;
        private static readonly List<KeyValuePair<MethodBase, MethodInfo>> AppliedPatches =
            new List<KeyValuePair<MethodBase, MethodInfo>>();

        private static Func<object, IFaction> _stanceFaction1Getter;
        private static Func<object, IFaction> _stanceFaction2Getter;
        private static FieldInfo _mapEventDiplomaticallyFinishedField;
        private static MethodInfo _mapEventDiplomaticallyFinishedSetter;

        public static void Install()
        {
            if (_harmony == null)
            {
                _harmony = new Harmony("com.clanbloodfeuds.patches");
            }

            if (!_installed)
            {
                // 1. Suppress Kingdom-level war declarations strictly during Clan War actions
                MethodInfo declareWarPrefix = AccessTools.Method(typeof(HarmonyPatches), nameof(DeclareWarPrefix));
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(DeclareWarAction)))
                {
                    if (method.Name.StartsWith("Apply", StringComparison.Ordinal) && !method.IsAbstract && method.GetMethodBody() != null)
                    {
                        AddPatch(method, prefix: declareWarPrefix);
                    }
                }

                // 2. Suppress peacetime Kingdom war side-effects on BeHostileAction between feuding clans
                Type hostileActionType = AccessTools.TypeByName("TaleWorlds.CampaignSystem.Actions.BeHostileAction");
                if (hostileActionType != null)
                {
                    MethodInfo hostilePrefix = AccessTools.Method(typeof(HarmonyPatches), nameof(BeHostileActionPrefix));
                    foreach (MethodInfo method in AccessTools.GetDeclaredMethods(hostileActionType))
                    {
                        if (method.Name.StartsWith("Apply", StringComparison.Ordinal) && !method.IsAbstract && method.GetMethodBody() != null)
                        {
                            AddPatch(method, prefix: hostilePrefix);
                        }
                    }
                }

                // 3. Suppress Kingdom Criminal Rating when conducting wartime hostile actions against an Enemy Clan
                Type crimeActionType = AccessTools.TypeByName("TaleWorlds.CampaignSystem.Actions.ChangeCrimeRatingAction");
                if (crimeActionType != null)
                {
                    MethodInfo crimePrefix = AccessTools.Method(typeof(HarmonyPatches), nameof(ChangeCrimeRatingPrefix));
                    foreach (MethodInfo method in AccessTools.GetDeclaredMethods(crimeActionType))
                    {
                        if (method.Name.StartsWith("Apply", StringComparison.Ordinal) && !method.IsAbstract && method.GetMethodBody() != null)
                        {
                            AddPatch(method, prefix: crimePrefix);
                        }
                    }
                }

                // 4. Enable vanilla Village "Take a hostile action" (Raid, Force Recruits, Force Supplies) during Clan Wars
                PatchVillageHostileActions();

                // 5. Scoped War Stance & MapEvent / EncounterManager hooks so AI-vs-AI feud battles fight to completion in peacetime
                PatchFeudCombatSimulationPipeline();

                // 6. Re-entrant safe scope around PlayerEncounter.StartBattle & Update for player feud battles / auto-resolve
                MethodInfo startBattle = AccessTools.DeclaredMethod(typeof(PlayerEncounter), nameof(PlayerEncounter.StartBattle));
                if (startBattle != null)
                {
                    AddPatch(
                        startBattle,
                        prefix: AccessTools.Method(typeof(HarmonyPatches), nameof(StartBattlePrefix)),
                        finalizer: AccessTools.Method(typeof(HarmonyPatches), nameof(StartBattleFinalizer)));
                }

                MethodInfo playerEncUpdate = AccessTools.DeclaredMethod(typeof(PlayerEncounter), "Update");
                if (playerEncUpdate != null && !playerEncUpdate.IsAbstract && playerEncUpdate.GetMethodBody() != null)
                {
                    AddPatch(
                        playerEncUpdate,
                        prefix: AccessTools.Method(typeof(HarmonyPatches), nameof(PlayerEncounterUpdatePrefix)),
                        finalizer: AccessTools.Method(typeof(HarmonyPatches), nameof(PlayerEncounterUpdateFinalizer)));
                }

                // 7. Observe TakePrisonerAction.ApplyInternal at Priority.First
                MethodInfo takePrisonerPrefix = AccessTools.Method(typeof(HarmonyPatches), nameof(TakePrisonerPrefix));
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(TakePrisonerAction)))
                {
                    if (method.Name == "ApplyInternal" && !method.IsAbstract && method.GetMethodBody() != null)
                    {
                        AddPatch(method, prefix: takePrisonerPrefix, priority: Priority.First);
                    }
                }

                // 8. Allow nearby same-clan or allied/feuding clan parties to join player feud battles
                MethodInfo findJoiners = AccessTools.DeclaredMethod(
                    typeof(PlayerEncounter),
                    nameof(PlayerEncounter.FindAllNpcPartiesWhoWillJoinEvent));
                if (findJoiners != null)
                {
                    AddPatch(
                        findJoiners,
                        postfix: AccessTools.Method(typeof(HarmonyPatches), nameof(FindNpcPartiesToJoinPostfix)));
                }

                // 9. Deselect Clan Diplomacy tab via ViewModel whenever a vanilla or modded Clan tab is selected
                MethodInfo setCategory = AccessTools.DeclaredMethod(typeof(ClanManagementVM), "SetSelectedCategory");
                if (setCategory != null)
                {
                    AddPatch(
                        setCategory,
                        postfix: AccessTools.Method(typeof(HarmonyPatches), nameof(SetSelectedCategoryPostfix)));
                }

                MethodInfo externalTabPostfix = AccessTools.Method(typeof(HarmonyPatches), nameof(ExternalClanTabSelectedPostfix));
                MethodInfo prevCategory = AccessTools.DeclaredMethod(typeof(ClanManagementVM), "SelectPreviousCategory");
                if (prevCategory != null)
                    AddPatch(prevCategory, postfix: externalTabPostfix);

                MethodInfo nextCategory = AccessTools.DeclaredMethod(typeof(ClanManagementVM), "SelectNextCategory");
                if (nextCategory != null)
                    AddPatch(nextCategory, postfix: externalTabPostfix);

                try
                {
                    Type retinuesClanScreen = AccessTools.TypeByName("Retinues.GUI.Editor.ClanScreen");
                    MethodInfo selectTroops = retinuesClanScreen != null
                        ? AccessTools.Method(retinuesClanScreen, "ExecuteSelectTroops")
                        : null;
                    if (selectTroops != null)
                        AddPatch(selectTroops, postfix: externalTabPostfix);
                }
                catch
                {
                }

                _installed = true;
            }

            // 10. Install Map Nameplate patches (Orange Enemy Clans & Light Purple Allied Clans)
            MapNameplatePatches.TryInstall(_harmony, (orig, post) => AddPatch(orig, postfix: post));
        }

        private static void PatchFeudCombatSimulationPipeline()
        {
            // A. FactionManager war / neutral / allied queries (only active when FeudBattleWarScope.IsActive is true!)
            MethodInfo isAtWarMethod = AccessTools.DeclaredMethod(
                typeof(FactionManager),
                nameof(FactionManager.IsAtWarAgainstFaction),
                new[] { typeof(IFaction), typeof(IFaction) });
            if (isAtWarMethod != null && isAtWarMethod.ReturnType == typeof(bool))
            {
                AddPatch(isAtWarMethod, postfix: AccessTools.Method(typeof(HarmonyPatches), nameof(IsAtWarAgainstFactionPostfix)));
            }

            MethodInfo notNeutralPostfix = AccessTools.Method(typeof(HarmonyPatches), nameof(NotNeutralOrAlliedDuringFeudBattlePostfix));
            foreach (string methodName in new[] { "IsNeutralWithFaction", "IsAlliedWithFaction" })
            {
                MethodInfo m = AccessTools.DeclaredMethod(typeof(FactionManager), methodName, new[] { typeof(IFaction), typeof(IFaction) });
                if (m != null && m.ReturnType == typeof(bool))
                {
                    AddPatch(m, postfix: notNeutralPostfix);
                }
            }

            // B. Direct Kingdom.IsAtWarWith / Clan.IsAtWarWith implementations
            MethodInfo instAtWarPostfix = AccessTools.Method(typeof(HarmonyPatches), nameof(InstanceIsAtWarWithPostfix));
            foreach (Type factionType in new[] { typeof(Kingdom), typeof(Clan) })
            {
                MethodInfo m = AccessTools.DeclaredMethod(factionType, "IsAtWarWith", new[] { typeof(IFaction) });
                if (m != null && m.ReturnType == typeof(bool) && !m.IsAbstract && m.GetMethodBody() != null)
                {
                    AddPatch(m, postfix: instAtWarPostfix);
                }
            }

            // C. StanceLink.IsAtWar / StanceLink.IsNeutral via reflection (safe regardless of internal/public visibility)
            try
            {
                Type stanceLinkType = AccessTools.TypeByName("TaleWorlds.CampaignSystem.StanceLink");
                if (stanceLinkType != null && !stanceLinkType.IsValueType)
                {
                    PropertyInfo f1Prop = AccessTools.Property(stanceLinkType, "Faction1");
                    PropertyInfo f2Prop = AccessTools.Property(stanceLinkType, "Faction2");
                    if (f1Prop?.GetGetMethod(true) != null && f2Prop?.GetGetMethod(true) != null)
                    {
                        MethodInfo g1 = f1Prop.GetGetMethod(true);
                        MethodInfo g2 = f2Prop.GetGetMethod(true);
                        _stanceFaction1Getter = obj => g1.Invoke(obj, null) as IFaction;
                        _stanceFaction2Getter = obj => g2.Invoke(obj, null) as IFaction;

                        MethodInfo stanceWarGetter = AccessTools.PropertyGetter(stanceLinkType, "IsAtWar");
                        if (stanceWarGetter != null && stanceWarGetter.ReturnType == typeof(bool))
                        {
                            AddPatch(stanceWarGetter, postfix: AccessTools.Method(typeof(HarmonyPatches), nameof(StanceLinkIsAtWarPostfix)));
                        }

                        MethodInfo stanceNeutralGetter = AccessTools.PropertyGetter(stanceLinkType, "IsNeutral");
                        if (stanceNeutralGetter != null && stanceNeutralGetter.ReturnType == typeof(bool))
                        {
                            AddPatch(stanceNeutralGetter, postfix: AccessTools.Method(typeof(HarmonyPatches), nameof(StanceLinkIsNeutralPostfix)));
                        }
                    }
                }
            }
            catch
            {
            }

            // D. MapEvent simulation & update lifecycle hooks
            _mapEventDiplomaticallyFinishedField = AccessTools.Field(typeof(MapEvent), "_diplomaticallyFinished");
            _mapEventDiplomaticallyFinishedSetter = AccessTools.PropertySetter(typeof(MapEvent), "DiplomaticallyFinished");

            MethodInfo mapEventPrefix = AccessTools.Method(typeof(HarmonyPatches), nameof(MapEventLifecyclePrefix));
            MethodInfo mapEventFinalizer = AccessTools.Method(typeof(HarmonyPatches), nameof(MapEventLifecycleFinalizer));
            foreach (string meMethodName in new[] { "Update", "SimulateBattleSetup", "SimulateBattleSessionForMapEvent", "CalculateBattleResults", "FinishBattle" })
            {
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(MapEvent)))
                {
                    if (m.Name == meMethodName && !m.IsStatic && !m.IsAbstract && m.GetMethodBody() != null)
                    {
                        AddPatch(m, prefix: mapEventPrefix, finalizer: mapEventFinalizer);
                    }
                }
            }

            // E. StartBattleAction hooks (ensures proper party setup and war context during AI battle initiation)
            Type startBattleActionType = AccessTools.TypeByName("TaleWorlds.CampaignSystem.Actions.StartBattleAction");
            if (startBattleActionType != null)
            {
                MethodInfo sbaPrefix = AccessTools.Method(typeof(HarmonyPatches), nameof(StartBattleActionPrefix));
                MethodInfo sbaFinalizer = AccessTools.Method(typeof(HarmonyPatches), nameof(StartBattleActionFinalizer));
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(startBattleActionType))
                {
                    if (m.Name.StartsWith("Apply", StringComparison.Ordinal) && m.IsStatic && !m.IsAbstract && m.GetMethodBody() != null)
                    {
                        AddPatch(m, prefix: sbaPrefix, finalizer: sbaFinalizer);
                    }
                }
            }

            // F. EncounterManager.HandleEncounterForMobileParty & bystander-filtering joiner scan
            MethodInfo encPrefix = AccessTools.Method(typeof(HarmonyPatches), nameof(HandleEncounterForMobilePartyPrefix));
            MethodInfo encFinalizer = AccessTools.Method(typeof(HarmonyPatches), nameof(HandleEncounterForMobilePartyFinalizer));
            MethodInfo joinPausePrefix = AccessTools.Method(typeof(HarmonyPatches), nameof(EncounterFindJoinersPrefix));
            MethodInfo joinFilterPostfix = AccessTools.Method(typeof(HarmonyPatches), nameof(EncounterFindJoinersPostfix));
            MethodInfo joinResumeFinalizer = AccessTools.Method(typeof(HarmonyPatches), nameof(EncounterFindJoinersFinalizer));

            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(EncounterManager)))
            {
                if (m.IsAbstract || m.GetMethodBody() == null)
                    continue;

                if (m.Name == "HandleEncounterForMobileParty")
                {
                    AddPatch(m, prefix: encPrefix, finalizer: encFinalizer);
                }
                else if (m.Name.IndexOf("PartiesWhoWillJoinEvent", StringComparison.Ordinal) >= 0)
                {
                    AddPatch(m, prefix: joinPausePrefix, postfix: joinFilterPostfix, finalizer: joinResumeFinalizer);
                }
            }
        }

        private static void PatchVillageHostileActions()
        {
            Type villageHostileType = AccessTools.TypeByName("TaleWorlds.CampaignSystem.CampaignBehaviors.VillageHostileActionCampaignBehavior");
            if (villageHostileType == null)
                return;

            MethodInfo condPostfix = AccessTools.Method(typeof(HarmonyPatches), nameof(VillageHostileConditionPostfix));
            MethodInfo consPrefix = AccessTools.Method(typeof(HarmonyPatches), nameof(VillageHostileConsequencePrefix));
            MethodInfo consFinalizer = AccessTools.Method(typeof(HarmonyPatches), nameof(VillageHostileConsequenceFinalizer));
            MethodInfo considerWarPrefix = AccessTools.Method(typeof(HarmonyPatches), nameof(VillageConsiderWarPrefix));

            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(villageHostileType))
            {
                if (method.IsAbstract || method.GetMethodBody() == null)
                    continue;

                ParameterInfo[] ps = method.GetParameters();

                if (method.Name.IndexOf("ConsiderWar", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    AddPatch(method, prefix: considerWarPrefix);
                    continue;
                }

                if (ps.Length == 1 && ps[0].ParameterType == typeof(MenuCallbackArgs))
                {
                    if (method.ReturnType == typeof(bool) &&
                        method.Name.IndexOf("leave", StringComparison.OrdinalIgnoreCase) < 0 &&
                        method.Name.IndexOf("back", StringComparison.OrdinalIgnoreCase) < 0 &&
                        method.Name.IndexOf("wait", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        AddPatch(method, postfix: condPostfix);
                    }
                    else if (method.ReturnType == typeof(void) &&
                             method.Name.IndexOf("consequence", StringComparison.OrdinalIgnoreCase) >= 0 &&
                             method.Name.IndexOf("leave", StringComparison.OrdinalIgnoreCase) < 0 &&
                             method.Name.IndexOf("back", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        AddPatch(method, prefix: consPrefix, finalizer: consFinalizer);
                    }
                }
            }
        }

        private static void AddPatch(
            MethodBase original,
            MethodInfo prefix = null,
            MethodInfo postfix = null,
            MethodInfo finalizer = null,
            int priority = Priority.Normal)
        {
            if (original == null || _harmony == null)
                return;

            HarmonyMethod hmPrefix = prefix != null ? new HarmonyMethod(prefix) { priority = priority } : null;
            HarmonyMethod hmPostfix = postfix != null ? new HarmonyMethod(postfix) { priority = priority } : null;
            HarmonyMethod hmFinalizer = finalizer != null ? new HarmonyMethod(finalizer) { priority = priority } : null;

            _harmony.Patch(original, prefix: hmPrefix, postfix: hmPostfix, finalizer: hmFinalizer);

            if (prefix != null) AppliedPatches.Add(new KeyValuePair<MethodBase, MethodInfo>(original, prefix));
            if (postfix != null) AppliedPatches.Add(new KeyValuePair<MethodBase, MethodInfo>(original, postfix));
            if (finalizer != null) AppliedPatches.Add(new KeyValuePair<MethodBase, MethodInfo>(original, finalizer));
        }

        public static void Uninstall()
        {
            FeudBattleWarScope.ResetAll();
            FeudActionScope.ResetAll();
            MapNameplatePatches.ResetState();

            if (!_installed || _harmony == null)
                return;

            for (int i = AppliedPatches.Count - 1; i >= 0; i--)
            {
                try
                {
                    var pair = AppliedPatches[i];
                    _harmony.Unpatch(pair.Key, pair.Value);
                }
                catch
                {
                }
            }

            AppliedPatches.Clear();
            _installed = false;
        }

        public static void SetSelectedCategoryPostfix(ClanManagementVM __instance)
        {
            ClanManagementVMMixin.NotifyVanillaTabSelected(__instance);
        }

        public static void ExternalClanTabSelectedPostfix()
        {
            ClanManagementVMMixin.NotifyVanillaTabSelected(null);
        }

        // ========================= SCOPED FEUD COMBAT SIMULATION HOOKS =========================

        public static bool IsRealKingdomWar(IFaction f1, IFaction f2)
        {
            if (f1 == null || f2 == null || ReferenceEquals(f1, f2))
                return false;

            FeudBattleWarScope.Pause();
            try
            {
                return FactionManager.IsAtWarAgainstFaction(f1, f2);
            }
            finally
            {
                FeudBattleWarScope.Resume();
            }
        }

        internal static bool IsPeacetimeFeudMapEvent(
            MapEvent mapEvent,
            out IFaction attFaction,
            out IFaction defFaction,
            out Clan attClan,
            out Clan defClan)
        {
            attFaction = null;
            defFaction = null;
            attClan = null;
            defClan = null;

            if (mapEvent == null || Campaign.Current == null || !ClanFeudSettings.Get().EnableMod)
                return false;

            PartyBase attLeader = mapEvent.AttackerSide?.LeaderParty;
            PartyBase defLeader = mapEvent.DefenderSide?.LeaderParty;
            if (attLeader == null || defLeader == null)
                return false;

            // Never apply clan-feud overrides to town or castle fortification sieges
            if ((attLeader.IsSettlement && attLeader.Settlement != null && attLeader.Settlement.IsFortification) ||
                (defLeader.IsSettlement && defLeader.Settlement != null && defLeader.Settlement.IsFortification))
            {
                return false;
            }

            if (attLeader.MobileParty?.SiegeEvent != null || defLeader.MobileParty?.SiegeEvent != null)
                return false;

            attClan = FeudManager.GetOwningClan(attLeader);
            defClan = FeudManager.GetOwningClan(defLeader);
            if (attClan == null || defClan == null || !FeudManager.AreClansFeuding(attClan, defClan))
                return false;

            attFaction = attLeader.MapFaction;
            defFaction = defLeader.MapFaction;
            if (attFaction == null || defFaction == null || ReferenceEquals(attFaction, defFaction))
                return false;

            return !IsRealKingdomWar(attFaction, defFaction);
        }

        private static void ClearPrematureDiplomaticFinish(MapEvent mapEvent)
        {
            try
            {
                if (_mapEventDiplomaticallyFinishedField != null &&
                    _mapEventDiplomaticallyFinishedField.FieldType == typeof(bool) &&
                    (bool)_mapEventDiplomaticallyFinishedField.GetValue(mapEvent))
                {
                    _mapEventDiplomaticallyFinishedField.SetValue(mapEvent, false);
                }
                else if (_mapEventDiplomaticallyFinishedSetter != null)
                {
                    _mapEventDiplomaticallyFinishedSetter.Invoke(mapEvent, new object[] { false });
                }
            }
            catch
            {
            }
        }

        public static void IsAtWarAgainstFactionPostfix(IFaction __0, IFaction __1, ref bool __result)
        {
            if (!__result && FeudBattleWarScope.IsWarActiveFor(__0, __1))
            {
                __result = true;
            }
        }

        public static void NotNeutralOrAlliedDuringFeudBattlePostfix(IFaction __0, IFaction __1, ref bool __result)
        {
            if (__result && FeudBattleWarScope.IsWarActiveFor(__0, __1))
            {
                __result = false;
            }
        }

        public static void InstanceIsAtWarWithPostfix(IFaction __instance, IFaction __0, ref bool __result)
        {
            if (!__result && FeudBattleWarScope.IsWarActiveFor(__instance, __0))
            {
                __result = true;
            }
        }

        public static void StanceLinkIsAtWarPostfix(object __instance, ref bool __result)
        {
            if (__result || !FeudBattleWarScope.IsActive || __instance == null || _stanceFaction1Getter == null || _stanceFaction2Getter == null)
                return;

            try
            {
                IFaction f1 = _stanceFaction1Getter(__instance);
                IFaction f2 = _stanceFaction2Getter(__instance);
                if (FeudBattleWarScope.IsWarActiveFor(f1, f2))
                {
                    __result = true;
                }
            }
            catch
            {
            }
        }

        public static void StanceLinkIsNeutralPostfix(object __instance, ref bool __result)
        {
            if (!__result || !FeudBattleWarScope.IsActive || __instance == null || _stanceFaction1Getter == null || _stanceFaction2Getter == null)
                return;

            try
            {
                IFaction f1 = _stanceFaction1Getter(__instance);
                IFaction f2 = _stanceFaction2Getter(__instance);
                if (FeudBattleWarScope.IsWarActiveFor(f1, f2))
                {
                    __result = false;
                }
            }
            catch
            {
            }
        }

        public static void MapEventLifecyclePrefix(MapEvent __instance, out bool __state)
        {
            __state = false;
            if (IsPeacetimeFeudMapEvent(__instance, out IFaction attFac, out IFaction defFac, out Clan attClan, out Clan defClan))
            {
                ClearPrematureDiplomaticFinish(__instance);
                FeudBattleWarScope.Push(attFac, defFac, attClan, defClan);
                __state = true;
            }
        }

        public static Exception MapEventLifecycleFinalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                FeudBattleWarScope.Pop();
            }
            return __exception;
        }

        public static void StartBattleActionPrefix(object[] __args, out bool __state)
        {
            __state = false;
            if (Campaign.Current == null || !ClanFeudSettings.Get().EnableMod || __args == null)
                return;

            PartyBase p1 = null;
            PartyBase p2 = null;

            for (int i = 0; i < __args.Length; i++)
            {
                PartyBase extracted = null;
                if (__args[i] is PartyBase pb)
                    extracted = pb;
                else if (__args[i] is MobileParty mp)
                    extracted = mp.Party;
                else if (__args[i] is Settlement s)
                    extracted = s.Party;

                if (extracted == null)
                    continue;

                if (p1 == null)
                    p1 = extracted;
                else if (extracted != p1)
                {
                    p2 = extracted;
                    break;
                }
            }

            if (p1 == null || p2 == null)
                return;

            if ((p1.IsSettlement && p1.Settlement != null && p1.Settlement.IsFortification) ||
                (p2.IsSettlement && p2.Settlement != null && p2.Settlement.IsFortification))
            {
                return;
            }

            Clan c1 = FeudManager.GetOwningClan(p1);
            Clan c2 = FeudManager.GetOwningClan(p2);
            if (c1 == null || c2 == null || !FeudManager.AreClansFeuding(c1, c2))
                return;

            IFaction f1 = p1.MapFaction;
            IFaction f2 = p2.MapFaction;
            if (f1 != null && f2 != null && !ReferenceEquals(f1, f2) && !IsRealKingdomWar(f1, f2))
            {
                FeudBattleWarScope.Push(f1, f2, c1, c2);
                __state = true;
            }
        }

        public static Exception StartBattleActionFinalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                FeudBattleWarScope.Pop();
            }
            return __exception;
        }

        public static void HandleEncounterForMobilePartyPrefix(object[] __args, out bool __state)
        {
            __state = false;
            var settings = ClanFeudSettings.Get();
            if (Campaign.Current == null || !settings.EnableMod || __args == null || __args.Length == 0)
                return;

            if (__args[0] is not MobileParty hunter ||
                !hunter.IsActive ||
                hunter == MobileParty.MainParty ||
                hunter.Army != null ||
                hunter.SiegeEvent != null ||
                hunter.CurrentSettlement != null)
            {
                return;
            }

            Clan hunterClan = FeudManager.GetOwningClan(hunter);
            if (hunterClan == null || !FeudManager.HasAnyFeud(hunterClan))
                return;

            if (hunter.ShortTermBehavior == AiBehavior.EngageParty && hunter.ShortTermTargetParty != null)
            {
                MobileParty target = hunter.ShortTermTargetParty;
                if (target == MobileParty.MainParty ||
                    !target.IsActive ||
                    target.Army != null ||
                    target.SiegeEvent != null ||
                    target.CurrentSettlement != null)
                {
                    return;
                }

                bool allowedTarget =
                    (target.IsLordParty && settings.AllowLordBattles) ||
                    (target.IsCaravan && settings.AllowCaravanAttacks) ||
                    (target.IsVillager && settings.AllowVillagerAttacks);
                if (!allowedTarget)
                    return;

                Clan targetClan = FeudManager.GetOwningClan(target);
                if (targetClan != null &&
                    FeudManager.AreClansFeuding(hunterClan, targetClan) &&
                    hunter.MapFaction != null &&
                    target.MapFaction != null &&
                    !ReferenceEquals(hunter.MapFaction, target.MapFaction) &&
                    !IsRealKingdomWar(hunter.MapFaction, target.MapFaction))
                {
                    FeudBattleWarScope.Push(hunter.MapFaction, target.MapFaction, hunterClan, targetClan);
                    __state = true;
                    ClanFeudCampaignBehavior.Instance?.NotifyAiEncounterClashIfNew(hunter, target, hunterClan, targetClan);
                }
            }
            else if (hunter.ShortTermBehavior == AiBehavior.RaidSettlement &&
                     settings.AllowVillageRaids &&
                     hunter.ShortTermTargetSettlement != null &&
                     hunter.ShortTermTargetSettlement.IsVillage)
            {
                Settlement village = hunter.ShortTermTargetSettlement;
                Clan villageClan = village.OwnerClan;
                if (villageClan != null &&
                    FeudManager.AreClansFeuding(hunterClan, villageClan) &&
                    hunter.MapFaction != null &&
                    village.MapFaction != null &&
                    !ReferenceEquals(hunter.MapFaction, village.MapFaction) &&
                    !IsRealKingdomWar(hunter.MapFaction, village.MapFaction))
                {
                    FeudBattleWarScope.Push(hunter.MapFaction, village.MapFaction, hunterClan, villageClan);
                    __state = true;
                }
            }
        }

        public static Exception HandleEncounterForMobilePartyFinalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                FeudBattleWarScope.Pop();
            }
            return __exception;
        }

        // Pause kingdom-wide war spoofing during joiner scans so non-feuding bystander clans don't jump into a private clan fight,
        // then append nearby parties belonging to the feuding clans themselves.
        public static void EncounterFindJoinersPrefix(out bool __state)
        {
            __state = false;
            if (FeudBattleWarScope.IsActive)
            {
                FeudBattleWarScope.Pause();
                __state = true;
            }
        }

        public static void EncounterFindJoinersPostfix(object[] __args, bool __state)
        {
            if (!__state || __args == null || !FeudBattleWarScope.TryGetTopClans(out Clan clanA, out Clan clanB))
                return;

            List<MobileParty> sideAList = null;
            List<MobileParty> sideBList = null;
            MobileParty anchorParty = null;

            for (int i = 0; i < __args.Length; i++)
            {
                if (__args[i] is List<MobileParty> list)
                {
                    if (sideAList == null)
                        sideAList = list;
                    else if (sideBList == null)
                        sideBList = list;
                }
                else if (anchorParty == null && __args[i] is MobileParty mp)
                {
                    anchorParty = mp;
                }
                else if (anchorParty == null && __args[i] is MapEvent me)
                {
                    anchorParty = me.DefenderSide?.LeaderParty?.MobileParty ?? me.AttackerSide?.LeaderParty?.MobileParty;
                }
            }

            if (sideAList == null || sideBList == null)
                return;

            if (anchorParty == null)
            {
                if (sideAList.Count > 0) anchorParty = sideAList[0];
                else if (sideBList.Count > 0) anchorParty = sideBList[0];
            }

            if (anchorParty == null || MobileParty.All == null)
                return;

            Vec2 battlePos = CompatHelper.GetPosition2D(anchorParty);
            const float joinRadiusSq = 4.5f * 4.5f;

            for (int i = 0; i < MobileParty.All.Count; i++)
            {
                MobileParty candidate = MobileParty.All[i];
                if (candidate == null ||
                    !candidate.IsActive ||
                    !candidate.IsLordParty ||
                    candidate == MobileParty.MainParty ||
                    candidate.MapEvent != null ||
                    candidate.SiegeEvent != null ||
                    candidate.CurrentSettlement != null ||
                    candidate.Army != null ||
                    candidate.AttachedTo != null)
                {
                    continue;
                }

                if (CompatHelper.DistanceSquared(CompatHelper.GetPosition2D(candidate), battlePos) > joinRadiusSq)
                    continue;

                if (sideAList.Contains(candidate) || sideBList.Contains(candidate))
                    continue;

                Clan candClan = FeudManager.GetOwningClan(candidate);
                if (candClan == null)
                    continue;

                if (candClan == clanA)
                {
                    sideAList.Add(candidate);
                }
                else if (candClan == clanB)
                {
                    sideBList.Add(candidate);
                }
            }
        }

        public static Exception EncounterFindJoinersFinalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                FeudBattleWarScope.Resume();
            }
            return __exception;
        }

        // ========================= VILLAGE HOSTILE ACTION PATCHES =========================

        private static bool IsCurrentSettlementEnemyFeudVillage(out Settlement village, out Clan enemyClan)
        {
            village = Settlement.CurrentSettlement;
            enemyClan = village?.OwnerClan;

            var settings = ClanFeudSettings.Get();
            if (Campaign.Current == null ||
                !settings.EnableMod ||
                !settings.EnablePlayerHostileActions ||
                Clan.PlayerClan == null ||
                MobileParty.MainParty == null ||
                village == null ||
                !village.IsVillage ||
                village.Village == null ||
                enemyClan == null)
            {
                return false;
            }

            if (IsRealKingdomWar(Clan.PlayerClan.MapFaction, village.MapFaction))
                return false;

            return FeudManager.AreClansFeuding(Clan.PlayerClan, enemyClan);
        }

        public static void VillageHostileConditionPostfix(MethodBase __originalMethod, MenuCallbackArgs args, ref bool __result)
        {
            if (args == null || !IsCurrentSettlementEnemyFeudVillage(out Settlement village, out Clan enemyClan))
                return;

            bool isArmyFollower = MobileParty.MainParty.Army != null &&
                                  MobileParty.MainParty.Army.LeaderParty != MobileParty.MainParty;
            bool physicallyAble = !isArmyFollower &&
                                  Hero.MainHero != null &&
                                  !Hero.MainHero.IsWounded &&
                                  MobileParty.MainParty.Party != null &&
                                  MobileParty.MainParty.Party.NumberOfHealthyMembers > 0 &&
                                  village.Village.VillageState == Village.VillageStates.Normal &&
                                  village.Party?.MapEvent == null;

            string methodName = __originalMethod?.Name ?? "";
            bool isRootHostileMenuButton = string.Equals(
                methodName,
                "game_menu_village_hostile_action_on_condition",
                StringComparison.OrdinalIgnoreCase);

            if (isRootHostileMenuButton)
            {
                __result = true;
                if (physicallyAble)
                {
                    args.IsEnabled = true;
                    args.Tooltip = new TextObject($"Clan War with {enemyClan.Name} (Kingdoms remain at peace).");
                }
                return;
            }

            if (!__result || !physicallyAble)
                return;

            if (!args.IsEnabled)
            {
                string existingTip = args.Tooltip?.ToString() ?? "";
                bool isCooldownBlock =
                    existingTip.IndexOf("already", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    existingTip.IndexOf("recently", StringComparison.OrdinalIgnoreCase) >= 0;

                if (!isCooldownBlock)
                {
                    args.IsEnabled = true;
                    args.Tooltip = new TextObject($"Clan War hostile action against {enemyClan.Name} (Kingdoms remain at peace).");
                }
            }
            else
            {
                args.Tooltip = new TextObject($"Clan War hostile action against {enemyClan.Name} (Kingdoms remain at peace).");
            }
        }

        public static bool VillageConsiderWarPrefix(object[] __args, ref bool __result, MethodBase __originalMethod)
        {
            if (!IsCurrentSettlementEnemyFeudVillage(out Settlement village, out Clan enemyClan))
                return true;

            Action continueAction = null;
            if (__args != null)
            {
                for (int i = 0; i < __args.Length; i++)
                {
                    if (__args[i] is Action act)
                    {
                        continueAction = act;
                        break;
                    }
                }
            }

            using (FeudBattleWarScope.Enter(Clan.PlayerClan.MapFaction, village.MapFaction, Clan.PlayerClan, enemyClan))
            {
                continueAction?.Invoke();
            }

            if (__originalMethod is MethodInfo mi && mi.ReturnType == typeof(bool))
            {
                __result = true;
            }

            return false;
        }

        public static void VillageHostileConsequencePrefix(out bool __state)
        {
            __state = false;
            if (IsCurrentSettlementEnemyFeudVillage(out Settlement village, out Clan enemyClan))
            {
                FeudBattleWarScope.Push(Clan.PlayerClan.MapFaction, village.MapFaction, Clan.PlayerClan, enemyClan);
                __state = true;
            }
        }

        public static Exception VillageHostileConsequenceFinalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                FeudBattleWarScope.Pop();
            }
            return __exception;
        }

        // ========================= DIPLOMACY & CRIME ISOLATION =========================

        public static void TakePrisonerPrefix(object[] __args)
        {
            try
            {
                if (Campaign.Current == null || !ClanFeudSettings.Get().EnableMod || __args == null)
                    return;

                PartyBase capturer = null;
                Hero prisoner = null;

                for (int i = 0; i < __args.Length; i++)
                {
                    if (capturer == null && __args[i] is PartyBase pb)
                        capturer = pb;
                    else if (prisoner == null && __args[i] is Hero h)
                        prisoner = h;
                }

                if (capturer != null && prisoner != null)
                {
                    ClanFeudCampaignBehavior.Instance?.NotifyFeudCapture(capturer, prisoner);
                }
            }
            catch
            {
            }
        }

        private static bool IsPlayerEncounterValidFeudAction(out Clan targetClan, out IFaction targetFaction)
        {
            targetClan = null;
            targetFaction = null;
            var settings = ClanFeudSettings.Get();
            if (Campaign.Current == null || !settings.EnableMod || Clan.PlayerClan == null)
                return false;

            if (Settlement.CurrentSettlement != null && Settlement.CurrentSettlement.IsFortification)
                return false;

            bool playerAllEnabled = settings.EnablePlayerHostileActions;

            PartyBase encountered = PlayerEncounter.EncounteredParty;
            if (encountered != null)
            {
                if (encountered.IsSettlement)
                {
                    Settlement s = encountered.Settlement;
                    if (s == null || s.IsFortification)
                        return false;
                    if (s.IsVillage && !playerAllEnabled && !settings.AllowVillageRaids)
                        return false;
                    targetClan = s.OwnerClan;
                    targetFaction = s.MapFaction;
                }
                else if (encountered.IsMobile && encountered.MobileParty != null)
                {
                    MobileParty mp = encountered.MobileParty;
                    if (mp.IsLordParty && !playerAllEnabled && !settings.AllowLordBattles)
                        return false;
                    if (mp.IsCaravan && !playerAllEnabled && !settings.AllowCaravanAttacks)
                        return false;
                    if (mp.IsVillager && !playerAllEnabled && !settings.AllowVillagerAttacks)
                        return false;
                    targetClan = FeudManager.GetOwningClan(mp);
                    targetFaction = mp.MapFaction;
                }
            }
            else if (Settlement.CurrentSettlement != null && Settlement.CurrentSettlement.IsVillage)
            {
                if (!playerAllEnabled && !settings.AllowVillageRaids)
                    return false;
                targetClan = Settlement.CurrentSettlement.OwnerClan;
                targetFaction = Settlement.CurrentSettlement.MapFaction;
            }

            return targetClan != null &&
                   targetFaction != null &&
                   FeudManager.AreClansFeuding(Clan.PlayerClan, targetClan) &&
                   !IsRealKingdomWar(Clan.PlayerClan.MapFaction, targetFaction);
        }

        public static bool DeclareWarPrefix(MethodBase __originalMethod)
        {
            if (Campaign.Current == null || !ClanFeudSettings.Get().EnableMod)
                return true;

            if (FeudActionScope.IsActive || FeudActionScope.HasPendingPlayerFeudBattle)
                return false;

            if (__originalMethod != null &&
                string.Equals(__originalMethod.Name, "ApplyByPlayerHostility", StringComparison.Ordinal) &&
                IsPlayerEncounterValidFeudAction(out _, out _))
            {
                return false;
            }

            return true;
        }

        public static bool ChangeCrimeRatingPrefix()
        {
            if (Campaign.Current == null || !ClanFeudSettings.Get().EnableMod)
                return true;

            if (FeudActionScope.IsActive || FeudActionScope.HasPendingPlayerFeudBattle)
                return false;

            if (IsPlayerEncounterValidFeudAction(out _, out _))
                return false;

            return true;
        }

        public static bool BeHostileActionPrefix(object[] __args)
        {
            var settings = ClanFeudSettings.Get();
            if (Campaign.Current == null || !settings.EnableMod)
                return true;

            if (FeudActionScope.IsActive || FeudActionScope.HasPendingPlayerFeudBattle)
                return false;

            if (Settlement.CurrentSettlement != null && Settlement.CurrentSettlement.IsFortification)
                return true;

            Clan firstClan = null;
            Clan secondClan = null;

            if (__args != null)
            {
                for (int i = 0; i < __args.Length; i++)
                {
                    object arg = __args[i];
                    if (arg is PartyBase pb && pb.IsSettlement && pb.Settlement != null && pb.Settlement.IsFortification)
                        return true;

                    Clan extracted = ExtractClan(arg);
                    if (extracted == null)
                        continue;

                    if (firstClan == null)
                        firstClan = extracted;
                    else if (extracted != firstClan)
                    {
                        secondClan = extracted;
                        break;
                    }
                }
            }

            if (firstClan != null && secondClan == null)
            {
                if (firstClan == Clan.PlayerClan && IsPlayerEncounterValidFeudAction(out Clan encTarget, out _))
                {
                    secondClan = encTarget;
                }
            }

            if (firstClan != null &&
                secondClan != null &&
                FeudManager.AreClansFeuding(firstClan, secondClan) &&
                !IsRealKingdomWar(firstClan.MapFaction, secondClan.MapFaction))
            {
                bool involvesPlayer = firstClan == Clan.PlayerClan || secondClan == Clan.PlayerClan;
                if (!involvesPlayer || settings.EnablePlayerHostileActions || IsPlayerEncounterValidFeudAction(out _, out _))
                {
                    return false;
                }
            }

            return true;
        }

        private static Clan ExtractClan(object arg)
        {
            if (arg == null)
                return null;
            if (arg is Clan c)
                return c;
            if (arg is PartyBase pb)
                return FeudManager.GetOwningClan(pb);
            if (arg is MobileParty mp)
                return FeudManager.GetOwningClan(mp);
            if (arg is Settlement s)
                return FeudManager.GetOwningClan(s);
            if (arg is Hero h)
                return h.Clan;
            return null;
        }

        public static void StartBattlePrefix(out int __state)
        {
            __state = 0;
            if (Campaign.Current == null || !ClanFeudSettings.Get().EnableMod)
                return;

            if (PlayerEncounter.Current != null && IsPlayerEncounterValidFeudAction(out Clan targetClan, out IFaction targetFaction))
            {
                FeudBattleWarScope.Push(Clan.PlayerClan.MapFaction, targetFaction, Clan.PlayerClan, targetClan);
                __state = 2;
            }
            else if (FeudActionScope.HasPendingPlayerFeudBattle)
            {
                FeudActionScope.Enter();
                __state = 1;
            }
        }

        public static Exception StartBattleFinalizer(Exception __exception, int __state)
        {
            FeudActionScope.ClearPendingPlayerFeudBattle();
            if (__state == 2)
            {
                FeudBattleWarScope.Pop();
            }
            else if (__state == 1)
            {
                FeudActionScope.ExitOne();
            }
            return __exception;
        }

        public static void PlayerEncounterUpdatePrefix(out bool __state)
        {
            __state = false;
            if (Campaign.Current == null || !ClanFeudSettings.Get().EnableMod || PlayerEncounter.Current == null)
                return;

            if (IsPlayerEncounterValidFeudAction(out Clan targetClan, out IFaction targetFaction))
            {
                FeudBattleWarScope.Push(Clan.PlayerClan.MapFaction, targetFaction, Clan.PlayerClan, targetClan);
                __state = true;
            }
        }

        public static Exception PlayerEncounterUpdateFinalizer(Exception __exception, bool __state)
        {
            if (__state)
            {
                FeudBattleWarScope.Pop();
            }
            return __exception;
        }

        public static void FindNpcPartiesToJoinPostfix(
            List<MobileParty> partiesToJoinPlayerSide,
            List<MobileParty> partiesToJoinEnemySide)
        {
            if (Campaign.Current == null ||
                !ClanFeudSettings.Get().EnableMod ||
                PlayerEncounter.Current == null ||
                MobileParty.MainParty == null ||
                partiesToJoinPlayerSide == null ||
                partiesToJoinEnemySide == null)
            {
                return;
            }

            Clan enemyClan = FeudManager.GetOwningClan(PlayerEncounter.EncounteredParty);
            Clan playerClan = Clan.PlayerClan;
            if (enemyClan == null || playerClan == null || !FeudManager.AreClansFeuding(playerClan, enemyClan))
                return;

            Vec2 battlePos = CompatHelper.GetPosition2D(MobileParty.MainParty);
            const float joinRadiusSq = 4.5f * 4.5f;

            for (int i = 0; i < MobileParty.All.Count; i++)
            {
                MobileParty candidate = MobileParty.All[i];
                if (candidate == null ||
                    !candidate.IsActive ||
                    !candidate.IsLordParty ||
                    candidate == MobileParty.MainParty ||
                    candidate.MapEvent != null ||
                    candidate.SiegeEvent != null ||
                    candidate.CurrentSettlement != null ||
                    candidate.Army != null ||
                    candidate.AttachedTo != null)
                {
                    continue;
                }

                if (CompatHelper.DistanceSquared(CompatHelper.GetPosition2D(candidate), battlePos) > joinRadiusSq)
                    continue;

                if (partiesToJoinPlayerSide.Contains(candidate) || partiesToJoinEnemySide.Contains(candidate))
                    continue;

                Clan candClan = FeudManager.GetOwningClan(candidate);
                if (candClan == null)
                    continue;

                if (candClan == enemyClan || (FeudManager.AreClansFeuding(candClan, playerClan) && !FeudManager.AreClansFeuding(candClan, enemyClan)))
                {
                    partiesToJoinEnemySide.Add(candidate);
                }
                else if (candClan == playerClan ||
                         FeudManager.GetStance(playerClan, candClan) == ClanDiplomaticStance.Ally ||
                         (FeudManager.AreClansFeuding(candClan, enemyClan) && !FeudManager.AreClansFeuding(candClan, playerClan)))
                {
                    partiesToJoinPlayerSide.Add(candidate);
                }
            }
        }
    }
}