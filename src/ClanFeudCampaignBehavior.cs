using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;

namespace ClanBloodFeuds
{
    public class ClanFeudCampaignBehavior : CampaignBehaviorBase
    {
        internal static ClanFeudCampaignBehavior Instance { get; private set; }

        private sealed class ActiveHuntOrder
        {
            public MobileParty Hunter;
            public MobileParty TargetParty;
            public Settlement TargetVillage;
            public bool IsLordPriority;
            public CampaignTime ExpiresAt;
        }

        private sealed class PendingFeudExecution
        {
            public Hero Executer;
            public Hero Victim;
            public Clan ExecuterClan;
            public Clan VictimClan;
            public bool PromptPlayerChoice;
            public float DelaySeconds;
        }

        private sealed class PendingAiPeaceOffer
        {
            public Clan EnemyClan;
            public int WarScore;
            public int DaysAtWar;
            public int EffectiveRelation;
            public int RollChancePercent;
            public int OfferedGold;
        }

        private readonly Dictionary<MobileParty, ActiveHuntOrder> _activeHunts =
            new Dictionary<MobileParty, ActiveHuntOrder>();

        private readonly Dictionary<MobileParty, double> _recentAiAmbushHours =
            new Dictionary<MobileParty, double>();

        private readonly Dictionary<string, double> _recentClashLogHours =
            new Dictionary<string, double>();

        private readonly Dictionary<Hero, double> _recentCaptureRollHours =
            new Dictionary<Hero, double>();

        private readonly List<PendingFeudExecution> _pendingExecutions =
            new List<PendingFeudExecution>();

        private readonly HashSet<string> _announcedEliminations =
            new HashSet<string>();

        private readonly Dictionary<string, double> _allySupportCooldownDays =
            new Dictionary<string, double>();

        private readonly Dictionary<string, double> _peaceOfferCooldownDays =
            new Dictionary<string, double>();

        private PendingAiPeaceOffer _pendingPeaceOffer;

        private string _manualWarsSerialized = string.Empty;
        private string _allyCooldownsSerialized = string.Empty;
        private string _warScoresSerialized = string.Empty;
        private string _warStartDaysSerialized = string.Empty;
        private string _peaceCooldownsSerialized = string.Empty;

        private float _contactCheckAccumulator;
        private float _orderEnforceAccumulator;
        private bool _isRunningModExecution;
        private bool _playerPromptOpen;

        public ClanFeudCampaignBehavior()
        {
            Instance = this;
        }

