using System.Collections.Generic;
using MCM.Abstractions;
using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;

namespace ClanBloodFeuds
{
    public class ClanFeudSettings : AttributeGlobalSettings<ClanFeudSettings>
    {
        private static readonly ClanFeudSettings Fallback = new ClanFeudSettings();

        public static ClanFeudSettings Get() => Instance ?? Fallback;

        public override string Id => "ClanBloodFeuds_v8";
        public override string DisplayName => "Clan Blood Feuds";
        public override string FolderName => "ClanBloodFeuds";
        public override string FormatType => "json2";

        // 1. Triggers, Map Markers & Eligible Clans
        [SettingPropertyBool("Enable Clan Blood Feuds", Order = 1, RequireRestart = false,
            HintText = "Master toggle for cross-kingdom clan wars, alliances, map markers, and the Clan Diplomacy tab.")]
        [SettingPropertyGroup("1. Feud & Alliance Triggers", GroupOrder = 1)]
        public bool EnableMod { get; set; } = true;

        [SettingPropertyBool("Mark Enemy (Orange) & Allied (Light Purple) Clans on Map", Order = 2, RequireRestart = false,
            HintText = "Colors Enemy Clan parties and settlements Orange and Allied Clan parties and settlements Light Purple on the campaign map.")]
        [SettingPropertyGroup("1. Feud & Alliance Triggers", GroupOrder = 1)]
        public bool EnableMapClanColors { get; set; } = true;

        [SettingPropertyInteger("Enemy Feud Relation Threshold", -100, -10, Order = 3, RequireRestart = false,
            HintText = "If any adult lord has a relation at or below this value with a lord from another kingdom's clan, both clans become Enemies (default: -50).")]
        [SettingPropertyGroup("1. Feud & Alliance Triggers", GroupOrder = 1)]
        public int FeudRelationThreshold { get; set; } = -50;

        [SettingPropertyInteger("Ally Clan Relation Threshold", 15, 100, Order = 4, RequireRestart = false,
            HintText = "Foreign clans whose leader relation with your clan leader reaches or exceeds this value become Allied Clans (default: 40).")]
        [SettingPropertyGroup("1. Feud & Alliance Triggers", GroupOrder = 1)]
        public int AllyRelationThreshold { get; set; } = 40;

        [SettingPropertyBool("Include Player Clan", Order = 5, RequireRestart = false,
            HintText = "Allows your clan to wage clan wars and hold alliances with clans from other kingdoms.")]
        [SettingPropertyGroup("1. Feud & Alliance Triggers", GroupOrder = 1)]
        public bool IncludePlayerClan { get; set; } = true;

        [SettingPropertyBool("Allow Independent Player Clan", Order = 6, RequireRestart = false,
            HintText = "Allows your clan to feud and ally with foreign kingdoms' clans even before joining or founding a kingdom.")]
        [SettingPropertyGroup("1. Feud & Alliance Triggers", GroupOrder = 1)]
        public bool AllowIndependentPlayerClan { get; set; } = true;

        [SettingPropertyBool("Include Ruler Clans", Order = 7, RequireRestart = false,
            HintText = "Allows kingdom ruling clans (kings/emperors) to enter clan wars and alliances.")]
        [SettingPropertyGroup("1. Feud & Alliance Triggers", GroupOrder = 1)]
        public bool IncludeRulerClans { get; set; } = true;

        [SettingPropertyBool("Include Minor / Mercenary Factions", Order = 8, RequireRestart = false,
            HintText = "Allows mercenary clans contracted to other kingdoms to participate.")]
        [SettingPropertyGroup("1. Feud & Alliance Triggers", GroupOrder = 1)]
        public bool IncludeMinorFactions { get; set; } = false;

        // 2. Hostile Actions & Party Order Priority
        [SettingPropertyBool("Enable All Player Hostile Actions in Clan Wars", Order = 1, RequireRestart = false,
            HintText = "Enables wartime hostile actions for the Player against Enemy Clans (lord battles, village raids, forcing recruits/supplies, caravan & villager attacks) without triggering a Kingdom war.")]
        [SettingPropertyGroup("2. Hostile Actions & Party Priority", GroupOrder = 2)]
        public bool EnablePlayerHostileActions { get; set; } = true;

