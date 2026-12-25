using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace ClanBloodFeuds
{
    internal static class CompatHelper
    {
        private static readonly Func<MobileParty, Vec2> PartyPosGetter = BuildPartyPosGetter();
        private static readonly Func<Settlement, Vec2> SettlementPosGetter = BuildSettlementPosGetter();
        private static readonly Func<PartyBase, float> StrengthGetter = BuildStrengthGetter();
        private static readonly Func<MobileParty, bool> QuestFlagGetter = BuildQuestFlagGetter();
        private static readonly PropertyInfo PartyObjectiveProp = AccessTools.Property(typeof(MobileParty), "Objective");

        private static MethodInfo _engageMethod;
        private static bool _engageOnAiSubObject;
        private static MethodInfo _raidMethod;
        private static bool _raidOnAiSubObject;
        private static MethodInfo _holdMethod;
        private static bool _holdOnAiSubObject;
        private static bool _moveMethodsResolved;

        private static MethodInfo _startBattleApplyMethod;
        private static bool _startBattleResolved;

        private static MethodInfo _applyByExecutionMethod;
        private static bool _executionMethodResolved;

        private static MethodInfo _applyMarriageMethod;
        private static bool _marriageMethodResolved;

        // Cached reflection bridge for Party AI Controls / Party AI Controls Reforged (Bannerlord.PartyAI)
        private static bool _partyAiResolved;
        private static Assembly _partyAiAssembly;
        private static readonly List<Func<MobileParty, object>> PartyAiSettingsResolvers = new List<Func<MobileParty, object>>();
        private static readonly Dictionary<Type, Func<object, bool>> PartyAiSettingsEvaluators = new Dictionary<Type, Func<object, bool>>();

        public static Vec2 GetPosition2D(MobileParty party)
        {
            return party != null ? PartyPosGetter(party) : Vec2.Zero;
        }

        public static Vec2 GetPosition2D(Settlement settlement)
        {
            return settlement != null ? SettlementPosGetter(settlement) : Vec2.Zero;
        }

        public static float DistanceSquared(Vec2 a, Vec2 b)
        {
            float dx = a.x - b.x;
            float dy = a.y - b.y;
            return (dx * dx) + (dy * dy);
        }

        public static float GetPartyStrength(PartyBase party)
        {
            return party != null ? StrengthGetter(party) : 0f;
        }

        public static bool IsQuestParty(MobileParty party)
        {
            return party != null && QuestFlagGetter != null && QuestFlagGetter(party);
        }

        // Checks vanilla MobileParty.Objective (when available) for Defensive stance (1 == PartyObjective.Defensive)
        public static bool IsPartyObjectiveDefensive(MobileParty party)
        {
            if (party == null || PartyObjectiveProp == null)
                return false;

            try
            {
                object val = PartyObjectiveProp.GetValue(party);
                if (val == null)
                    return false;

                string text = val.ToString();
                if (string.Equals(text, "Defensive", StringComparison.OrdinalIgnoreCase))
                    return true;

                return val is Enum && Convert.ToInt32(val) == 1;
            }
            catch
            {
                return false;
            }
        }

        // Read-only reflection check for active orders/queues/passive stance in Party AI Controls Reforged (Bannerlord.PartyAI)
        public static bool HasPartyAiControlsLeaderOrder(MobileParty party)
        {
            if (party == null || Campaign.Current == null)
                return false;

            EnsurePartyAiControlsResolved();
            if (PartyAiSettingsResolvers.Count == 0)
                return false;

            for (int i = 0; i < PartyAiSettingsResolvers.Count; i++)
            {
                try
                {
                    object settingsObj = PartyAiSettingsResolvers[i](party);
                    if (settingsObj != null && EvaluatePartyAiSettingsObject(settingsObj))
                        return true;
                }
                catch
                {
                }
            }

            return false;
        }

        private static void EnsurePartyAiControlsResolved()
        {
            if (_partyAiResolved)
                return;

            _partyAiResolved = true;
            try
            {
                Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length; i++)
                {
                    string asmName = assemblies[i].GetName().Name ?? "";
                    if (asmName.IndexOf("PartyAI", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        asmName.IndexOf("AutoGenerated", StringComparison.OrdinalIgnoreCase) < 0 &&
                        asmName.IndexOf("ModuleLoader", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        _partyAiAssembly = assemblies[i];
                        break;
                    }
                }

                if (_partyAiAssembly == null)
                    return;

                Type[] types;
                try
                {
                    types = _partyAiAssembly.GetTypes();
                }
                catch (ReflectionTypeLoadException rtle)
                {
                    types = rtle.Types;
                }

                if (types == null)
                    return;

                for (int i = 0; i < types.Length; i++)
                {
                    Type t = types[i];
                    if (t == null || t.IsInterface || t.IsAbstract)
                        continue;

                    // 1. Static IDictionary fields/properties mapping MobileParty / Hero / party StringId -> settings
                    foreach (FieldInfo fi in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (typeof(IDictionary).IsAssignableFrom(fi.FieldType))
                        {
                            FieldInfo captured = fi;
                            PartyAiSettingsResolvers.Add(mp => LookupInDictionary(captured.GetValue(null) as IDictionary, mp));
                        }
                    }

                    // 2. CampaignBehaviorBase subclasses in PartyAI holding per-party settings dictionaries or non-creating getters
                    if (typeof(CampaignBehaviorBase).IsAssignableFrom(t))
                    {
                        Type behaviorType = t;
                        foreach (FieldInfo fi in behaviorType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                        {
                            if (typeof(IDictionary).IsAssignableFrom(fi.FieldType))
                            {
                                FieldInfo captured = fi;
                                PartyAiSettingsResolvers.Add(mp =>
                                {
                                    object beh = GetCampaignBehaviorByType(behaviorType);
                                    return beh != null ? LookupInDictionary(captured.GetValue(beh) as IDictionary, mp) : null;
                                });
                            }
                        }

                        foreach (MethodInfo mi in behaviorType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                        {
                            if (IsSafePartySettingsLookupMethod(mi))
                            {
                                MethodInfo captured = mi;
                                PartyAiSettingsResolvers.Add(mp =>
                                {
                                    object beh = GetCampaignBehaviorByType(behaviorType);
                                    return beh != null ? InvokeSettingsLookup(captured, beh, mp) : null;
                                });
                            }
                        }
                    }

                    // 3. Static helper / manager lookup methods
                    foreach (MethodInfo mi in t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (IsSafePartySettingsLookupMethod(mi))
                        {
                            MethodInfo captured = mi;
                            PartyAiSettingsResolvers.Add(mp => InvokeSettingsLookup(captured, null, mp));
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private static bool IsSafePartySettingsLookupMethod(MethodInfo mi)
        {
            if (mi == null || mi.ReturnType == typeof(void) || mi.ReturnType.IsPrimitive || mi.ReturnType == typeof(string))
                return false;

            // Avoid methods that create/mutate/remove records
            string name = mi.Name ?? "";
            if (name.IndexOf("Create", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Remove", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Delete", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.IndexOf("Reset", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            if (name.IndexOf("Setting", StringComparison.OrdinalIgnoreCase) < 0 &&
                name.IndexOf("Order", StringComparison.OrdinalIgnoreCase) < 0 &&
                name.IndexOf("Directive", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length == 1 && (ps[0].ParameterType == typeof(MobileParty) || ps[0].ParameterType == typeof(Hero)))
                return true;

            if (ps.Length == 2 && ps[0].ParameterType == typeof(MobileParty) && ps[1].IsOut)
                return true;

            return false;
        }

        private static object InvokeSettingsLookup(MethodInfo mi, object instance, MobileParty party)
        {
            ParameterInfo[] ps = mi.GetParameters();
            if (ps.Length == 1)
            {
                object arg = ps[0].ParameterType == typeof(Hero) ? (object)party.LeaderHero : party;
                return arg != null ? mi.Invoke(instance, new[] { arg }) : null;
            }

            if (ps.Length == 2 && ps[1].IsOut)
            {
                object[] args = { party, null };
                object ok = mi.Invoke(instance, args);
                return ok is bool b && b ? args[1] : null;
            }

            return null;
        }

        private static object GetCampaignBehaviorByType(Type behaviorType)
        {
            var behaviors = Campaign.Current?.CampaignBehaviorManager?.GetBehaviors<CampaignBehaviorBase>();
            if (behaviors == null)
                return null;

            foreach (CampaignBehaviorBase b in behaviors)
            {
                if (b != null && behaviorType.IsInstanceOfType(b))
                    return b;
            }

            return null;
        }

        private static object LookupInDictionary(IDictionary dict, MobileParty party)
        {
            if (dict == null || dict.Count == 0 || party == null)
                return null;

            if (dict.Contains(party))
                return dict[party];

            if (party.LeaderHero != null && dict.Contains(party.LeaderHero))
                return dict[party.LeaderHero];

            if (!string.IsNullOrEmpty(party.StringId) && dict.Contains(party.StringId))
                return dict[party.StringId];

            if (party.LeaderHero != null && !string.IsNullOrEmpty(party.LeaderHero.StringId) && dict.Contains(party.LeaderHero.StringId))
                return dict[party.LeaderHero.StringId];

            return null;
        }

        private static bool EvaluatePartyAiSettingsObject(object settingsObj)
        {
            Type type = settingsObj.GetType();
            if (!PartyAiSettingsEvaluators.TryGetValue(type, out Func<object, bool> evaluator))
            {
                evaluator = BuildPartyAiSettingsEvaluator(type);
                PartyAiSettingsEvaluators[type] = evaluator;
            }

            return evaluator != null && evaluator(settingsObj);
        }

        private static Func<object, bool> BuildPartyAiSettingsEvaluator(Type type)
        {
            var queueGetters = new List<Func<object, ICollection>>();
            var activeOrderGetters = new List<Func<object, object>>();
            var passiveFlagGetters = new List<Func<object, bool>>();

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            foreach (PropertyInfo pi in type.GetProperties(flags))
            {
                if (!pi.CanRead || pi.GetIndexParameters().Length > 0)
                    continue;
                ClassifyPartyAiMember(pi.Name, pi.PropertyType, obj => pi.GetValue(obj), queueGetters, activeOrderGetters, passiveFlagGetters);
            }

            foreach (FieldInfo fi in type.GetFields(flags))
            {
                if (fi.Name.Contains("k__BackingField"))
                    continue;
                ClassifyPartyAiMember(fi.Name, fi.FieldType, obj => fi.GetValue(obj), queueGetters, activeOrderGetters, passiveFlagGetters);
            }

            return obj =>
            {
                for (int i = 0; i < queueGetters.Count; i++)
                {
                    ICollection col = queueGetters[i](obj);
                    if (col != null && col.Count > 0)
                        return true;
                }

                for (int i = 0; i < passiveFlagGetters.Count; i++)
                {
                    if (passiveFlagGetters[i](obj))
                        return true;
                }

                for (int i = 0; i < activeOrderGetters.Count; i++)
                {
                    object ord = activeOrderGetters[i](obj);
                    if (IsNonDefaultPartyAiOrderValue(ord))
                        return true;
                }

                return false;
            };
        }

        private static void ClassifyPartyAiMember(
            string name,
            Type memberType,
            Func<object, object> rawGetter,
            List<Func<object, ICollection>> queueGetters,
            List<Func<object, object>> activeOrderGetters,
            List<Func<object, bool>> passiveFlagGetters)
        {
            if (string.IsNullOrEmpty(name))
                return;

            if (typeof(ICollection).IsAssignableFrom(memberType) &&
                (name.IndexOf("Order", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 name.IndexOf("Queue", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                queueGetters.Add(o => rawGetter(o) as ICollection);
                return;
            }

            if (memberType == typeof(bool))
            {
                if (name.IndexOf("Passive", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("IgnoreEnem", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("DoNotAttack", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    passiveFlagGetters.Add(o => rawGetter(o) is bool b && b);
                }
                else if (string.Equals(name, "AllowChasingEnemies", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(name, "AllowAttacking", StringComparison.OrdinalIgnoreCase))
                {
                    passiveFlagGetters.Add(o => rawGetter(o) is bool b && !b);
                }
                return;
            }

            if (string.Equals(name, "Order", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "ActiveOrder", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "CurrentOrder", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "OrderType", StringComparison.OrdinalIgnoreCase))
            {
                activeOrderGetters.Add(rawGetter);
            }
        }

        private static bool IsNonDefaultPartyAiOrderValue(object ord)
        {
            if (ord == null)
                return false;

            if (ord is Enum)
            {
                int num = Convert.ToInt32(ord);
                if (num == 0)
                    return false;

                string label = ord.ToString();
                return !string.Equals(label, "None", StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(label, "Default", StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(label, "Auto", StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(label, "Free", StringComparison.OrdinalIgnoreCase);
            }

            // Order wrapper object: inspect its OrderType / Type enum if present
            Type ordType = ord.GetType();
            PropertyInfo subTypeProp = ordType.GetProperty("OrderType") ?? ordType.GetProperty("Order") ?? ordType.GetProperty("Type");
            if (subTypeProp != null && subTypeProp.CanRead)
            {
                object subVal = subTypeProp.GetValue(ord);
                return IsNonDefaultPartyAiOrderValue(subVal);
            }

            FieldInfo subTypeField = ordType.GetField("OrderType") ?? ordType.GetField("Order") ?? ordType.GetField("Type");
            if (subTypeField != null)
            {
                object subVal = subTypeField.GetValue(ord);
                return IsNonDefaultPartyAiOrderValue(subVal);
            }

            return true;
        }

        public static void SetPartyHold(MobileParty party)
        {
            if (party == null || !party.IsActive)
                return;

            EnsureMoveMethodsResolved(party);
            if (_holdMethod == null)
                return;

            try
            {
                object receiver = _holdOnAiSubObject ? (object)party.Ai : party;
                if (receiver != null)
                {
                    _holdMethod.Invoke(receiver, null);
                }
            }
            catch
            {
            }
        }

        public static bool StartAiFeudBattle(MobileParty attacker, MobileParty defender)
        {
            if (attacker?.Party == null || defender?.Party == null)
                return false;

            if (!_startBattleResolved)
            {
                Type startBattleType = AccessTools.TypeByName("TaleWorlds.CampaignSystem.Actions.StartBattleAction");
                if (startBattleType != null)
                {
                    foreach (MethodInfo method in AccessTools.GetDeclaredMethods(startBattleType))
                    {
                        if (method.Name == "Apply" && method.IsStatic)
                        {
                            ParameterInfo[] ps = method.GetParameters();
                            if (ps.Length == 2 &&
                                ps[0].ParameterType == typeof(PartyBase) &&
                                ps[1].ParameterType == typeof(PartyBase))
                            {
                                _startBattleApplyMethod = method;
                                break;
                            }
                        }
                    }
                }
                _startBattleResolved = true;
            }

            try
            {
                SetPartyHold(attacker);
                SetPartyHold(defender);

                if (_startBattleApplyMethod != null)
                {
                    _startBattleApplyMethod.Invoke(null, new object[] { attacker.Party, defender.Party });
                }
                else
                {
                    FieldBattleEventComponent.CreateFieldBattleEvent(attacker.Party, defender.Party);
                }

                return attacker.MapEvent != null && attacker.MapEvent == defender.MapEvent;
            }
            catch
            {
                try
                {
                    FieldBattleEventComponent.CreateFieldBattleEvent(attacker.Party, defender.Party);
                    return attacker.MapEvent != null;
                }
                catch
                {
                    return false;
                }
            }
        }

        public static bool ExecuteHero(Hero victim, Hero executer)
        {
            if (victim == null || !victim.IsAlive || victim.Clan == null ||
                executer == null || !executer.IsAlive || executer.Clan == null)
            {
                return false;
            }

            if (!_executionMethodResolved)
            {
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(KillCharacterAction)))
                {
                    if (method.Name == "ApplyByExecution")
                    {
                        ParameterInfo[] ps = method.GetParameters();
                        if (ps.Length >= 2 && ps[0].ParameterType == typeof(Hero) && ps[1].ParameterType == typeof(Hero))
                        {
                            _applyByExecutionMethod = method;
                            break;
                        }
                    }
                }
                _executionMethodResolved = true;
            }

            if (_applyByExecutionMethod == null)
                return false;

            try
            {
                ParameterInfo[] parameters = _applyByExecutionMethod.GetParameters();
                object[] args = new object[parameters.Length];
                args[0] = victim;
                args[1] = executer;

                for (int i = 2; i < parameters.Length; i++)
                {
                    string pName = parameters[i].Name ?? "";
                    if (parameters[i].ParameterType == typeof(bool))
                    {
                        args[i] = pName.IndexOf("force", StringComparison.OrdinalIgnoreCase) < 0;
                    }
                    else if (parameters[i].HasDefaultValue)
                    {
                        args[i] = parameters[i].DefaultValue;
                    }
                    else
                    {
                        args[i] = parameters[i].ParameterType.IsValueType
                            ? Activator.CreateInstance(parameters[i].ParameterType)
                            : null;
                    }
                }

                _applyByExecutionMethod.Invoke(null, args);
                return !victim.IsAlive;
            }
            catch
            {
                return false;
            }
        }

        public static bool ApplyMarriage(Hero firstHero, Hero secondHero)
        {
            if (firstHero == null || secondHero == null || !firstHero.IsAlive || !secondHero.IsAlive)
                return false;

            if (!_marriageMethodResolved)
            {
                foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(MarriageAction)))
                {
                    if (method.Name == "Apply")
                    {
                        ParameterInfo[] ps = method.GetParameters();
                        if (ps.Length >= 2 && ps[0].ParameterType == typeof(Hero) && ps[1].ParameterType == typeof(Hero))
                        {
                            _applyMarriageMethod = method;
                            break;
                        }
                    }
                }
                _marriageMethodResolved = true;
            }

            if (_applyMarriageMethod == null)
                return false;

            try
            {
                ParameterInfo[] parameters = _applyMarriageMethod.GetParameters();
                object[] args = new object[parameters.Length];
                args[0] = firstHero;
                args[1] = secondHero;

                for (int i = 2; i < parameters.Length; i++)
                {
                    if (parameters[i].ParameterType == typeof(bool))
                        args[i] = true;
                    else if (parameters[i].HasDefaultValue)
                        args[i] = parameters[i].DefaultValue;
                    else
                        args[i] = parameters[i].ParameterType.IsValueType ? Activator.CreateInstance(parameters[i].ParameterType) : null;
                }

                _applyMarriageMethod.Invoke(null, args);
                return firstHero.Spouse == secondHero;
            }
            catch
            {
                return false;
            }
        }

        public static bool OrderEngageParty(MobileParty hunter, MobileParty target)
        {
            if (hunter == null || target == null)
                return false;

            EnsureMoveMethodsResolved(hunter);
            if (_engageMethod == null)
                return false;

            try
            {
                object receiver = _engageOnAiSubObject ? (object)hunter.Ai : hunter;
                if (receiver == null)
                    return false;

                object[] args = BuildMoveArgs(_engageMethod.GetParameters(), target);
                _engageMethod.Invoke(receiver, args);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool OrderRaidSettlement(MobileParty hunter, Settlement village)
        {
            if (hunter == null || village == null)
                return false;

            EnsureMoveMethodsResolved(hunter);
            if (_raidMethod == null)
                return false;

            try
            {
                object receiver = _raidOnAiSubObject ? (object)hunter.Ai : hunter;
                if (receiver == null)
                    return false;

                object[] args = BuildMoveArgs(_raidMethod.GetParameters(), village);
                _raidMethod.Invoke(receiver, args);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureMoveMethodsResolved(MobileParty sampleParty)
        {
            if (_moveMethodsResolved)
                return;

            _engageMethod = FindMoveMethod(typeof(MobileParty), "SetMoveEngageParty", typeof(MobileParty));
            if (_engageMethod == null && sampleParty?.Ai != null)
            {
                _engageMethod = FindMoveMethod(sampleParty.Ai.GetType(), "SetMoveEngageParty", typeof(MobileParty));
                _engageOnAiSubObject = _engageMethod != null;
            }

            _raidMethod = FindMoveMethod(typeof(MobileParty), "SetMoveRaidSettlement", typeof(Settlement));
            if (_raidMethod == null && sampleParty?.Ai != null)
            {
                _raidMethod = FindMoveMethod(sampleParty.Ai.GetType(), "SetMoveRaidSettlement", typeof(Settlement));
                _raidOnAiSubObject = _raidMethod != null;
            }

            _holdMethod = AccessTools.Method(typeof(MobileParty), "SetMoveModeHold", Type.EmptyTypes);
            if (_holdMethod == null && sampleParty?.Ai != null)
            {
                _holdMethod = AccessTools.Method(sampleParty.Ai.GetType(), "SetMoveModeHold", Type.EmptyTypes);
                _holdOnAiSubObject = _holdMethod != null;
            }

            _moveMethodsResolved = true;
        }

        private static MethodInfo FindMoveMethod(Type ownerType, string name, Type firstParamType)
        {
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(ownerType))
            {
                if (method.Name != name)
                    continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length >= 1 && parameters[0].ParameterType == firstParamType)
                    return method;
            }
            return null;
        }

        private static object[] BuildMoveArgs(ParameterInfo[] parameters, object primaryTarget)
        {
            object[] args = new object[parameters.Length];
            args[0] = primaryTarget;

            for (int i = 1; i < parameters.Length; i++)
            {
                Type pType = parameters[i].ParameterType;
                if (pType.IsEnum)
                {
                    try
                    {
                        args[i] = Enum.Parse(pType, "Default", ignoreCase: true);
                    }
                    catch
                    {
                        args[i] = Enum.ToObject(pType, 1);
                    }
                }
                else if (pType == typeof(bool))
                {
                    args[i] = false;
                }
                else if (parameters[i].HasDefaultValue)
                {
                    args[i] = parameters[i].DefaultValue;
                }
                else
                {
                    args[i] = pType.IsValueType ? Activator.CreateInstance(pType) : null;
                }
            }

            return args;
        }

        private static Func<MobileParty, Vec2> BuildPartyPosGetter()
        {
            foreach (string propName in new[] { "GetPosition2D", "Position2D" })
            {
                PropertyInfo prop = AccessTools.Property(typeof(MobileParty), propName);
                if (prop != null && prop.PropertyType == typeof(Vec2) && prop.GetGetMethod() != null)
                {
                    return (Func<MobileParty, Vec2>)Delegate.CreateDelegate(
                        typeof(Func<MobileParty, Vec2>), prop.GetGetMethod());
                }
            }

            PropertyInfo campaignPosProp = AccessTools.Property(typeof(MobileParty), "Position");
            MethodInfo toVec2Method = campaignPosProp != null
                ? AccessTools.Method(campaignPosProp.PropertyType, "ToVec2", Type.EmptyTypes)
                : null;

            if (campaignPosProp != null && toVec2Method != null)
            {
                return p =>
                {
                    object cVec = campaignPosProp.GetValue(p);
                    return cVec != null ? (Vec2)toVec2Method.Invoke(cVec, null) : Vec2.Zero;
                };
            }

            return _ => Vec2.Zero;
        }

        private static Func<Settlement, Vec2> BuildSettlementPosGetter()
        {
            foreach (string propName in new[] { "GetPosition2D", "Position2D" })
            {
                PropertyInfo prop = AccessTools.Property(typeof(Settlement), propName);
                if (prop != null && prop.PropertyType == typeof(Vec2) && prop.GetGetMethod() != null)
                {
                    return (Func<Settlement, Vec2>)Delegate.CreateDelegate(
                        typeof(Func<Settlement, Vec2>), prop.GetGetMethod());
                }
            }

            PropertyInfo campaignPosProp = AccessTools.Property(typeof(Settlement), "Position");
            MethodInfo toVec2Method = campaignPosProp != null
                ? AccessTools.Method(campaignPosProp.PropertyType, "ToVec2", Type.EmptyTypes)
                : null;

            if (campaignPosProp != null && toVec2Method != null)
            {
                return s =>
                {
                    object cVec = campaignPosProp.GetValue(s);
                    return cVec != null ? (Vec2)toVec2Method.Invoke(cVec, null) : Vec2.Zero;
                };
            }

            return _ => Vec2.Zero;
        }

        private static Func<PartyBase, float> BuildStrengthGetter()
        {
            MethodInfo calcMethod = AccessTools.Method(typeof(PartyBase), "CalculateCurrentStrength", Type.EmptyTypes);
            if (calcMethod != null && calcMethod.ReturnType == typeof(float))
            {
                return (Func<PartyBase, float>)Delegate.CreateDelegate(typeof(Func<PartyBase, float>), calcMethod);
            }

            PropertyInfo prop = AccessTools.Property(typeof(PartyBase), "TotalStrength");
            if (prop != null && prop.PropertyType == typeof(float) && prop.GetGetMethod() != null)
            {
                return (Func<PartyBase, float>)Delegate.CreateDelegate(
                    typeof(Func<PartyBase, float>), prop.GetGetMethod());
            }

            return p => p.NumberOfHealthyMembers * 1.5f;
        }

        private static Func<MobileParty, bool> BuildQuestFlagGetter()
        {
            PropertyInfo prop = AccessTools.Property(typeof(MobileParty), "IsCurrentlyUsedByAQuest");
            if (prop != null && prop.PropertyType == typeof(bool) && prop.GetGetMethod() != null)
            {
                return (Func<MobileParty, bool>)Delegate.CreateDelegate(
                    typeof(Func<MobileParty, bool>), prop.GetGetMethod());
            }
            return null;
        }
    }
}