        public override void RegisterEvents()
        {
            Instance = this;
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, OnDailyTick);
            CampaignEvents.TickEvent.AddNonSerializedListener(this, OnCampaignTick);
            CampaignEvents.MapEventEnded.AddNonSerializedListener(this, OnMapEventEnded);
            CampaignEvents.HeroRelationChanged.AddNonSerializedListener(this, OnHeroRelationChanged);
            CampaignEvents.HeroPrisonerTaken.AddNonSerializedListener(this, OnHeroPrisonerTaken);
            CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, OnHeroKilled);
            CampaignEvents.OnClanDestroyedEvent.AddNonSerializedListener(this, OnClanDestroyed);
        }

        // Syncs primitive string values so Bannerlord's SaveSystem requires no custom SaveableTypeDefiner
        public override void SyncData(IDataStore dataStore)
        {
            if (dataStore == null)
                return;

            if (dataStore.IsSaving)
            {
                _manualWarsSerialized = FeudManager.SerializeManualWars() ?? string.Empty;
                _allyCooldownsSerialized = SerializeCooldownDictionary(_allySupportCooldownDays) ?? string.Empty;
                _warScoresSerialized = FeudManager.SerializeWarScores() ?? string.Empty;
                _warStartDaysSerialized = FeudManager.SerializeWarStartDays() ?? string.Empty;
                _peaceCooldownsSerialized = SerializeCooldownDictionary(_peaceOfferCooldownDays) ?? string.Empty;
            }

            dataStore.SyncData("CBF_ManualWars_Str", ref _manualWarsSerialized);
            dataStore.SyncData("CBF_AllyCooldowns_Str", ref _allyCooldownsSerialized);
            dataStore.SyncData("CBF_WarScores_Str", ref _warScoresSerialized);
            dataStore.SyncData("CBF_WarStartDays_Str", ref _warStartDaysSerialized);
            dataStore.SyncData("CBF_PeaceCooldowns_Str", ref _peaceCooldownsSerialized);

            if (dataStore.IsLoading)
            {
                _manualWarsSerialized ??= string.Empty;
                _allyCooldownsSerialized ??= string.Empty;
                _warScoresSerialized ??= string.Empty;
                _warStartDaysSerialized ??= string.Empty;
                _peaceCooldownsSerialized ??= string.Empty;

                FeudManager.DeserializeManualWars(_manualWarsSerialized);
                DeserializeCooldownDictionary(_allyCooldownsSerialized, _allySupportCooldownDays);
                FeudManager.DeserializeWarScores(_warScoresSerialized);
                FeudManager.DeserializeWarStartDays(_warStartDaysSerialized);
                DeserializeCooldownDictionary(_peaceCooldownsSerialized, _peaceOfferCooldownDays);
            }
        }

        private static string SerializeCooldownDictionary(Dictionary<string, double> dict)
        {
            if (dict == null || dict.Count == 0)
                return string.Empty;

            double nowDays = Campaign.Current != null ? CampaignTime.Now.ToDays : 0.0;
            var sb = new StringBuilder();

            foreach (var kvp in dict)
            {
                if (string.IsNullOrEmpty(kvp.Key) || kvp.Value <= nowDays)
                    continue;

                string entry = kvp.Key + "=" + kvp.Value.ToString("F3", CultureInfo.InvariantCulture);
                if (sb.Length + entry.Length + 1 > 15000)
                    break;

                if (sb.Length > 0)
                    sb.Append(';');
                sb.Append(entry);
            }

            return sb.ToString();
        }

        private static void DeserializeCooldownDictionary(string raw, Dictionary<string, double> target)
        {
            target.Clear();
            if (string.IsNullOrEmpty(raw))
                return;

            string[] entries = raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < entries.Length; i++)
            {
                int eqIdx = entries[i].IndexOf('=');
                if (eqIdx <= 0 || eqIdx >= entries[i].Length - 1)
                    continue;

                string clanId = entries[i].Substring(0, eqIdx).Trim();
                string valStr = entries[i].Substring(eqIdx + 1).Trim();
                if (!string.IsNullOrEmpty(clanId) &&
                    double.TryParse(valStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double readyDay))
                {
                    target[clanId] = readyDay;
                }
            }
        }

        internal bool CanRequestAllySupport(Clan allyClan, out int daysRemaining)
        {
            daysRemaining = 0;
            if (allyClan == null || string.IsNullOrEmpty(allyClan.StringId))
                return false;

            if (_allySupportCooldownDays.TryGetValue(allyClan.StringId, out double readyAtDays))
            {
                double nowDays = CampaignTime.Now.ToDays;
                if (nowDays < readyAtDays)
                {
                    daysRemaining = Math.Max(1, (int)Math.Ceiling(readyAtDays - nowDays));
                    return false;
                }
            }

            return true;
        }

        internal bool RequestImmediateAllySupport(Clan allyClan)
        {
            if (allyClan == null || Clan.PlayerClan == null || !CanRequestAllySupport(allyClan, out _))
                return false;

            var settings = ClanFeudSettings.Get();
            if (FeudManager.GetStance(Clan.PlayerClan, allyClan) != ClanDiplomaticStance.Ally)
                return false;

            _allySupportCooldownDays[allyClan.StringId] = CampaignTime.Now.ToDays + 10.0;

            int amount = settings.RequestedSupportInfluenceAmount;
            ChangeClanInfluenceAction.Apply(Clan.PlayerClan, amount);

            if (Hero.MainHero != null && allyClan.Leader != null)
            {
                ChangeRelationAction.ApplyRelationChangeBetweenHeroes(Hero.MainHero, allyClan.Leader, -5, showQuickNotification: false);
            }

            InformationManager.DisplayMessage(new InformationMessage(
                $"[Clan Alliance] {allyClan.Name} sent diplomatic backing (+{amount} Influence)!",
                Color.FromUint(0xFFC98BFFu)));

            return true;
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            Instance = this;
            _announcedEliminations.Clear();
            _recentClashLogHours.Clear();
            _pendingPeaceOffer = null;
            HarmonyPatches.Install();
            RegisterDialogs(starter);
            RegisterGameMenus(starter);
            FeudManager.DeserializeManualWars(_manualWarsSerialized);
            FeudManager.DeserializeWarScores(_warScoresSerialized);
            FeudManager.DeserializeWarStartDays(_warStartDaysSerialized);
            FeudManager.RefreshAllFeuds(silent: true);
        }

        // ========================= WAR SCORE & DYNAMIC RANDOM PEACE PROPOSALS =========================

        private void OnMapEventEnded(MapEvent mapEvent)
        {
            if (mapEvent == null || Campaign.Current == null || !ClanFeudSettings.Get().EnableMod)
                return;

            if (mapEvent.WinningSide != BattleSideEnum.Attacker && mapEvent.WinningSide != BattleSideEnum.Defender)
                return;

            MapEventSide winSide = mapEvent.WinningSide == BattleSideEnum.Attacker ? mapEvent.AttackerSide : mapEvent.DefenderSide;
            MapEventSide loseSide = mapEvent.WinningSide == BattleSideEnum.Attacker ? mapEvent.DefenderSide : mapEvent.AttackerSide;

            PartyBase winLeader = winSide?.LeaderParty;
            PartyBase loseLeader = loseSide?.LeaderParty;
            if (winLeader == null || loseLeader == null)
                return;

            if ((winLeader.IsSettlement && winLeader.Settlement != null && winLeader.Settlement.IsFortification) ||
                (loseLeader.IsSettlement && loseLeader.Settlement != null && loseLeader.Settlement.IsFortification))
            {
                return;
            }

            Clan winClan = FeudManager.GetOwningClan(winLeader);
            Clan loseClan = FeudManager.GetOwningClan(loseLeader);
            if (winClan == null || loseClan == null || !FeudManager.AreClansFeuding(winClan, loseClan))
                return;

            if (HarmonyPatches.IsRealKingdomWar(winLeader.MapFaction, loseLeader.MapFaction))
                return;

            if (loseLeader.IsSettlement && loseLeader.Settlement != null && loseLeader.Settlement.IsVillage)
            {
                FeudManager.AddWarScore(winClan, loseClan, 20, $"Raided {loseLeader.Settlement.Name}");
            }
            else if (winLeader.IsSettlement && winLeader.Settlement != null && winLeader.Settlement.IsVillage)
            {
                FeudManager.AddWarScore(winClan, loseClan, 15, $"Defended {winLeader.Settlement.Name}");
            }
            else if (loseLeader.IsMobile && loseLeader.MobileParty != null)
            {
                MobileParty defeatedMp = loseLeader.MobileParty;
                if (defeatedMp.IsLordParty)
                    FeudManager.AddWarScore(winClan, loseClan, 25, $"Defeated {defeatedMp.Name}");
                else if (defeatedMp.IsCaravan)
                    FeudManager.AddWarScore(winClan, loseClan, 12, "Destroyed Caravan");
                else if (defeatedMp.IsVillager)
                    FeudManager.AddWarScore(winClan, loseClan, 6, "Routed Villagers");
                else
                    FeudManager.AddWarScore(winClan, loseClan, 10, "Battle Victory");
            }
        }

        private void EvaluateDailyAiPeaceOffers(ClanFeudSettings settings)
        {
            if (!settings.EnableAiPeaceOffers || settings.BasePeaceProposalChancePercent <= 0)
                return;

            var allFeuds = FeudManager.GetAllActiveFeuds().ToList();
            if (allFeuds.Count == 0)
                return;

            double nowDays = CampaignTime.Now.ToDays;

            for (int i = 0; i < allFeuds.Count; i++)
            {
                FeudRecord rec = allFeuds[i];
                if (rec?.ClanA == null || rec.ClanB == null || rec.ClanA.IsEliminated || rec.ClanB.IsEliminated)
                    continue;

                bool involvesPlayer = rec.ClanA == Clan.PlayerClan || rec.ClanB == Clan.PlayerClan;
                if (involvesPlayer)
                {
                    if (_pendingPeaceOffer != null || Clan.PlayerClan == null)
                        continue;

                    Clan enemy = rec.GetOpponent(Clan.PlayerClan);
                    if (enemy == null || enemy.IsEliminated || HarmonyPatches.IsRealKingdomWar(Clan.PlayerClan.MapFaction, enemy.MapFaction))
                        continue;

                    if (!string.IsNullOrEmpty(enemy.StringId) &&
                        _peaceOfferCooldownDays.TryGetValue(enemy.StringId, out double cooldownUntil) &&
                        nowDays < cooldownUntil)
                    {
                        continue;
                    }

                    int peaceChance = FeudManager.ComputeDailyPeaceOfferChance(
                        Clan.PlayerClan,
                        enemy,
                        out int daysAtWar,
                        out int effectiveRel,
                        out int scoreLead);

                    if (peaceChance <= 0)
                        continue;

                    if (MBRandom.RandomInt(100) < peaceChance)
                    {
                        _pendingPeaceOffer = new PendingAiPeaceOffer
                        {
                            EnemyClan = enemy,
                            WarScore = scoreLead,
                            DaysAtWar = daysAtWar,
                            EffectiveRelation = effectiveRel,
                            RollChancePercent = peaceChance,
                            OfferedGold = FeudManager.CalculateAiPeaceOfferGold(
                                enemy,
                                scoreLead,
                                daysAtWar,
                                effectiveRel,
                                applyRandomVariance: true)
                        };
                    }
                }
                else
                {
                    // AI-vs-AI Clan Wars use the same duration-vs-grudge formula so long losing feuds can settle organically
                    int scoreA = FeudManager.GetWarScoreFor(rec.ClanA, rec.ClanB);
                    if (scoreA == 0)
                        continue;

                    Clan winner = scoreA > 0 ? rec.ClanA : rec.ClanB;
                    Clan loser = scoreA > 0 ? rec.ClanB : rec.ClanA;

                    if (HarmonyPatches.IsRealKingdomWar(winner.MapFaction, loser.MapFaction))
                        continue;

                    int aiPeaceChance = FeudManager.ComputeDailyPeaceOfferChance(
                        winner,
                        loser,
                        out int aiDaysAtWar,
                        out int aiEffectiveRel,
                        out int aiLead);

                    if (aiPeaceChance <= 0)
                        continue;

                    if (MBRandom.RandomInt(100) < Math.Max(1, aiPeaceChance / 2))
                    {
                        int tribute = FeudManager.CalculateAiPeaceOfferGold(loser, aiLead, aiDaysAtWar, aiEffectiveRel, applyRandomVariance: true);
                        Hero loserLeader = loser.Leader;
                        Hero winnerLeader = winner.Leader;
                        if (loserLeader != null && winnerLeader != null && loserLeader.IsAlive && winnerLeader.IsAlive && loserLeader.Gold > 15000)
                        {
                            int affordable = Math.Min(tribute, (loserLeader.Gold - 10000) / 3);
                            if (affordable > 0)
                            {
                                GiveGoldAction.ApplyBetweenCharacters(loserLeader, winnerLeader, affordable, disableNotification: true);
                            }
                        }

                        FeudManager.MakePeaceBetweenClans(winner, loser);

                        if (settings.ShowGlobalFeudMessages)
                        {
                            InformationManager.DisplayMessage(new InformationMessage(
                                $"[Blood Feud] After {aiDaysAtWar} days at war, {loser.Name} paid reparations to {winner.Name} to end their clan war.",
                                Color.FromUint(0xFF9AC9A6u)));
                        }
                    }
                }
            }
        }

        private void ProcessPendingPeaceOffer()
        {
            if (_pendingPeaceOffer == null || _playerPromptOpen || Mission.Current != null || PlayerEncounter.Current != null)
                return;

            if (!(Game.Current?.GameStateManager?.ActiveState is MapState mapState) || mapState.AtMenu)
                return;

            PendingAiPeaceOffer offer = _pendingPeaceOffer;
            _pendingPeaceOffer = null;

            Clan enemy = offer.EnemyClan;
            if (enemy == null || enemy.IsEliminated || Clan.PlayerClan == null || !FeudManager.AreClansFeuding(Clan.PlayerClan, enemy))
                return;

            _playerPromptOpen = true;
            string realmName = enemy.Kingdom != null ? enemy.Kingdom.Name.ToString() : "Independent";
            string leaderName = enemy.Leader?.Name?.ToString() ?? enemy.Name.ToString();
            int gold = offer.OfferedGold;

            string introLine;
            if (offer.EffectiveRelation <= -80)
            {
                introLine =
                    $"Despite bitter hatred toward your house (Relation: {offer.EffectiveRelation}), {offer.DaysAtWar} days of losing battles have forced {leaderName} of {enemy.Name} ({realmName}) to offer blood-money for peace.";
            }
            else if (offer.DaysAtWar >= 20)
            {
                introLine =
                    $"Worn down after {offer.DaysAtWar} days of clan warfare, {leaderName} of {enemy.Name} ({realmName}) has sent an envoy seeking to end hostilities.";
            }
            else
            {
                introLine =
                    $"{leaderName} of {enemy.Name} ({realmName}) concedes the upper hand to your clan and has sent an envoy suing for peace.";
            }

            string body =
                $"{introLine}\n\n" +
                $"• Days at War: {offer.DaysAtWar} day(s)\n" +
                $"• Clan Relation / Grudge: {offer.EffectiveRelation}\n" +
                $"• Your Clan War Score: +{offer.WarScore}\n" +
                $"• Peace Proposal Roll: {offer.RollChancePercent}%\n" +
                $"• Reparations Offered: {gold} Denars\n\n" +
                $"Accepting transfers {gold} Denars to your treasury and ends the Clan War with {enemy.Name}.";

            InformationManager.ShowInquiry(new InquiryData(
                $"Clan War Peace Proposal — {enemy.Name}",
                body,
                true,
                true,
                $"Accept ({gold}d)",
                "Reject — Fight On!",
                () =>
                {
                    _playerPromptOpen = false;
                    AcceptAiPeaceOffer(enemy, gold);
                },
                () =>
                {
                    _playerPromptOpen = false;
                    if (!string.IsNullOrEmpty(enemy.StringId))
                    {
                        // Deeper hatred makes a snubbed enemy wait longer (5..9 days) before sending another envoy
                        double retryCooldown = 5.0 + Math.Max(0, (-offer.EffectiveRelation - 40) / 15);
                        _peaceOfferCooldownDays[enemy.StringId] = CampaignTime.Now.ToDays + retryCooldown;
                    }
                    InformationManager.DisplayMessage(new InformationMessage(
                        $"[Clan War] Rejected peace proposal from {enemy.Name}. The blood feud continues!",
                        Color.FromUint(0xFFFF8C1Au)));
                }));
        }

        private static void AcceptAiPeaceOffer(Clan enemyClan, int goldOffer)
        {
            if (enemyClan == null || Clan.PlayerClan == null || Hero.MainHero == null)
                return;

            if (goldOffer > 0)
            {
                Hero enemyLeader = enemyClan.Leader;
                int fromLeader = 0;

                if (enemyLeader != null && enemyLeader.IsAlive && enemyLeader.Gold > 10000)
                {
                    fromLeader = Math.Min(goldOffer, (enemyLeader.Gold - 10000) / 2);
                    if (fromLeader > 0)
                    {
                        GiveGoldAction.ApplyBetweenCharacters(enemyLeader, Hero.MainHero, fromLeader, disableNotification: true);
                    }
                }

                int remainder = goldOffer - fromLeader;
                if (remainder > 0)
                {
                    GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, remainder, disableNotification: true);
                }
            }

            FeudManager.MakePeaceBetweenClans(Clan.PlayerClan, enemyClan);

            InformationManager.DisplayMessage(new InformationMessage(
                $"[Clan Peace] {enemyClan.Name} paid {goldOffer} Denars in war reparations to {Clan.PlayerClan.Name}!",
                Color.FromUint(0xFF4EC978u)));
        }

        private void OnDailyTick()
        {
            var settings = ClanFeudSettings.Get();
            FeudManager.RefreshAllFeuds(silent: false);

            if (settings.EnableMod && settings.DailyInfluencePerAlly > 0f && Clan.PlayerClan != null)
            {
                List<Clan> allies = FeudManager.GetPlayerAlliedClans();
                if (allies.Count > 0)
                {
                    float totalSupport = allies.Count * settings.DailyInfluencePerAlly;
                    ChangeClanInfluenceAction.Apply(Clan.PlayerClan, totalSupport);

                    if (settings.ShowGlobalFeudMessages)
                    {
                        InformationManager.DisplayMessage(new InformationMessage(
                            $"[Clan Allies] Received +{totalSupport:0.0} Influence in diplomatic support from {allies.Count} allied clan(s).",
                            Color.FromUint(0xFFC98BFFu)));
                    }
                }
            }

            double nowHours = CampaignTime.Now.ToHours;
            if (_recentCaptureRollHours.Count > 0)
            {
                var staleHeroes = _recentCaptureRollHours
                    .Where(kvp => kvp.Key == null || !kvp.Key.IsAlive || (nowHours - kvp.Value) > 12.0)
                    .Select(kvp => kvp.Key)
                    .ToList();
                for (int i = 0; i < staleHeroes.Count; i++)
                    _recentCaptureRollHours.Remove(staleHeroes[i]);
            }

            if (_recentAiAmbushHours.Count > 0)
            {
                var staleParties = _recentAiAmbushHours
                    .Where(kvp => kvp.Key == null || !kvp.Key.IsActive || (nowHours - kvp.Value) > 2.0)
                    .Select(kvp => kvp.Key)
                    .ToList();
                for (int i = 0; i < staleParties.Count; i++)
                    _recentAiAmbushHours.Remove(staleParties[i]);
            }

            if (_recentClashLogHours.Count > 0)
            {
                var staleClashKeys = _recentClashLogHours
                    .Where(kvp => (nowHours - kvp.Value) > 4.0)
                    .Select(kvp => kvp.Key)
                    .ToList();
                for (int i = 0; i < staleClashKeys.Count; i++)
                    _recentClashLogHours.Remove(staleClashKeys[i]);
            }

            if (settings.EnableMod)
            {
                EvaluateDailyAiPeaceOffers(settings);

                if (settings.DailyDungeonExecutionRoll && settings.ExecutionChancePercent > 0)
                {
                    EvaluateHeldDungeonPrisoners(settings);
                }
            }
        }

        private void OnHeroRelationChanged(
            Hero effectiveHero,
            Hero effectiveHeroGainedRelationWith,
            int relationChange,
            bool showNotification,
            ChangeRelationAction.ChangeRelationDetail detail,
            Hero originalHero,
            Hero originalGainedRelationWith)
        {
            if (_isRunningModExecution)
                return;

            Clan c1 = effectiveHero?.Clan ?? originalHero?.Clan;
            Clan c2 = effectiveHeroGainedRelationWith?.Clan ?? originalGainedRelationWith?.Clan;
            if (c1 != null && c2 != null && c1 != c2)
            {
                FeudManager.EvaluateSingleClanPair(c1, c2);
            }
        }

        // ========================= EXECUTIONS & CLAN ELIMINATION =========================

        private void OnHeroPrisonerTaken(PartyBase capturer, Hero prisoner)
        {
            NotifyFeudCapture(capturer, prisoner);
        }

        internal void NotifyFeudCapture(PartyBase capturer, Hero prisoner)
        {
            var settings = ClanFeudSettings.Get();
            if (!settings.EnableMod || capturer == null || prisoner == null || !prisoner.IsAlive || prisoner.IsChild)
                return;

            if (!FeudManager.IsEligibleFeudHero(prisoner))
                return;

            Clan capturerClan = FeudManager.GetOwningClan(capturer);
            Clan prisonerClan = prisoner.Clan;
            if (capturerClan == null || prisonerClan == null || !FeudManager.AreClansFeuding(capturerClan, prisonerClan))
                return;

            double nowHours = CampaignTime.Now.ToHours;
            if (_recentCaptureRollHours.TryGetValue(prisoner, out double lastHours) && (nowHours - lastHours) < 0.5)
                return;
            _recentCaptureRollHours[prisoner] = nowHours;

            if (!HarmonyPatches.IsRealKingdomWar(capturer.MapFaction, prisonerClan.MapFaction))
            {
                FeudManager.AddWarScore(capturerClan, prisonerClan, 15, $"Captured {prisoner.Name}");
            }

            if (!CanVictimBeExecutedInFeud(prisoner, settings))
                return;

            Hero executer = ResolveExecuterHero(capturer, capturerClan);
            if (executer == null)
                return;

            if (capturer == PartyBase.MainParty && settings.PromptPlayerOnCapture)
            {
                QueueExecution(executer, prisoner, capturerClan, prisonerClan, promptPlayer: true, delaySeconds: 0.5f);
                return;
            }

            if (settings.ExecutionChancePercent <= 0)
                return;

            if (MBRandom.RandomInt(100) < settings.ExecutionChancePercent)
            {
                QueueExecution(executer, prisoner, capturerClan, prisonerClan, promptPlayer: false, delaySeconds: 0.4f);
            }
        }

        private void EvaluateHeldDungeonPrisoners(ClanFeudSettings settings)
        {
            foreach (Hero prisoner in Hero.AllAliveHeroes)
            {
                if (prisoner == null || !prisoner.IsPrisoner || prisoner.PartyBelongedToAsPrisoner == null)
                    continue;

                PartyBase capturer = prisoner.PartyBelongedToAsPrisoner;
                if (capturer == PartyBase.MainParty)
                    continue;

                if (!FeudManager.IsEligibleFeudHero(prisoner) || !CanVictimBeExecutedInFeud(prisoner, settings))
                    continue;

                Clan capturerClan = FeudManager.GetOwningClan(capturer);
                Clan prisonerClan = prisoner.Clan;
                if (capturerClan == null || prisonerClan == null || !FeudManager.AreClansFeuding(capturerClan, prisonerClan))
                    continue;

                Hero executer = ResolveExecuterHero(capturer, capturerClan);
                if (executer == null)
                    continue;

                if (MBRandom.RandomInt(100) < settings.ExecutionChancePercent)
                {
                    QueueExecution(executer, prisoner, capturerClan, prisonerClan, promptPlayer: false, delaySeconds: 0.25f);
                }
            }
        }

        private static bool CanVictimBeExecutedInFeud(Hero prisoner, ClanFeudSettings settings)
        {
            if (prisoner == null || !prisoner.IsAlive || prisoner.IsChild || prisoner.Clan == null)
                return false;

            if (prisoner == Hero.MainHero && settings.ProtectMainHeroFromAiExecution)
                return false;

            bool isRuler = prisoner.Clan.Kingdom != null && prisoner.Clan.Kingdom.Leader == prisoner;
            if (isRuler && !settings.AllowExecutingRulers)
                return false;

            return true;
        }

        private static Hero ResolveExecuterHero(PartyBase capturer, Clan capturerClan)
        {
            Hero leader = capturer?.LeaderHero;
            if (leader != null && leader.IsAlive && leader.Clan != null)
                return leader;

            Hero clanLeader = capturerClan?.Leader;
            if (clanLeader != null && clanLeader.IsAlive && clanLeader.Clan != null)
                return clanLeader;

            return null;
        }

        private void QueueExecution(
            Hero executer,
            Hero victim,
            Clan executerClan,
            Clan victimClan,
            bool promptPlayer,
            float delaySeconds)
        {
            for (int i = 0; i < _pendingExecutions.Count; i++)
            {
                if (_pendingExecutions[i].Victim == victim)
                    return;
            }

            _pendingExecutions.Add(new PendingFeudExecution
            {
                Executer = executer,
                Victim = victim,
                ExecuterClan = executerClan,
                VictimClan = victimClan,
                PromptPlayerChoice = promptPlayer,
                DelaySeconds = delaySeconds
            });
        }

        private void ProcessPendingExecutions(float dt)
        {
            if (_pendingExecutions.Count == 0 || Mission.Current != null)
                return;

            for (int i = _pendingExecutions.Count - 1; i >= 0; i--)
            {
                PendingFeudExecution item = _pendingExecutions[i];
                if (item.Victim == null || !item.Victim.IsAlive || item.Executer == null || !item.Executer.IsAlive)
                {
                    _pendingExecutions.RemoveAt(i);
                    continue;
                }

                item.DelaySeconds -= dt;
                if (item.DelaySeconds > 0f)
                    continue;

                if (item.Victim.PartyBelongedTo?.MapEvent != null || item.Executer.PartyBelongedTo?.MapEvent != null)
                    continue;

                if (item.PromptPlayerChoice)
                {
                    if (_playerPromptOpen ||
                        PlayerEncounter.Current != null ||
                        !(Game.Current?.GameStateManager?.ActiveState is MapState mapState) ||
                        mapState.AtMenu)
                    {
                        continue;
                    }

                    _pendingExecutions.RemoveAt(i);
                    if (item.Victim.IsPrisoner && item.Victim.PartyBelongedToAsPrisoner == PartyBase.MainParty)
                    {
                        ShowPlayerCaptureExecutionPrompt(item);
                    }
                    continue;
                }

                if (PlayerEncounter.Current != null && (item.VictimClan == Clan.PlayerClan || item.ExecuterClan == Clan.PlayerClan))
                    continue;

                _pendingExecutions.RemoveAt(i);
                PerformFeudExecution(item.Victim, item.VictimClan, item.Executer, item.ExecuterClan, showPopupForPlayer: true);
            }
        }

        private void ShowPlayerCaptureExecutionPrompt(PendingFeudExecution item)
        {
            _playerPromptOpen = true;
            var settings = ClanFeudSettings.Get();
            int penalty = -Math.Abs(settings.ExecutionGrudgePenalty);

            string body =
                $"{item.Victim.Name} of {item.VictimClan.Name} is now your prisoner!\n\n" +
                $"Because your clans are at Clan War, you may execute them immediately (+35 War Score).\n" +
                $"Doing so inflicts an additional {penalty} relation grudge across surviving lords of {item.VictimClan.Name}, making them less willing to ask for peace early.";

            InformationManager.ShowInquiry(new InquiryData(
                "Clan War — Execute Captured Rival?",
                body,
                true,
                true,
                "Execute!",
                "Spare for Now",
                () =>
                {
                    _playerPromptOpen = false;
                    PerformFeudExecution(item.Victim, item.VictimClan, Hero.MainHero, Clan.PlayerClan, showPopupForPlayer: false);
                },
                () =>
                {
                    _playerPromptOpen = false;
                }));
        }

        private void PerformFeudExecution(
            Hero victim,
            Clan victimClan,
            Hero executer,
            Clan executerClan,
            bool showPopupForPlayer)
        {
            if (victim == null || !victim.IsAlive || executer == null || !executer.IsAlive)
                return;

            var settings = ClanFeudSettings.Get();
            int penalty = -Math.Abs(settings.ExecutionGrudgePenalty);
            string victimName = victim.Name?.ToString() ?? "Unknown Lord";
            string executerName = executer.Name?.ToString() ?? "Unknown Lord";
            string victimClanName = victimClan?.Name?.ToString() ?? "Unknown Clan";
            string executerClanName = executerClan?.Name?.ToString() ?? "Unknown Clan";

            List<Clan> preDeathOpponents = FeudManager.GetFeudingOpponents(victimClan);
            bool wasPlayerAlly = Clan.PlayerClan != null &&
                                 FeudManager.GetStance(Clan.PlayerClan, victimClan) == ClanDiplomaticStance.Ally;

            bool killed;
            _isRunningModExecution = true;
            try
            {
                using (FeudActionScope.Enter())
                {
                    killed = CompatHelper.ExecuteHero(victim, executer);
                }

                if (killed)
                {
                    FeudManager.ApplyExecutionClanGrudge(victim, victimClan, executer, executerClan);
                }
            }
            finally
            {
                _isRunningModExecution = false;
            }

            if (!killed)
                return;

            FeudManager.AddWarScore(executerClan, victimClan, 35, $"Executed {victimName}");

            bool eliminated = CheckAndNotifyClanElimination(
                victimClan,
                victim,
                executer,
                preDeathOpponents,
                wasPlayerAlly);

            bool involvesPlayer = victimClan == Clan.PlayerClan || executerClan == Clan.PlayerClan;
            if (involvesPlayer || settings.ShowGlobalFeudMessages)
            {
                uint color = involvesPlayer ? 0xFFD92B2Bu : 0xFFE07030u;
                string log = $"[Blood Feud Execution] {executerName} ({executerClanName}) executed {victimName} ({victimClanName})! Clan grudge deepened ({penalty} relation).";
                InformationManager.DisplayMessage(new InformationMessage(log, Color.FromUint(color)));
            }

            if (!eliminated && involvesPlayer && showPopupForPlayer && settings.ShowPlayerFeudPopup)
            {
                string title = victimClan == Clan.PlayerClan
                    ? "Clan Member Executed in Blood Feud!"
                    : "Rival Executed in Blood Feud!";

                string desc = victimClan == Clan.PlayerClan
                    ? $"{executerName} of {executerClanName} has executed {victimName}!\n\nThe blood debt between {Clan.PlayerClan.Name} and {executerClanName} has deepened ({penalty} relation)."
                    : $"{executerName} of your clan has executed captured rival {victimName} of {victimClanName}!\n\n{victimClanName}'s hatred toward your clan has deepened ({penalty} relation).";

                InformationManager.ShowInquiry(new InquiryData(
                    title,
                    desc,
                    true,
                    false,
                    "Vengeance!",
                    null,
                    null,
                    null));
            }
        }

        private void OnHeroKilled(
            Hero victim,
            Hero killer,
            KillCharacterAction.KillCharacterActionDetail detail,
            bool showNotification)
        {
            if (_isRunningModExecution)
                return;

            Clan victimClan = victim?.Clan;
            if (victimClan == null)
                return;

            var settings = ClanFeudSettings.Get();
            List<Clan> preDeathOpponents = FeudManager.GetFeudingOpponents(victimClan);
            bool wasPlayerAlly = Clan.PlayerClan != null &&
                                 victimClan != Clan.PlayerClan &&
                                 !preDeathOpponents.Contains(Clan.PlayerClan) &&
                                 FeudManager.GetLeaderRelation(Clan.PlayerClan, victimClan) >= settings.AllyRelationThreshold;

            if (killer?.Clan != null && killer.Clan != victimClan && settings.EnableMod)
            {
                if (detail == KillCharacterAction.KillCharacterActionDetail.Executed &&
                    FeudManager.IsPairAllowed(victimClan, killer.Clan, settings))
                {
                    FeudManager.ApplyExecutionClanGrudge(victim, victimClan, killer, killer.Clan);
                    if (!preDeathOpponents.Contains(killer.Clan))
                        preDeathOpponents.Add(killer.Clan);
                }

                if (FeudManager.AreClansFeuding(killer.Clan, victimClan) &&
                    !HarmonyPatches.IsRealKingdomWar(killer.Clan.MapFaction, victimClan.MapFaction))
                {
                    FeudManager.AddWarScore(killer.Clan, victimClan, 35, $"Slain {victim.Name}");
                }
            }

            CheckAndNotifyClanElimination(victimClan, victim, killer, preDeathOpponents, wasPlayerAlly);
            FeudManager.RefreshAllFeuds(silent: false);
        }

        private void OnClanDestroyed(Clan destroyedClan)
        {
            if (destroyedClan == null)
                return;

            List<Clan> preDestroyOpponents = FeudManager.GetFeudingOpponents(destroyedClan);
            bool wasPlayerAlly = Clan.PlayerClan != null &&
                                 destroyedClan != Clan.PlayerClan &&
                                 !preDestroyOpponents.Contains(Clan.PlayerClan) &&
                                 FeudManager.GetLeaderRelation(Clan.PlayerClan, destroyedClan) >= ClanFeudSettings.Get().AllyRelationThreshold;

            CheckAndNotifyClanElimination(destroyedClan, destroyedClan.Leader, null, preDestroyOpponents, wasPlayerAlly);

            FeudManager.RemoveDestroyedClanRecords(destroyedClan);
            if (!string.IsNullOrEmpty(destroyedClan.StringId))
            {
                _allySupportCooldownDays.Remove(destroyedClan.StringId);
                _peaceOfferCooldownDays.Remove(destroyedClan.StringId);
            }
        }

        private bool CheckAndNotifyClanElimination(
            Clan victimClan,
            Hero fallenHero,
            Hero killerHero,
            List<Clan> feudOpponents,
            bool wasPlayerAlly)
        {
            var settings = ClanFeudSettings.Get();
            if (!settings.EnableMod ||
                !settings.ShowEliminationNotifications ||
                victimClan == null ||
                victimClan == Clan.PlayerClan)
            {
                return false;
            }

            string clanId = victimClan.StringId ?? victimClan.Name?.ToString() ?? "";
            if (string.IsNullOrEmpty(clanId) || _announcedEliminations.Contains(clanId))
                return false;

            bool hasSurvivingAdultLord = Hero.AllAliveHeroes.Any(h =>
                h != null &&
                h != fallenHero &&
                h.IsAlive &&
                h.Clan == victimClan &&
                !h.IsChild &&
                (h.IsLord || h == victimClan.Leader));

            if (!victimClan.IsEliminated && hasSurvivingAdultLord)
                return false;

            bool wasPlayerEnemy = Clan.PlayerClan != null &&
                                  ((feudOpponents != null && feudOpponents.Contains(Clan.PlayerClan)) ||
                                   FeudManager.IsManualWarPair(Clan.PlayerClan, victimClan));

            bool hadAnyAiFeud = feudOpponents != null && feudOpponents.Count > 0;
            if (!wasPlayerEnemy && !wasPlayerAlly && !hadAnyAiFeud)
                return false;

            _announcedEliminations.Add(clanId);

            string clanName = victimClan.Name?.ToString() ?? "Unknown Clan";
            string realmName = victimClan.Kingdom != null ? victimClan.Kingdom.Name.ToString() : "Independent";
            string fallenName = fallenHero?.Name?.ToString();
            Clan killerClan = killerHero?.Clan;

            if (wasPlayerEnemy)
            {
                bool playerDealtFinalBlow = killerClan == Clan.PlayerClan;
                int renownBonus = playerDealtFinalBlow ? Math.Max(0, settings.RenownRewardOnClanElimination) : 0;
                if (renownBonus > 0 && Clan.PlayerClan != null)
                {
                    Clan.PlayerClan.AddRenown(renownBonus, shouldNotify: true);
                }

                string feedText = !string.IsNullOrEmpty(fallenName)
                    ? $"[Clan War Victory] With the fall of {fallenName}, enemy house {clanName} ({realmName}) has no adult lords left to oppose {Clan.PlayerClan.Name}!"
                    : $"[Clan War Victory] Enemy house {clanName} ({realmName}) has been eliminated!";

                InformationManager.DisplayMessage(new InformationMessage(feedText, Color.FromUint(0xFFF0B429u)));

                if (settings.ShowPlayerFeudPopup)
                {
                    var sb = new StringBuilder();
                    if (!string.IsNullOrEmpty(fallenName))
                        sb.AppendLine($"{fallenName}, the last adult lord of {clanName} ({realmName}), has fallen.");
                    else
                        sb.AppendLine($"{clanName} ({realmName}) has been extinguished.");

                    if (killerHero != null)
                        sb.AppendLine($"Final Blow: {killerHero.Name} ({killerClan?.Name})");

                    sb.AppendLine();
                    sb.AppendLine($"Their Clan War against {Clan.PlayerClan.Name} is over.");
                    if (renownBonus > 0)
                        sb.AppendLine($"Victory Renown Awarded: +{renownBonus} Renown");

                    InformationManager.ShowInquiry(new InquiryData(
                        "Enemy Clan Eliminated!",
                        sb.ToString(),
                        true,
                        false,
                        "Victory!",
                        null,
                        null,
                        null));
                }

                return true;
            }

            if (wasPlayerAlly)
            {
                string feedText = !string.IsNullOrEmpty(fallenName)
                    ? $"[Clan Alliance Lost] Your allied house {clanName} ({realmName}) has lost its last adult lord ({fallenName})!"
                    : $"[Clan Alliance Lost] Your allied house {clanName} ({realmName}) has been eliminated!";

                InformationManager.DisplayMessage(new InformationMessage(feedText, Color.FromUint(0xFFE07030u)));

                if (settings.ShowPlayerFeudPopup)
                {
                    InformationManager.ShowInquiry(new InquiryData(
                        "Allied Clan Eliminated",
                        $"{clanName} ({realmName}), an allied house supporting {Clan.PlayerClan?.Name}, has lost its last adult lord and can no longer send diplomatic Influence support.",
                        true,
                        false,
                        "Understood",
                        null,
                        null,
                        null));
                }

                return true;
            }

            if (settings.ShowGlobalFeudMessages && feudOpponents != null && feudOpponents.Count > 0)
            {
                Clan rival = killerClan != null && feudOpponents.Contains(killerClan)
                    ? killerClan
                    : feudOpponents[0];

                string feedText = !string.IsNullOrEmpty(fallenName)
                    ? $"[Blood Feud] {clanName} ({realmName}) has lost its last adult lord ({fallenName}) during its clan war with {rival?.Name}!"
                    : $"[Blood Feud] {clanName} ({realmName}) has been eliminated during its clan war with {rival?.Name}!";

                InformationManager.DisplayMessage(new InformationMessage(feedText, Color.FromUint(0xFFD98A3Cu)));
                return true;
            }

            return false;
        }

        // ========================= 3-TIER PARTY ORDER PRIORITY & AI TARGETING =========================
        // Priority 1: Leader Orders (Army, Escort/Follow, Hold/GoToPoint/PatrolPoint, Defensive Objective, Settlement Visits, PartyAI Controls Orders)
        // Priority 2: Kingdom Wars (Any active formal war against a Kingdom, Rebellion, or fief-owning Realm)
        // Priority 3: Clan Wars (When Priority 1 and Priority 2 are clear)

        private static bool HasHigherPriorityDuty(
            MobileParty party,
            Clan partyClan,
            ClanFeudSettings settings,
            ActiveHuntOrder activeOrder)
        {
            if (party == null || partyClan == null)
                return true;

            bool isPlayerClanParty = partyClan == Clan.PlayerClan;
            if (isPlayerClanParty && !settings.AllowPlayerClanPartiesAutoHunt)
                return true;

            // --- PRIORITY 1: LEADER ORDERS ---
            if (party.Army != null || party.AttachedTo != null)
                return true;

            if (party.TargetParty != null && party.TargetParty.Army != null && party.MapFaction == party.TargetParty.MapFaction)
                return true;

            if (party.ShortTermTargetParty != null && party.ShortTermTargetParty.Army != null && party.MapFaction == party.ShortTermTargetParty.MapFaction)
                return true;

            if (party.Ai != null && party.Ai.DoNotMakeNewDecisions)
                return true;

            if (CompatHelper.IsPartyObjectiveDefensive(party))
                return true;

            if (CompatHelper.HasPartyAiControlsLeaderOrder(party))
                return true;

            if (party.DefaultBehavior == AiBehavior.EscortParty || party.ShortTermBehavior == AiBehavior.EscortParty)
                return true;

            if (MobileParty.MainParty != null &&
                (party.TargetParty == MobileParty.MainParty || party.ShortTermTargetParty == MobileParty.MainParty))
            {
                return true;
            }

            MobileParty clanLeaderParty = partyClan.Leader?.PartyBelongedTo;
            if (clanLeaderParty != null && clanLeaderParty != party &&
                (party.TargetParty == clanLeaderParty || party.ShortTermTargetParty == clanLeaderParty))
            {
                return true;
            }

            if (party.DefaultBehavior == AiBehavior.GoToPoint ||
                party.ShortTermBehavior == AiBehavior.GoToPoint ||
                (party.DefaultBehavior == AiBehavior.PatrolAroundPoint && party.TargetSettlement == null) ||
                party.DefaultBehavior == AiBehavior.Hold ||
                party.DefaultBehavior == AiBehavior.BesiegeSettlement ||
                party.DefaultBehavior == AiBehavior.DefendSettlement)
            {
                return true;
            }

            if (party.DefaultBehavior == AiBehavior.RaidSettlement &&
                (activeOrder == null || activeOrder.TargetVillage == null || party.TargetSettlement != activeOrder.TargetVillage))
            {
                return true;
            }

            if (isPlayerClanParty)
            {
                if (party.DefaultBehavior == AiBehavior.GoToSettlement)
                    return true;

                if (activeOrder != null)
                {
                    bool onOurTarget =
                        (activeOrder.TargetParty != null &&
                         (party.TargetParty == activeOrder.TargetParty || party.ShortTermTargetParty == activeOrder.TargetParty)) ||
                        (activeOrder.TargetVillage != null &&
                         (party.TargetSettlement == activeOrder.TargetVillage || party.ShortTermTargetSettlement == activeOrder.TargetVillage));

                    bool idleRoutinePatrol =
                        (party.DefaultBehavior == AiBehavior.PatrolAroundPoint && party.TargetSettlement != null) ||
                        party.DefaultBehavior == AiBehavior.None;

                    if (!onOurTarget && !idleRoutinePatrol)
                        return true;
                }
            }

            // --- PRIORITY 2: KINGDOM WARS ---
            if (FeudManager.IsFactionInAnyRealKingdomWar(party.MapFaction))
                return true;

            if (party.ShortTermBehavior == AiBehavior.EngageParty &&
                party.ShortTermTargetParty != null &&
                (activeOrder == null || party.ShortTermTargetParty != activeOrder.TargetParty) &&
                HarmonyPatches.IsRealKingdomWar(party.MapFaction, party.ShortTermTargetParty.MapFaction))
            {
                return true;
            }

            return false;
        }

        private void OnHourlyTick()
        {
            var settings = ClanFeudSettings.Get();
            if (!settings.EnableMod)
            {
                _activeHunts.Clear();
                return;
            }

            HarmonyPatches.Install();

            FeudManager.RefreshAllFeuds(silent: false);
            CleanupExpiredHunts(settings);

            if (FeudManager.GetAllActiveFeuds().Count == 0)
                return;

            float baseRadius = settings.AiDetectionRadius;
            float secondaryRadiusSq = baseRadius * baseRadius;
            float lordRadius = baseRadius * Math.Max(1.0f, settings.LordPartyHuntRangeMultiplier);
            float lordRadiusSq = lordRadius * lordRadius;

            for (int i = 0; i < MobileParty.All.Count; i++)
            {
                MobileParty hunter = MobileParty.All[i];
                if (!IsEligibleAiHunter(hunter, settings))
                    continue;

                Clan hunterClan = FeudManager.GetOwningClan(hunter);
                if (!FeudManager.HasAnyFeud(hunterClan))
                    continue;

                if (_activeHunts.TryGetValue(hunter, out var existing) && IsHuntOrderStillValid(existing, settings))
                {
                    if (!existing.IsLordPriority &&
                        settings.StrictLordPartyPriority &&
                        settings.AllowLordBattles &&
                        TryAssignPrimaryLordTarget(hunter, hunterClan, lordRadiusSq))
                    {
                        continue;
                    }

                    ReissueMoveOrder(existing);
                    continue;
                }

                if (MBRandom.RandomInt(100) >= settings.AiHourlyHuntChance)
                    continue;

                TryAssignFeudTarget(hunter, hunterClan, lordRadiusSq, secondaryRadiusSq, settings);
            }
        }

        private void TryAssignFeudTarget(
            MobileParty hunter,
            Clan hunterClan,
            float lordRadiusSq,
            float secondaryRadiusSq,
            ClanFeudSettings settings)
        {
            if (settings.StrictLordPartyPriority)
            {
                if (TryAssignPrimaryLordTarget(hunter, hunterClan, lordRadiusSq))
                    return;

                TryAssignOptionalSecondaryTarget(hunter, hunterClan, secondaryRadiusSq, settings, includeLordParties: false);
                return;
            }

            TryAssignOptionalSecondaryTarget(hunter, hunterClan, secondaryRadiusSq, settings, includeLordParties: settings.AllowLordBattles);
        }

        private bool TryAssignPrimaryLordTarget(
            MobileParty hunter,
            Clan hunterClan,
            float lordRadiusSq)
        {
            if (!ClanFeudSettings.Get().AllowLordBattles)
                return false;

            Vec2 hunterPos = CompatHelper.GetPosition2D(hunter);
            float hunterStrength = Math.Max(1f, CompatHelper.GetPartyStrength(hunter.Party));

            MobileParty bestEnemyLordParty = null;
            float bestScore = 0f;

            for (int i = 0; i < MobileParty.All.Count; i++)
            {
                MobileParty candidate = MobileParty.All[i];
                if (candidate == null ||
                    !candidate.IsActive ||
                    !candidate.IsLordParty ||
                    candidate == hunter ||
                    candidate.CurrentSettlement != null ||
                    candidate.SiegeEvent != null ||
                    candidate.Army != null ||
                    candidate.AttachedTo != null)
                {
                    continue;
                }

                if (candidate.MapEvent != null)
                {
                    if (candidate == MobileParty.MainParty ||
                        candidate.MapEvent == MobileParty.MainParty?.MapEvent ||
                        !candidate.MapEvent.HasTroopsOnBothSides() ||
                        !HarmonyPatches.IsPeacetimeFeudMapEvent(candidate.MapEvent, out _, out _, out _, out _))
                    {
                        continue;
                    }
                }

                if (CompatHelper.IsQuestParty(candidate))
                    continue;

                Clan candClan = FeudManager.GetOwningClan(candidate);
                if (!FeudManager.AreClansFeuding(hunterClan, candClan))
                    continue;

                float distSq = CompatHelper.DistanceSquared(hunterPos, CompatHelper.GetPosition2D(candidate));
                if (distSq > lordRadiusSq)
                    continue;

                float candStrength = Math.Max(1f, CompatHelper.GetPartyStrength(candidate.Party));
                if (candidate.MapEvent == null && hunterStrength < candStrength * 0.80f)
                    continue;

                float dist = (float)Math.Sqrt(distSq) + 1f;
                float score = 300f / dist;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestEnemyLordParty = candidate;
                }
            }

            if (bestEnemyLordParty != null && CompatHelper.OrderEngageParty(hunter, bestEnemyLordParty))
            {
                _activeHunts[hunter] = new ActiveHuntOrder
                {
                    Hunter = hunter,
                    TargetParty = bestEnemyLordParty,
                    IsLordPriority = true,
                    ExpiresAt = CampaignTime.HoursFromNow(5f)
                };
                return true;
            }

            return false;
        }

        private void TryAssignOptionalSecondaryTarget(
            MobileParty hunter,
            Clan hunterClan,
            float radiusSq,
            ClanFeudSettings settings,
            bool includeLordParties)
        {
            if (!includeLordParties &&
                !settings.AllowCaravanAttacks &&
                !settings.AllowVillagerAttacks &&
                !settings.AllowVillageRaids)
            {
                return;
            }

            Vec2 hunterPos = CompatHelper.GetPosition2D(hunter);
            float hunterStrength = Math.Max(1f, CompatHelper.GetPartyStrength(hunter.Party));

            MobileParty bestPartyTarget = null;
            Settlement bestVillageTarget = null;
            bool isPrimaryTarget = false;
            float bestScore = 0f;

            if (includeLordParties || settings.AllowCaravanAttacks || settings.AllowVillagerAttacks)
            {
                for (int i = 0; i < MobileParty.All.Count; i++)
                {
                    MobileParty candidate = MobileParty.All[i];
                    if (candidate == null ||
                        !candidate.IsActive ||
                        candidate == hunter ||
                        candidate.CurrentSettlement != null ||
                        candidate.SiegeEvent != null ||
                        candidate.MapEvent != null ||
                        candidate.Army != null ||
                        candidate.AttachedTo != null)
                    {
                        continue;
                    }

                    if (CompatHelper.IsQuestParty(candidate))
                        continue;

                    bool allowedType =
                        (candidate.IsLordParty && includeLordParties) ||
                        (candidate.IsCaravan && settings.AllowCaravanAttacks) ||
                        (candidate.IsVillager && settings.AllowVillagerAttacks);

                    if (!allowedType)
                        continue;

                    Clan candClan = FeudManager.GetOwningClan(candidate);
                    if (!FeudManager.AreClansFeuding(hunterClan, candClan))
                        continue;

                    float distSq = CompatHelper.DistanceSquared(hunterPos, CompatHelper.GetPosition2D(candidate));
                    if (distSq > radiusSq)
                        continue;

                    float candStrength = Math.Max(1f, CompatHelper.GetPartyStrength(candidate.Party));
                    if (hunterStrength < candStrength * 0.85f)
                        continue;

                    float dist = (float)Math.Sqrt(distSq) + 1f;
                    float weight = candidate.IsLordParty ? 260f : (candidate.IsCaravan ? 95f : 75f);
                    float score = weight / dist;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestPartyTarget = candidate;
                        bestVillageTarget = null;
                        isPrimaryTarget = candidate.IsLordParty;
                    }
                }
            }

            if (settings.AllowVillageRaids)
            {
                for (int i = 0; i < Settlement.All.Count; i++)
                {
                    Settlement settlement = Settlement.All[i];
                    if (settlement == null || !settlement.IsVillage || settlement.Village == null)
                        continue;

                    if (!FeudManager.AreClansFeuding(hunterClan, settlement.OwnerClan))
                        continue;

                    if (settlement.Village.VillageState != Village.VillageStates.Normal || settlement.Party?.MapEvent != null)
                        continue;

                    float distSq = CompatHelper.DistanceSquared(hunterPos, CompatHelper.GetPosition2D(settlement));
                    if (distSq > radiusSq * 1.25f)
                        continue;

                    float militiaStrength = Math.Max(1f, CompatHelper.GetPartyStrength(settlement.Party));
                    if (hunterStrength < militiaStrength * 1.1f)
                        continue;

                    float dist = (float)Math.Sqrt(distSq) + 1f;
                    float raidScore = 85f / dist;
                    if (raidScore > bestScore)
                    {
                        bestScore = raidScore;
                        bestVillageTarget = settlement;
                        bestPartyTarget = null;
                        isPrimaryTarget = false;
                    }
                }
            }

            if (bestPartyTarget != null && CompatHelper.OrderEngageParty(hunter, bestPartyTarget))
            {
                _activeHunts[hunter] = new ActiveHuntOrder
                {
                    Hunter = hunter,
                    TargetParty = bestPartyTarget,
                    IsLordPriority = isPrimaryTarget,
                    ExpiresAt = CampaignTime.HoursFromNow(4f)
                };
            }
            else if (bestVillageTarget != null && CompatHelper.OrderRaidSettlement(hunter, bestVillageTarget))
            {
                _activeHunts[hunter] = new ActiveHuntOrder
                {
                    Hunter = hunter,
                    TargetVillage = bestVillageTarget,
                    IsLordPriority = false,
                    ExpiresAt = CampaignTime.HoursFromNow(6f)
                };
            }
        }

        private void OnCampaignTick(float dt)
        {
            if (PlayerEncounter.Current == null)
            {
                FeudActionScope.ClearPendingPlayerFeudBattle();
            }

            if (dt <= 0f || !ClanFeudSettings.Get().EnableMod)
                return;

            if (_pendingExecutions.Count > 0)
            {
                ProcessPendingExecutions(dt);
            }

            if (_pendingPeaceOffer != null)
            {
                ProcessPendingPeaceOffer();
            }

            if (_activeHunts.Count == 0)
                return;

            var settings = ClanFeudSettings.Get();

            _orderEnforceAccumulator += dt;
            if (_orderEnforceAccumulator >= 1.25f)
            {
                _orderEnforceAccumulator = 0f;
                var invalidated = new List<MobileParty>();

                foreach (var kvp in _activeHunts)
                {
                    ActiveHuntOrder order = kvp.Value;
                    if (!IsHuntOrderStillValid(order, settings))
                    {
                        invalidated.Add(kvp.Key);
                        continue;
                    }

                    MobileParty h = order.Hunter;
                    if (h.ShortTermBehavior == AiBehavior.FleeToPoint ||
                        h.ShortTermBehavior == AiBehavior.FleeToGate ||
                        h.DefaultBehavior == AiBehavior.FleeToPoint)
                    {
                        continue;
                    }

                    bool wasResetToIdlePatrol =
                        (h.DefaultBehavior == AiBehavior.PatrolAroundPoint && h.TargetSettlement != null) ||
                        h.DefaultBehavior == AiBehavior.None ||
                        h.ShortTermBehavior == AiBehavior.PatrolAroundPoint ||
                        h.ShortTermBehavior == AiBehavior.None;

                    if (!wasResetToIdlePatrol)
                        continue;

                    if (order.TargetParty != null)
                    {
                        if (h.ShortTermTargetParty != order.TargetParty || h.ShortTermBehavior != AiBehavior.EngageParty)
                        {
                            CompatHelper.OrderEngageParty(h, order.TargetParty);
                        }
                    }
                    else if (order.TargetVillage != null)
                    {
                        ReissueMoveOrder(order);
                    }
                }

                for (int i = 0; i < invalidated.Count; i++)
                {
                    _activeHunts.Remove(invalidated[i]);
                }
            }

            _contactCheckAccumulator += dt;
            if (_contactCheckAccumulator < 0.20f)
                return;
            _contactCheckAccumulator = 0f;

            var completed = new List<MobileParty>();

            foreach (var kvp in _activeHunts)
            {
                ActiveHuntOrder order = kvp.Value;
                if (!IsHuntOrderStillValid(order, settings))
                {
                    completed.Add(kvp.Key);
                    continue;
                }

                MobileParty hunter = order.Hunter;
                Vec2 hunterPos = CompatHelper.GetPosition2D(hunter);

                if (order.TargetParty != null)
                {
                    Vec2 targetPos = CompatHelper.GetPosition2D(order.TargetParty);
                    float contactDist = order.TargetParty == MobileParty.MainParty ? 1.55f : 1.15f;
                    if (CompatHelper.DistanceSquared(hunterPos, targetPos) <= contactDist * contactDist)
                    {
                        if (TryExecutePartyContact(hunter, order.TargetParty))
                        {
                            completed.Add(kvp.Key);
                        }
                    }
                }
                else if (order.TargetVillage != null)
                {
                    Vec2 villagePos = CompatHelper.GetPosition2D(order.TargetVillage);
                    if (CompatHelper.DistanceSquared(hunterPos, villagePos) <= 1.85f * 1.85f)
                    {
                        if (TryExecuteVillageContact(hunter, order.TargetVillage))
                        {
                            completed.Add(kvp.Key);
                        }
                    }
                }
            }

            for (int i = 0; i < completed.Count; i++)
            {
                _activeHunts.Remove(completed[i]);
            }
        }

        private bool IsEligibleAiHunter(MobileParty party, ClanFeudSettings settings)
        {
            if (party == null ||
                !party.IsActive ||
                !party.IsLordParty ||
                party == MobileParty.MainParty ||
                party.IsDisbanding ||
                party.LeaderHero == null ||
                party.MapEvent != null ||
                party.SiegeEvent != null ||
                party.CurrentSettlement != null ||
                party.Army != null ||
                party.AttachedTo != null)
            {
                return false;
            }

            if (CompatHelper.IsQuestParty(party))
                return false;

            if (party.Food <= 1.5f)
                return false;

            if (party.Party == null || party.Party.NumberOfHealthyMembers < settings.MinTroopsForAiAggression)
                return false;

            Clan partyClan = FeudManager.GetOwningClan(party);
            if (HasHigherPriorityDuty(party, partyClan, settings, activeOrder: null))
                return false;

            return true;
        }

        private bool TryExecutePartyContact(MobileParty hunter, MobileParty target)
        {
            if (hunter == null || target == null)
                return true;

            Clan hunterClan = FeudManager.GetOwningClan(hunter);
            Clan targetClan = FeudManager.GetOwningClan(target);
            if (!FeudManager.AreClansFeuding(hunterClan, targetClan))
                return true;

            if (hunter.MapEvent != null ||
                hunter.SiegeEvent != null || target.SiegeEvent != null ||
                hunter.CurrentSettlement != null || target.CurrentSettlement != null ||
                hunter.Army != null || target.Army != null)
            {
                return true;
            }

            if (HarmonyPatches.IsRealKingdomWar(hunter.MapFaction, target.MapFaction))
                return true;

            try
            {
                if (target == MobileParty.MainParty)
                {
                    if (target.MapEvent != null ||
                        Mission.Current != null ||
                        PlayerEncounter.Current != null ||
                        Settlement.CurrentSettlement != null ||
                        !(Game.Current?.GameStateManager?.ActiveState is MapState mapState) ||
                        mapState.AtMenu)
                    {
                        return false;
                    }

                    _recentAiAmbushHours[hunter] = CampaignTime.Now.ToHours;
                    using (FeudBattleWarScope.Enter(hunter.MapFaction, MobileParty.MainParty.MapFaction, hunterClan, Clan.PlayerClan))
                    {
                        EncounterManager.StartPartyEncounter(hunter.Party, MobileParty.MainParty.Party);
                    }
                    return true;
                }

                if (target.MapEvent != null)
                {
                    MapEvent existingEvent = target.MapEvent;
                    if (existingEvent != MobileParty.MainParty?.MapEvent &&
                        existingEvent.HasTroopsOnBothSides() &&
                        HarmonyPatches.IsPeacetimeFeudMapEvent(existingEvent, out IFaction attFac, out IFaction defFac, out Clan attClan, out Clan defClan))
                    {
                        MapEventSide sideToJoin = target.Party.MapEventSide == existingEvent.AttackerSide
                            ? existingEvent.DefenderSide
                            : existingEvent.AttackerSide;

                        if (sideToJoin != null)
                        {
                            using (FeudBattleWarScope.Enter(attFac, defFac, attClan, defClan))
                            {
                                CompatHelper.SetPartyHold(hunter);
                                hunter.Party.MapEventSide = sideToJoin;
                            }
                            NotifyAiEncounterClashIfNew(hunter, target, hunterClan, targetClan);
                        }
                    }
                    return true;
                }

                bool started;
                using (FeudBattleWarScope.Enter(hunter.MapFaction, target.MapFaction, hunterClan, targetClan))
                {
                    started = CompatHelper.StartAiFeudBattle(hunter, target);
                }

                if (started)
                {
                    NotifyAiEncounterClashIfNew(hunter, target, hunterClan, targetClan);
                }
                return true;
            }
            catch
            {
                return true;
            }
        }

        private bool TryExecuteVillageContact(MobileParty hunter, Settlement village)
        {
            if (hunter == null || village == null || !village.IsVillage || hunter.MapEvent != null || hunter.Army != null)
                return true;

            Clan hunterClan = FeudManager.GetOwningClan(hunter);
            Clan villageClan = village.OwnerClan;

            if (!ClanFeudSettings.Get().AllowVillageRaids || !FeudManager.AreClansFeuding(hunterClan, villageClan))
                return true;

            if (HarmonyPatches.IsRealKingdomWar(hunter.MapFaction, village.MapFaction))
                return true;

            if (village.Village == null ||
                village.Village.VillageState != Village.VillageStates.Normal ||
                village.Party?.MapEvent != null)
            {
                return true;
            }

            try
            {
                using (FeudBattleWarScope.Enter(hunter.MapFaction, village.MapFaction, hunterClan, villageClan))
                {
                    CompatHelper.SetPartyHold(hunter);
                    RaidEventComponent.CreateRaidEvent(hunter.Party, village.Party);
                }

                bool involvesPlayer = hunterClan == Clan.PlayerClan || villageClan == Clan.PlayerClan;
                if (involvesPlayer || ClanFeudSettings.Get().ShowGlobalFeudMessages)
                {
                    uint color = involvesPlayer ? 0xFFFF8C1Au : 0xFFE59A38u;
                    InformationManager.DisplayMessage(new InformationMessage(
                        $"[Blood Feud] {hunter.Name} ({hunterClan.Name}) is raiding {village.Name} ({villageClan.Name})!",
                        Color.FromUint(color)));
                }

                return true;
            }
            catch
            {
                return true;
            }
        }

        internal void NotifyAiEncounterClashIfNew(MobileParty hunter, MobileParty target, Clan hunterClan, Clan targetClan)
        {
            if (hunter == null || target == null || hunterClan == null || targetClan == null)
                return;

            string idA = hunter.StringId ?? hunter.Name?.ToString() ?? "";
            string idB = target.StringId ?? target.Name?.ToString() ?? "";
            string key = string.CompareOrdinal(idA, idB) <= 0 ? idA + "|" + idB : idB + "|" + idA;

            double nowHours = CampaignTime.Now.ToHours;
            if (_recentClashLogHours.TryGetValue(key, out double lastHour) && (nowHours - lastHour) < 1.0)
                return;
            _recentClashLogHours[key] = nowHours;

            bool involvesPlayer = hunterClan == Clan.PlayerClan || targetClan == Clan.PlayerClan;
            if (!involvesPlayer && !ClanFeudSettings.Get().ShowGlobalFeudMessages)
                return;

            uint color = involvesPlayer ? 0xFFFF8C1Au : 0xFFE59A38u;
            InformationManager.DisplayMessage(new InformationMessage(
                $"[Blood Feud] {hunter.Name} ({hunterClan.Name}) engaged {target.Name} ({targetClan.Name}) in battle!",
                Color.FromUint(color)));
        }

        private void ReissueMoveOrder(ActiveHuntOrder order)
        {
            if (order.TargetParty != null)
            {
                CompatHelper.OrderEngageParty(order.Hunter, order.TargetParty);
            }
            else if (order.TargetVillage != null)
            {
                CompatHelper.OrderRaidSettlement(order.Hunter, order.TargetVillage);
            }
        }

        private bool IsHuntOrderStillValid(ActiveHuntOrder order, ClanFeudSettings settings)
        {
            if (order?.Hunter == null ||
                !order.Hunter.IsActive ||
                order.Hunter.IsDisbanding ||
                order.ExpiresAt.IsPast ||
                order.Hunter.MapEvent != null ||
                order.Hunter.SiegeEvent != null ||
                order.Hunter.CurrentSettlement != null ||
                order.Hunter.Army != null ||
                order.Hunter.AttachedTo != null)
            {
                return false;
            }

            Clan hunterClan = FeudManager.GetOwningClan(order.Hunter);
            if (!FeudManager.HasAnyFeud(hunterClan))
                return false;

            if (HasHigherPriorityDuty(order.Hunter, hunterClan, settings, activeOrder: order))
                return false;

            if (order.TargetParty != null)
            {
                MobileParty t = order.TargetParty;
                if (!t.IsActive || t.CurrentSettlement != null || t.SiegeEvent != null || t.Army != null)
                    return false;

                if (t.MapEvent != null)
                {
                    if (t == MobileParty.MainParty ||
                        t.MapEvent == MobileParty.MainParty?.MapEvent ||
                        !t.MapEvent.HasTroopsOnBothSides() ||
                        !HarmonyPatches.IsPeacetimeFeudMapEvent(t.MapEvent, out _, out _, out _, out _))
                    {
                        return false;
                    }
                }

                if (t.IsLordParty && !settings.AllowLordBattles)
                    return false;
                if (t.IsCaravan && !settings.AllowCaravanAttacks)
                    return false;
                if (t.IsVillager && !settings.AllowVillagerAttacks)
                    return false;

                return FeudManager.AreClansFeuding(hunterClan, FeudManager.GetOwningClan(t));
            }

            if (order.TargetVillage != null)
            {
                if (!settings.AllowVillageRaids)
                    return false;

                Settlement v = order.TargetVillage;
                return v.Village != null &&
                       v.Village.VillageState == Village.VillageStates.Normal &&
                       v.Party?.MapEvent == null &&
                       FeudManager.AreClansFeuding(hunterClan, v.OwnerClan);
            }

            return false;
        }

        private void CleanupExpiredHunts(ClanFeudSettings settings)
        {
            var toRemove = new List<MobileParty>();
            foreach (var kvp in _activeHunts)
            {
                if (!IsHuntOrderStillValid(kvp.Value, settings))
                    toRemove.Add(kvp.Key);
            }

            for (int i = 0; i < toRemove.Count; i++)
            {
                _activeHunts.Remove(toRemove[i]);
            }
        }

        // ========================= WARTIME DIALOGS & MENUS =========================

        private void RegisterDialogs(CampaignGameStarter starter)
        {
            starter.AddDialogLine(
                "clan_feuds_ai_ambush_start",
                "start",
                "clan_feuds_ai_ambush_reply",
                "{=cf_ai_ambush}Our clans carry a blood debt, {PLAYER.NAME}! Ready your steel—this ends on the field!",
                AiFeudLordAmbushCondition,
                AiFeudLordAmbushConsequence,
                120);

            starter.AddPlayerLine(
                "clan_feuds_ai_ambush_fight",
                "clan_feuds_ai_ambush_reply",
                "close_window",
                "{=cf_ai_ambush_fight}Draw your blade, then! To arms!",
                null,
                StartPlayerFeudBattleConsequence,
                120);

            starter.AddPlayerLine(
                "clan_feuds_player_attack_lord",
                "hero_main_options",
                "clan_feuds_lord_accept_attack",
                "{=cf_player_attack_lord}[Clan War] Our clans are at war. Surrender or fight!",
                PlayerCanAttackFeudLordCondition,
                null,
                120);

            starter.AddDialogLine(
                "clan_feuds_lord_accept_attack_line",
                "clan_feuds_lord_accept_attack",
                "close_window",
                "{=cf_lord_accept}Gladly! Let blood settle what words cannot!",
                null,
                StartPlayerFeudBattleConsequence,
                120);

            starter.AddPlayerLine(
                "clan_feuds_player_attack_caravan",
                "caravan_talk",
                "clan_feuds_nonlord_defend",
                "{=cf_caravan_attack}[Clan War] Your master's clan is at war with ours. Surrender or fight!",
                PlayerCanAttackFeudCaravanCondition,
                null,
                120);

            starter.AddPlayerLine(
                "clan_feuds_player_attack_villager",
                "village_farmer_talk",
                "clan_feuds_nonlord_defend",
                "{=cf_villager_attack}[Clan War] Your lord's clan is at war with ours. Surrender or fight!",
                PlayerCanAttackFeudVillagerCondition,
                null,
                120);

            starter.AddDialogLine(
                "clan_feuds_nonlord_defend_line",
                "clan_feuds_nonlord_defend",
                "close_window",
                "{=cf_nonlord_defend}To arms, men! Defend yourselves!",
                null,
                StartPlayerFeudBattleConsequence,
                120);
        }

        private bool IsPhysicalWorldMapPartyEncounter(out MobileParty convParty)
        {
            convParty = MobileParty.ConversationParty;
            return ClanFeudSettings.Get().EnableMod &&
                   Mission.Current == null &&
                   Settlement.CurrentSettlement == null &&
                   PlayerEncounter.Current != null &&
                   !PlayerEncounter.InsideSettlement &&
                   convParty != null &&
                   MobileParty.MainParty != null &&
                   MobileParty.MainParty.Army == null &&
                   convParty.Army == null;
        }

        private bool AiFeudLordAmbushCondition()
        {
            var settings = ClanFeudSettings.Get();
            if ((!settings.AllowLordBattles && !settings.EnablePlayerHostileActions) ||
                !IsPhysicalWorldMapPartyEncounter(out MobileParty convParty))
            {
                return false;
            }

            if (PlayerEncounter.PlayerIsAttacker || !convParty.IsLordParty || Hero.OneToOneConversationHero == null)
                return false;

            if (!_recentAiAmbushHours.TryGetValue(convParty, out double ambushHour) ||
                (CampaignTime.Now.ToHours - ambushHour) > 0.5)
            {
                return false;
            }

            if (HarmonyPatches.IsRealKingdomWar(Clan.PlayerClan.MapFaction, convParty.MapFaction))
                return false;

            return FeudManager.AreClansFeuding(Clan.PlayerClan, FeudManager.GetOwningClan(convParty));
        }

        private void AiFeudLordAmbushConsequence()
        {
            if (MobileParty.ConversationParty != null)
            {
                _recentAiAmbushHours.Remove(MobileParty.ConversationParty);
            }
        }

        private bool PlayerCanAttackFeudLordCondition()
        {
            var settings = ClanFeudSettings.Get();
            if ((!settings.EnablePlayerHostileActions && !settings.AllowLordBattles) ||
                !IsPhysicalWorldMapPartyEncounter(out MobileParty convParty))
            {
                return false;
            }

            Hero npc = Hero.OneToOneConversationHero;
            if (npc == null || !convParty.IsLordParty)
                return false;

            if (HarmonyPatches.IsRealKingdomWar(Clan.PlayerClan.MapFaction, convParty.MapFaction))
                return false;

            return FeudManager.AreClansFeuding(Clan.PlayerClan, npc.Clan ?? FeudManager.GetOwningClan(convParty));
        }

        private bool PlayerCanAttackFeudCaravanCondition()
        {
            var settings = ClanFeudSettings.Get();
            if ((!settings.EnablePlayerHostileActions && !settings.AllowCaravanAttacks) ||
                !IsPhysicalWorldMapPartyEncounter(out MobileParty convParty))
            {
                return false;
            }

            if (!convParty.IsCaravan || HarmonyPatches.IsRealKingdomWar(Clan.PlayerClan.MapFaction, convParty.MapFaction))
                return false;

            return FeudManager.AreClansFeuding(Clan.PlayerClan, FeudManager.GetOwningClan(convParty));
        }

        private bool PlayerCanAttackFeudVillagerCondition()
        {
            var settings = ClanFeudSettings.Get();
            if ((!settings.EnablePlayerHostileActions && !settings.AllowVillagerAttacks) ||
                !IsPhysicalWorldMapPartyEncounter(out MobileParty convParty))
            {
                return false;
            }

            if (!convParty.IsVillager || HarmonyPatches.IsRealKingdomWar(Clan.PlayerClan.MapFaction, convParty.MapFaction))
                return false;

            return FeudManager.AreClansFeuding(Clan.PlayerClan, FeudManager.GetOwningClan(convParty));
        }

        private void StartPlayerFeudBattleConsequence()
        {
            FeudActionScope.ArmPendingPlayerFeudBattle();
            if (PlayerEncounter.Current != null)
            {
                PlayerEncounter.LeaveEncounter = false;
            }
        }

        private void RegisterGameMenus(CampaignGameStarter starter)
        {
            starter.AddGameMenuOption(
                "village",
                "clan_feuds_raid_village",
                "{=cf_menu_raid}[Clan War] Raid this village ({FEUD_VILLAGE_CLAN})",
                VillageFeudRaidCondition,
                VillageFeudRaidConsequence,
                false,
                2);

            starter.AddGameMenuOption(
                "join_encounter",
                "clan_feuds_join_defenders",
                "{=cf_join_def}[Clan War] Help {FEUD_DEFENDER_NAME}",
                JoinFeudDefendersCondition,
                JoinFeudDefendersConsequence,
                false,
                1);

            starter.AddGameMenuOption(
                "join_encounter",
                "clan_feuds_join_attackers",
                "{=cf_join_att}[Clan War] Help {FEUD_ATTACKER_NAME}",
                JoinFeudAttackersCondition,
                JoinFeudAttackersConsequence,
                false,
                2);
        }

        private bool VillageFeudRaidCondition(MenuCallbackArgs args)
        {
            var settings = ClanFeudSettings.Get();
            Settlement current = Settlement.CurrentSettlement;
            if (!settings.EnableMod ||
                (!settings.EnablePlayerHostileActions && !settings.AllowVillageRaids) ||
                current == null ||
                !current.IsVillage ||
                current.Village == null ||
                MobileParty.MainParty == null ||
                MobileParty.MainParty.Army != null ||
                Hero.MainHero == null ||
                Hero.MainHero.IsWounded)
            {
                return false;
            }

            if (current.Village.VillageState != Village.VillageStates.Normal)
                return false;

            if (HarmonyPatches.IsRealKingdomWar(Clan.PlayerClan.MapFaction, current.MapFaction))
                return false;

            Clan ownerClan = current.OwnerClan;
            if (!FeudManager.AreClansFeuding(Clan.PlayerClan, ownerClan))
                return false;

            MBTextManager.SetTextVariable("FEUD_VILLAGE_CLAN", ownerClan.Name);
            args.optionLeaveType = GameMenuOption.LeaveType.Raid;
            return true;
        }

        private void VillageFeudRaidConsequence(MenuCallbackArgs args)
        {
            Settlement current = Settlement.CurrentSettlement;
            if (current == null || !current.IsVillage || PlayerEncounter.Current == null)
                return;

            using (FeudBattleWarScope.Enter(Clan.PlayerClan.MapFaction, current.MapFaction, Clan.PlayerClan, current.OwnerClan))
            {
                PlayerEncounter.Current.ForceRaid = true;
                MapEvent raidEvent = PlayerEncounter.StartBattle();

                if (raidEvent != null && raidEvent.HasTroopsOnBothSides())
                {
                    GameMenu.SwitchToMenu("encounter");
                }
                else
                {
                    GameMenu.SwitchToMenu("raiding_village");
                }
            }
        }

        private bool JoinFeudDefendersCondition(MenuCallbackArgs args)
        {
            if (!CanEvaluateJoinFeudBattle(out Clan attClan, out Clan defClan, out MapEvent battle))
                return false;

            if (HarmonyPatches.IsRealKingdomWar(Clan.PlayerClan.MapFaction, battle.AttackerSide.LeaderParty.MapFaction))
                return false;

            bool canHelpDefenders =
                (defClan == Clan.PlayerClan ||
                 FeudManager.GetStance(Clan.PlayerClan, defClan) == ClanDiplomaticStance.Ally ||
                 FeudManager.AreClansFeuding(Clan.PlayerClan, attClan)) &&
                !FeudManager.AreClansFeuding(Clan.PlayerClan, defClan);

            if (!canHelpDefenders)
                return false;

            MBTextManager.SetTextVariable("FEUD_DEFENDER_NAME", battle.DefenderSide.LeaderParty.Name);
            args.optionLeaveType = GameMenuOption.LeaveType.HostileAction;
            return true;
        }

        private void JoinFeudDefendersConsequence(MenuCallbackArgs args)
        {
            MapEvent battle = PlayerEncounter.EncounteredBattle;
            IFaction enemyFac = battle?.AttackerSide?.LeaderParty?.MapFaction;
            Clan enemyClan = FeudManager.GetOwningClan(battle?.AttackerSide?.LeaderParty);

            using (FeudBattleWarScope.Enter(Clan.PlayerClan.MapFaction, enemyFac, Clan.PlayerClan, enemyClan))
            {
                PlayerEncounter.JoinBattle(BattleSideEnum.Defender);
                GameMenu.SwitchToMenu("encounter");
            }
        }

        private bool JoinFeudAttackersCondition(MenuCallbackArgs args)
        {
            if (!CanEvaluateJoinFeudBattle(out Clan attClan, out Clan defClan, out MapEvent battle))
                return false;

            if (HarmonyPatches.IsRealKingdomWar(Clan.PlayerClan.MapFaction, battle.DefenderSide.LeaderParty.MapFaction))
                return false;

            bool canHelpAttackers =
                (attClan == Clan.PlayerClan ||
                 FeudManager.GetStance(Clan.PlayerClan, attClan) == ClanDiplomaticStance.Ally ||
                 FeudManager.AreClansFeuding(Clan.PlayerClan, defClan)) &&
                !FeudManager.AreClansFeuding(Clan.PlayerClan, attClan);

            if (!canHelpAttackers)
                return false;

            MBTextManager.SetTextVariable("FEUD_ATTACKER_NAME", battle.AttackerSide.LeaderParty.Name);
            args.optionLeaveType = GameMenuOption.LeaveType.HostileAction;
            return true;
        }

        private void JoinFeudAttackersConsequence(MenuCallbackArgs args)
        {
            MapEvent battle = PlayerEncounter.EncounteredBattle;
            IFaction enemyFac = battle?.DefenderSide?.LeaderParty?.MapFaction;
            Clan enemyClan = FeudManager.GetOwningClan(battle?.DefenderSide?.LeaderParty);

            using (FeudBattleWarScope.Enter(Clan.PlayerClan.MapFaction, enemyFac, Clan.PlayerClan, enemyClan))
            {
                PlayerEncounter.JoinBattle(BattleSideEnum.Attacker);
                GameMenu.SwitchToMenu("encounter");
            }
        }

        private bool CanEvaluateJoinFeudBattle(out Clan attackerClan, out Clan defenderClan, out MapEvent battle)
        {
            attackerClan = null;
            defenderClan = null;
            battle = PlayerEncounter.EncounteredBattle;

            if (!ClanFeudSettings.Get().EnableMod ||
                battle == null ||
                MobileParty.MainParty == null ||
                MobileParty.MainParty.Army != null ||
                battle.AttackerSide?.LeaderParty == null ||
                battle.DefenderSide?.LeaderParty == null)
            {
                return false;
            }

            attackerClan = FeudManager.GetOwningClan(battle.AttackerSide.LeaderParty);
            defenderClan = FeudManager.GetOwningClan(battle.DefenderSide.LeaderParty);
            return attackerClan != null && defenderClan != null;
        }

        // ========================= F9 QUICK LEDGER =========================

        public void ShowFeudLedger()
        {
            var settings = ClanFeudSettings.Get();
            FeudManager.RefreshAllFeuds(silent: true);

            var allFeuds = FeudManager.GetAllActiveFeuds();
            var allies = FeudManager.GetPlayerAlliedClans();
            bool inKingdomWar = Clan.PlayerClan != null && FeudManager.IsFactionInAnyRealKingdomWar(Clan.PlayerClan.MapFaction);

            var sb = new StringBuilder();
            sb.AppendLine("Party Order Priority: 1. Leader Orders | 2. Kingdom Wars | 3. Clan Wars (Peacetime)");
            sb.AppendLine($"Your Realm Status: {(inKingdomWar ? "AT KINGDOM WAR (Clan parties prioritize Kingdom War)" : "AT PEACE (Idle clan parties can hunt Clan War enemies)")}");
            sb.AppendLine();

            sb.AppendLine("=== YOUR ENEMY CLANS (ORANGE ON MAP) ===");
            int playerWarCount = 0;
            for (int i = 0; i < allFeuds.Count; i++)
            {
                var rec = allFeuds[i];
                if (rec.ClanA != Clan.PlayerClan && rec.ClanB != Clan.PlayerClan)
                    continue;

                playerWarCount++;
                Clan enemy = rec.GetOpponent(Clan.PlayerClan);
                string realm = enemy.Kingdom != null ? enemy.Kingdom.Name.ToString() : "Independent";
                int peaceRoll = FeudManager.ComputeDailyPeaceOfferChance(
                    Clan.PlayerClan,
                    enemy,
                    out int daysAtWar,
                    out int effRel,
                    out int score);

                string scoreStr = score > 0 ? "+" + score : score.ToString();
                sb.AppendLine($"• {enemy.Name} ({realm}) — {daysAtWar}d at war | Score: {scoreStr} | Rel: {effRel} | Peace Roll: {peaceRoll}%/day");
            }
            if (playerWarCount == 0)
                sb.AppendLine("• None currently active.");

            sb.AppendLine();
            sb.AppendLine($"=== YOUR ALLIED CLANS (LIGHT PURPLE ON MAP, +{allies.Count * settings.DailyInfluencePerAlly:0.0} Inf/day) ===");
            if (allies.Count == 0)
            {
                sb.AppendLine($"• None yet (reach +{settings.AllyRelationThreshold} relation with foreign clan leaders).");
            }
            else
            {
                for (int i = 0; i < allies.Count; i++)
                {
                    Clan ally = allies[i];
                    string realm = ally.Kingdom != null ? ally.Kingdom.Name.ToString() : "Independent";
                    sb.AppendLine($"• {ally.Name} ({realm}) — Relation: +{FeudManager.GetLeaderRelation(Clan.PlayerClan, ally)}");
                }
            }

            InformationManager.ShowInquiry(new InquiryData(
                "Clan Diplomacy & War Score Summary",
                sb.ToString(),
                true,
                false,
                "Close",
                null,
                null,
                null));
        }
    }
}