        [SettingPropertyBool("Allow Idle Player Clan Parties to Hunt in Peacetime", Order = 2, RequireRestart = false,
            HintText = "Your clan's active parties follow: (1) Leader / PartyAI Orders -> (2) Kingdom Wars -> (3) Clan Wars when your Kingdom is at peace. Turn Off for manual control over your clan parties.")]
        [SettingPropertyGroup("2. Hostile Actions & Party Priority", GroupOrder = 2)]
        public bool AllowPlayerClanPartiesAutoHunt { get; set; } = true;

        [SettingPropertyBool("Allow AI Open-Map Lord Battles (Primary Clan War Target)", Order = 3, RequireRestart = false,
            HintText = "In peacetime (when not in a Kingdom War or under Leader Orders), feuding clans hunt rival clan lord parties on the map.")]
        [SettingPropertyGroup("2. Hostile Actions & Party Priority", GroupOrder = 2)]
        public bool AllowLordBattles { get; set; } = true;

        [SettingPropertyBool("Strict AI Enemy Lord Party Priority", Order = 4, RequireRestart = false,
            HintText = "AI lords prioritize enemy clan lord parties first whenever one is in range, breaking off caravan chases or village marches to fight incoming enemy lords.")]
        [SettingPropertyGroup("2. Hostile Actions & Party Priority", GroupOrder = 2)]
        public bool StrictLordPartyPriority { get; set; } = true;

        [SettingPropertyFloatingInteger("Lord Party Hunt Range Multiplier", 1.0f, 2.5f, "0.0", Order = 5, RequireRestart = false,
            HintText = "Multiplies AI detection range when scanning for enemy clan lord parties across borders (default: 1.5x).")]
        [SettingPropertyGroup("2. Hostile Actions & Party Priority", GroupOrder = 2)]
        public float LordPartyHuntRangeMultiplier { get; set; } = 1.5f;

        [SettingPropertyBool("AI Optional: Allow Village Raids", Order = 6, RequireRestart = false,
            HintText = "Lets AI feuding lords raid enemy clan villages in peacetime when no enemy lord party is nearby (default: Off).")]
        [SettingPropertyGroup("2. Hostile Actions & Party Priority", GroupOrder = 2)]
        public bool AllowVillageRaids { get; set; } = false;

        [SettingPropertyBool("AI Optional: Allow Caravan Attacks", Order = 7, RequireRestart = false,
            HintText = "Lets AI feuding lords ambush enemy clan caravans in peacetime when no enemy lord party is nearby (default: Off).")]
        [SettingPropertyGroup("2. Hostile Actions & Party Priority", GroupOrder = 2)]
        public bool AllowCaravanAttacks { get; set; } = false;

        [SettingPropertyBool("Include Town Notable Caravans", Order = 8, RequireRestart = false,
            HintText = "Treats merchant caravans operating out of an enemy clan's towns as valid targets during a Clan War.")]
        [SettingPropertyGroup("2. Hostile Actions & Party Priority", GroupOrder = 2)]
        public bool AllowTownNotableCaravans { get; set; } = true;

        [SettingPropertyBool("AI Optional: Allow Villager Attacks", Order = 9, RequireRestart = false,
            HintText = "Lets AI feuding lords attack villager parties from enemy clan villages in peacetime when no enemy lord party is nearby (default: Off).")]
        [SettingPropertyGroup("2. Hostile Actions & Party Priority", GroupOrder = 2)]
        public bool AllowVillagerAttacks { get; set; } = false;

        // 3. Clan Diplomacy: Alliances, Marriages, War Score & Dynamic Peace Rolls
        [SettingPropertyFloatingInteger("Daily Influence per Allied Clan", 0f, 10f, "0.0", Order = 1, RequireRestart = false,
            HintText = "Passive Influence earned every day from each Allied Clan supporting your house (default: 1.5).")]
        [SettingPropertyGroup("3. Diplomacy, War Score & Peace Offers", GroupOrder = 3)]
        public float DailyInfluencePerAlly { get; set; } = 1.5f;

        [SettingPropertyInteger("Active Ally Support Influence Boost", 5, 100, Order = 2, RequireRestart = false,
            HintText = "Immediate Influence gained when clicking Request Influence Support on an Allied Clan (10-day cooldown per clan, costs 5 relation).")]
        [SettingPropertyGroup("3. Diplomacy, War Score & Peace Offers", GroupOrder = 3)]
        public int RequestedSupportInfluenceAmount { get; set; } = 25;

        [SettingPropertyInteger("Min Relation to Arrange Marriage", -10, 80, Order = 3, RequireRestart = false,
            HintText = "Minimum leader relation required to arrange a diplomatic marriage from the Clan Diplomacy tab (default: 15).")]
        [SettingPropertyGroup("3. Diplomacy, War Score & Peace Offers", GroupOrder = 3)]
        public int MinRelationForMarriage { get; set; } = 15;

        [SettingPropertyInteger("Marriage Dowry / Gift Cost (Denars)", 0, 100000, Order = 4, RequireRestart = false,
            HintText = "Gold gift paid to the bride or groom's clan leader when arranging a marriage through the Diplomacy tab (default: 15000).")]
        [SettingPropertyGroup("3. Diplomacy, War Score & Peace Offers", GroupOrder = 3)]
        public int MarriageGiftGoldCost { get; set; } = 15000;

        [SettingPropertyInteger("Base Clan Peace Reparations (Denars)", 0, 100000, Order = 5, RequireRestart = false,
            HintText = "Base gold cost to settle an active Clan War from the Diplomacy tab (reduced by your War Score and long war exhaustion, default: 20000).")]
        [SettingPropertyGroup("3. Diplomacy, War Score & Peace Offers", GroupOrder = 3)]
        public int BasePeaceGoldCost { get; set; } = 20000;

        [SettingPropertyBool("Enable Random AI Clan Peace Proposals", Order = 6, RequireRestart = false,
            HintText = "Losing enemy clans roll daily to send an envoy offering Denar reparations, modified by war duration (increases odds) and bitter relation (lowers odds).")]
        [SettingPropertyGroup("3. Diplomacy, War Score & Peace Offers", GroupOrder = 3)]
        public bool EnableAiPeaceOffers { get; set; } = true;

        [SettingPropertyInteger("Base Peace Proposal Chance (%)", 0, 100, Order = 7, RequireRestart = false,
            HintText = "Baseline daily roll (0% to 100%, like Execution Chance) for a losing clan to propose peace before war-duration bonuses and bad-relation penalties are applied (default: 25%).")]
        [SettingPropertyGroup("3. Diplomacy, War Score & Peace Offers", GroupOrder = 3)]
        public int BasePeaceProposalChancePercent { get; set; } = 25;

        [SettingPropertyInteger("Min Days at War Before Peace Proposals", 1, 60, Order = 8, RequireRestart = false,
            HintText = "Minimum days two clans must be enemies before normal peace rolls begin; longer wars steadily add war-exhaustion bonus (default: 5 days).")]
        [SettingPropertyGroup("3. Diplomacy, War Score & Peace Offers", GroupOrder = 3)]
        public int MinDaysBeforePeaceOffer { get; set; } = 5;

        [SettingPropertyInteger("Min War Score Lead for Peace Proposals", 15, 200, Order = 9, RequireRestart = false,
            HintText = "War Score advantage required for the rival clan to be considered losing and start rolling peace offers (default: 35).")]
        [SettingPropertyGroup("3. Diplomacy, War Score & Peace Offers", GroupOrder = 3)]
        public int MinWarScoreForAiPeaceOffer { get; set; } = 35;

        [SettingPropertyInteger("Base AI Peace Offer Gold (Denars)", 2000, 100000, Order = 10, RequireRestart = false,
            HintText = "Base Denars offered by a losing enemy clan suing for peace (scales with clan tier, war duration, grudge depth, and War Score, default: 12000).")]
        [SettingPropertyGroup("3. Diplomacy, War Score & Peace Offers", GroupOrder = 3)]
        public int BaseAiPeaceReparationsGold { get; set; } = 12000;

        // 4. Captured Lord Executions, Grudge & Clan Elimination
        [SettingPropertyInteger("Captured Lord Execution Chance (%)", 0, 100, Order = 1, RequireRestart = false,
            HintText = "Chance (0% to 100%) that a captured feuding lord is executed, deepening the grudge between both clans (default: 25%).")]
        [SettingPropertyGroup("4. Executions, Grudge & Elimination", GroupOrder = 4)]
        public int ExecutionChancePercent { get; set; } = 25;

        [SettingPropertyInteger("Clan Grudge Relation Penalty on Execution", -100, -10, Order = 2, RequireRestart = false,
            HintText = "Relation penalty applied across surviving adult members of both clans when a captured feud lord is executed (default: -35).")]
        [SettingPropertyGroup("4. Executions, Grudge & Elimination", GroupOrder = 4)]
        public int ExecutionGrudgePenalty { get; set; } = -35;

        [SettingPropertyBool("Prompt Player When Capturing a Feud Lord", Order = 3, RequireRestart = false,
            HintText = "Shows an execution choice popup when YOUR party captures a feuding lord instead of rolling randomly.")]
        [SettingPropertyGroup("4. Executions, Grudge & Elimination", GroupOrder = 4)]
        public bool PromptPlayerOnCapture { get; set; } = true;

        [SettingPropertyBool("Allow Executing Faction Rulers", Order = 4, RequireRestart = false,
            HintText = "Allows kings and emperors to be executed if captured during a Blood Feud.")]
        [SettingPropertyGroup("4. Executions, Grudge & Elimination", GroupOrder = 4)]
        public bool AllowExecutingRulers { get; set; } = true;

        [SettingPropertyBool("Protect Player Main Character from AI Execution", Order = 5, RequireRestart = false,
            HintText = "Prevents AI feud lords from executing your main character if you lose a battle.")]
        [SettingPropertyGroup("4. Executions, Grudge & Elimination", GroupOrder = 4)]
        public bool ProtectMainHeroFromAiExecution { get; set; } = true;

        [SettingPropertyBool("Daily Dungeon Execution Roll for Held Prisoners", Order = 6, RequireRestart = false,
            HintText = "AI clans also roll the Execution Chance once per day on feuding lords held in dungeons.")]
        [SettingPropertyGroup("4. Executions, Grudge & Elimination", GroupOrder = 4)]
        public bool DailyDungeonExecutionRoll { get; set; } = false;

        [SettingPropertyBool("Notify When a Feuding or Allied Clan Is Eliminated", Order = 7, RequireRestart = false,
            HintText = "Announces when every adult lord of an enemy or allied clan has fallen in battle or by execution.")]
        [SettingPropertyGroup("4. Executions, Grudge & Elimination", GroupOrder = 4)]
        public bool ShowEliminationNotifications { get; set; } = true;

        [SettingPropertyInteger("Renown Reward for Eliminating an Enemy Clan", 0, 100, Order = 8, RequireRestart = false,
            HintText = "Renown awarded when your clan strikes the final blow that wipes out the last adult lord of an enemy feud clan (default: 25).")]
        [SettingPropertyGroup("4. Executions, Grudge & Elimination", GroupOrder = 4)]
        public int RenownRewardOnClanElimination { get; set; } = 25;

        // 5. AI Aggression & UI
        [SettingPropertyFloatingInteger("AI Base Detection Radius", 15f, 80f, "0", Order = 1, RequireRestart = false,
            HintText = "Base map radius within which AI lords scan for rival feud targets (default: 35).")]
        [SettingPropertyGroup("5. AI Aggression & Notifications", GroupOrder = 5)]
        public float AiDetectionRadius { get; set; } = 35f;

        [SettingPropertyInteger("AI Hourly Hunt Chance (%)", 10, 100, Order = 2, RequireRestart = false,
            HintText = "Chance each hour that an idle peacetime AI lord actively seeks out a nearby feud target (default: 55%).")]
        [SettingPropertyGroup("5. AI Aggression & Notifications", GroupOrder = 5)]
        public int AiHourlyHuntChance { get; set; } = 55;

        [SettingPropertyInteger("Min Healthy Troops for AI Feud Attacks", 15, 150, Order = 3, RequireRestart = false,
            HintText = "AI lords below this healthy troop count focus on recovering instead of starting feud attacks.")]
        [SettingPropertyGroup("5. AI Aggression & Notifications", GroupOrder = 5)]
        public int MinTroopsForAiAggression { get; set; } = 35;

        [SettingPropertyBool("Popup Alert for Player Feuds, Executions & Eliminations", Order = 4, RequireRestart = false,
            HintText = "Shows an inquiry popup when your clan enters a Blood Feud, suffers/commits an execution, or eliminates a rival clan.")]
        [SettingPropertyGroup("5. AI Aggression & Notifications", GroupOrder = 5)]
        public bool ShowPlayerFeudPopup { get; set; } = true;

        [SettingPropertyBool("Show Global Feed Messages", Order = 5, RequireRestart = false,
            HintText = "Displays campaign log messages for AI clan wars, war score gains, ally support, raids, executions, and eliminations.")]
        [SettingPropertyGroup("5. AI Aggression & Notifications", GroupOrder = 5)]
        public bool ShowGlobalFeudMessages { get; set; } = true;

        [SettingPropertyBool("Enable F9 Blood Feud Ledger Hotkey", Order = 6, RequireRestart = false,
            HintText = "Press F9 on the campaign map for a quick popup summary of active feuds, war duration, and peace roll odds.")]
        [SettingPropertyGroup("5. AI Aggression & Notifications", GroupOrder = 5)]
        public bool EnableFeudLedgerHotkey { get; set; } = true;

        // ========================= BUILT-IN MCM PRESETS =========================

        public override IEnumerable<ISettingsPreset> GetBuiltInPresets()
        {
            // Yields MCM's built-in "Default" preset using the balanced property defaults above
            foreach (var preset in base.GetBuiltInPresets())
            {
                yield return preset;
            }

            // 1. Peaceful (Diplomacy, Alliances & Marriages, minimal autonomous map chaos)
            yield return new MemorySettingsPreset(Id, "peaceful", "Peaceful (Diplomacy & Alliances)", () => new ClanFeudSettings
            {
                EnableMod = true,
                EnableMapClanColors = true,
                FeudRelationThreshold = -85,
                AllyRelationThreshold = 25,
                IncludePlayerClan = true,
                AllowIndependentPlayerClan = true,
                IncludeRulerClans = false,
                IncludeMinorFactions = false,

                EnablePlayerHostileActions = true,
                AllowPlayerClanPartiesAutoHunt = false,
                AllowLordBattles = true,
                StrictLordPartyPriority = true,
                LordPartyHuntRangeMultiplier = 1.1f,
                AllowVillageRaids = false,
                AllowCaravanAttacks = false,
                AllowTownNotableCaravans = false,
                AllowVillagerAttacks = false,

                DailyInfluencePerAlly = 2.5f,
                RequestedSupportInfluenceAmount = 40,
                MinRelationForMarriage = 5,
                MarriageGiftGoldCost = 7500,
                BasePeaceGoldCost = 8000,
                EnableAiPeaceOffers = true,
                BasePeaceProposalChancePercent = 60,
                MinDaysBeforePeaceOffer = 2,
                MinWarScoreForAiPeaceOffer = 20,
                BaseAiPeaceReparationsGold = 8000,

                ExecutionChancePercent = 0,
                ExecutionGrudgePenalty = -20,
                PromptPlayerOnCapture = false,
                AllowExecutingRulers = false,
                ProtectMainHeroFromAiExecution = true,
                DailyDungeonExecutionRoll = false,
                ShowEliminationNotifications = true,
                RenownRewardOnClanElimination = 15,

                AiDetectionRadius = 22f,
                AiHourlyHuntChance = 25,
                MinTroopsForAiAggression = 55,
                ShowPlayerFeudPopup = true,
                ShowGlobalFeudMessages = false,
                EnableFeudLedgerHotkey = true
            });

            // 2. Chivalric Feuds (Active noble field duels, no raids/caravan looting, no AI executions)
            yield return new MemorySettingsPreset(Id, "chivalric", "Chivalric Feuds (Lord Duels Only)", () => new ClanFeudSettings
            {
                EnableMod = true,
                EnableMapClanColors = true,
                FeudRelationThreshold = -40,
                AllyRelationThreshold = 35,
                IncludePlayerClan = true,
                AllowIndependentPlayerClan = true,
                IncludeRulerClans = true,
                IncludeMinorFactions = false,

                EnablePlayerHostileActions = true,
                AllowPlayerClanPartiesAutoHunt = true,
                AllowLordBattles = true,
                StrictLordPartyPriority = true,
                LordPartyHuntRangeMultiplier = 1.8f,
                AllowVillageRaids = false,
                AllowCaravanAttacks = false,
                AllowTownNotableCaravans = false,
                AllowVillagerAttacks = false,

                DailyInfluencePerAlly = 2.0f,
                RequestedSupportInfluenceAmount = 30,
                MinRelationForMarriage = 15,
                MarriageGiftGoldCost = 12000,
                BasePeaceGoldCost = 15000,
                EnableAiPeaceOffers = true,
                BasePeaceProposalChancePercent = 35,
                MinDaysBeforePeaceOffer = 4,
                MinWarScoreForAiPeaceOffer = 30,
                BaseAiPeaceReparationsGold = 15000,

                ExecutionChancePercent = 0,
                ExecutionGrudgePenalty = -30,
                PromptPlayerOnCapture = true,
                AllowExecutingRulers = false,
                ProtectMainHeroFromAiExecution = true,
                DailyDungeonExecutionRoll = false,
                ShowEliminationNotifications = true,
                RenownRewardOnClanElimination = 25,

                AiDetectionRadius = 40f,
                AiHourlyHuntChance = 65,
                MinTroopsForAiAggression = 35,
                ShowPlayerFeudPopup = true,
                ShowGlobalFeudMessages = true,
                EnableFeudLedgerHotkey = true
            });

            // 3. Ruthless Vendetta (Gritty medieval feuds with raids, caravan ambushes, and frequent executions)
            yield return new MemorySettingsPreset(Id, "vendetta", "Ruthless Vendetta (Hard)", () => new ClanFeudSettings
            {
                EnableMod = true,
                EnableMapClanColors = true,
                FeudRelationThreshold = -35,
                AllyRelationThreshold = 50,
                IncludePlayerClan = true,
                AllowIndependentPlayerClan = true,
                IncludeRulerClans = true,
                IncludeMinorFactions = true,

                EnablePlayerHostileActions = true,
                AllowPlayerClanPartiesAutoHunt = true,
                AllowLordBattles = true,
                StrictLordPartyPriority = true,
                LordPartyHuntRangeMultiplier = 1.7f,
                AllowVillageRaids = true,
                AllowCaravanAttacks = true,
                AllowTownNotableCaravans = true,
                AllowVillagerAttacks = false,

                DailyInfluencePerAlly = 1.5f,
                RequestedSupportInfluenceAmount = 25,
                MinRelationForMarriage = 25,
                MarriageGiftGoldCost = 20000,
                BasePeaceGoldCost = 30000,
                EnableAiPeaceOffers = true,
                BasePeaceProposalChancePercent = 18,
                MinDaysBeforePeaceOffer = 10,
                MinWarScoreForAiPeaceOffer = 60,
                BaseAiPeaceReparationsGold = 20000,

                ExecutionChancePercent = 45,
                ExecutionGrudgePenalty = -45,
                PromptPlayerOnCapture = true,
                AllowExecutingRulers = true,
                ProtectMainHeroFromAiExecution = true,
                DailyDungeonExecutionRoll = false,
                ShowEliminationNotifications = true,
                RenownRewardOnClanElimination = 35,

                AiDetectionRadius = 48f,
                AiHourlyHuntChance = 75,
                MinTroopsForAiAggression = 25,
                ShowPlayerFeudPopup = true,
                ShowGlobalFeudMessages = true,
                EnableFeudLedgerHotkey = true
            });

            // 4. Hell (Hair-trigger wars, 80% executions + dungeon rolls, permadeath risk, total warfare)
            yield return new MemorySettingsPreset(Id, "hell", "Hell (Total Bloodbath)", () => new ClanFeudSettings
            {
                EnableMod = true,
                EnableMapClanColors = true,
                FeudRelationThreshold = -20,
                AllyRelationThreshold = 65,
                IncludePlayerClan = true,
                AllowIndependentPlayerClan = true,
                IncludeRulerClans = true,
                IncludeMinorFactions = true,

                EnablePlayerHostileActions = true,
                AllowPlayerClanPartiesAutoHunt = true,
                AllowLordBattles = true,
                StrictLordPartyPriority = true,
                LordPartyHuntRangeMultiplier = 2.2f,
                AllowVillageRaids = true,
                AllowCaravanAttacks = true,
                AllowTownNotableCaravans = true,
                AllowVillagerAttacks = true,

                DailyInfluencePerAlly = 3.0f,
                RequestedSupportInfluenceAmount = 50,
                MinRelationForMarriage = 35,
                MarriageGiftGoldCost = 30000,
                BasePeaceGoldCost = 50000,
                EnableAiPeaceOffers = true,
                BasePeaceProposalChancePercent = 10,
                MinDaysBeforePeaceOffer = 15,
                MinWarScoreForAiPeaceOffer = 90,
                BaseAiPeaceReparationsGold = 30000,

                ExecutionChancePercent = 80,
                ExecutionGrudgePenalty = -65,
                PromptPlayerOnCapture = true,
                AllowExecutingRulers = true,
                ProtectMainHeroFromAiExecution = false,
                DailyDungeonExecutionRoll = true,
                ShowEliminationNotifications = true,
                RenownRewardOnClanElimination = 50,

                AiDetectionRadius = 65f,
                AiHourlyHuntChance = 90,
                MinTroopsForAiAggression = 20,
                ShowPlayerFeudPopup = true,
                ShowGlobalFeudMessages = true,
                EnableFeudLedgerHotkey = true
            });
        }
    }
}