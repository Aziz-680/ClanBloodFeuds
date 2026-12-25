using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace ClanBloodFeuds
{
    internal enum ClanDiplomaticStance
    {
        Neutral = 0,
        Enemy = 1,
        Ally = 2
    }

    internal sealed class FeudRecord
    {
        public Clan ClanA;
        public Clan ClanB;
        public Hero TriggerHeroA;
        public Hero TriggerHeroB;
        public int WorstRelation;
        public bool IsManualWar;

        public Clan GetOpponent(Clan clan) => clan == ClanA ? ClanB : ClanA;
    }

    internal static class FeudManager
    {
        private static readonly Dictionary<Clan, Dictionary<Clan, FeudRecord>> ActiveFeuds =
            new Dictionary<Clan, Dictionary<Clan, FeudRecord>>();

        private static readonly List<FeudRecord> AllFeudRecords = new List<FeudRecord>();
        private static readonly HashSet<string> ManualWars = new HashSet<string>();

        // Canonical pair key "idA|idB" -> signed War Score (+ means lexicographically first clan leads)
        private static readonly Dictionary<string, int> WarScores = new Dictionary<string, int>();

        // Canonical pair key "idA|idB" -> CampaignTime.Now.ToDays when the current Clan War began
        private static readonly Dictionary<string, double> WarStartDays = new Dictionary<string, double>();

        public static IReadOnlyList<FeudRecord> GetAllActiveFeuds() => AllFeudRecords;

        public static void Clear()
        {
            ActiveFeuds.Clear();
            AllFeudRecords.Clear();
            ManualWars.Clear();
            WarScores.Clear();
            WarStartDays.Clear();
        }

        private static double GetCurrentCampaignDays()
        {
            return Campaign.Current != null ? CampaignTime.Now.ToDays : 0.0;
        }

        private static void EnsureWarStartRecorded(Clan clanA, Clan clanB)
        {
            if (clanA == null || clanB == null || clanA == clanB)
                return;

            string key = MakePairKey(clanA, clanB);
            if (!WarStartDays.ContainsKey(key))
            {
                WarStartDays[key] = GetCurrentCampaignDays();
            }
        }

        public static int GetDaysAtWar(Clan clanA, Clan clanB)
        {
            if (clanA == null || clanB == null || clanA == clanB)
                return 0;

            string key = MakePairKey(clanA, clanB);
            if (!WarStartDays.TryGetValue(key, out double startDay))
                return 0;

            double elapsed = GetCurrentCampaignDays() - startDay;
            return elapsed > 0.0 ? (int)Math.Floor(elapsed) : 0;
        }

        public static string SerializeWarStartDays()
        {
            if (WarStartDays.Count == 0)
                return string.Empty;

            var sb = new StringBuilder();
            foreach (var kvp in WarStartDays)
            {
                if (string.IsNullOrEmpty(kvp.Key) || !kvp.Key.Contains("|"))
                    continue;

                string entry = kvp.Key + "=" + kvp.Value.ToString("F2", CultureInfo.InvariantCulture);
                if (sb.Length + entry.Length + 1 > 15000)
                    break;

                if (sb.Length > 0)
                    sb.Append(';');
                sb.Append(entry);
            }

            return sb.ToString();
        }

        public static void DeserializeWarStartDays(string serialized)
        {
            WarStartDays.Clear();
            if (string.IsNullOrEmpty(serialized))
                return;

            string[] entries = serialized.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < entries.Length; i++)
            {
                int eq = entries[i].IndexOf('=');
                if (eq <= 2 || eq >= entries[i].Length - 1)
                    continue;

                string key = entries[i].Substring(0, eq).Trim();
                string valStr = entries[i].Substring(eq + 1).Trim();
                if (key.Contains("|") &&
                    double.TryParse(valStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double startDay))
                {
                    WarStartDays[key] = startDay;
                }
            }
        }

        // True whenever mapFaction is in a formal Kingdom War against any Kingdom, Rebellion, or fief-owning Realm (ignores bandits)
        public static bool IsFactionInAnyRealKingdomWar(IFaction mapFaction)
        {
            if (mapFaction == null || Campaign.Current == null)
                return false;

            if (Kingdom.All != null)
            {
                for (int i = 0; i < Kingdom.All.Count; i++)
                {
                    Kingdom k = Kingdom.All[i];
                    if (k != null && !k.IsEliminated && !ReferenceEquals(k, mapFaction) &&
                        HarmonyPatches.IsRealKingdomWar(mapFaction, k))
                    {
                        return true;
                    }
                }
            }

            if (Clan.All != null)
            {
                for (int i = 0; i < Clan.All.Count; i++)
                {
                    Clan c = Clan.All[i];
                    if (c == null || c.IsEliminated || c.IsBanditFaction || c.Kingdom != null || ReferenceEquals(c, mapFaction))
                        continue;

                    if ((c.IsRebelClan || c == Clan.PlayerClan || (c.Fiefs != null && c.Fiefs.Count > 0)) &&
                        HarmonyPatches.IsRealKingdomWar(mapFaction, c))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        // ========================= WAR SCORE & DYNAMIC PEACE ODDS =========================

        public static string SerializeWarScores()
        {
            if (WarScores.Count == 0)
                return string.Empty;

            var sb = new StringBuilder();
            foreach (var kvp in WarScores)
            {
                if (string.IsNullOrEmpty(kvp.Key) || !kvp.Key.Contains("|") || kvp.Value == 0)
                    continue;

                string entry = kvp.Key + "=" + kvp.Value.ToString(CultureInfo.InvariantCulture);
                if (sb.Length + entry.Length + 1 > 15000)
                    break;

                if (sb.Length > 0)
                    sb.Append(';');
                sb.Append(entry);
            }

            return sb.ToString();
        }

        public static void DeserializeWarScores(string serialized)
        {
            WarScores.Clear();
            if (string.IsNullOrEmpty(serialized))
                return;

            string[] entries = serialized.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < entries.Length; i++)
            {
                int eq = entries[i].IndexOf('=');
                if (eq <= 2 || eq >= entries[i].Length - 1)
                    continue;

                string key = entries[i].Substring(0, eq).Trim();
                string valStr = entries[i].Substring(eq + 1).Trim();
                if (key.Contains("|") &&
                    int.TryParse(valStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int score) &&
                    score != 0)
                {
                    WarScores[key] = Math.Max(-1000, Math.Min(1000, score));
                }
            }
        }

        public static int GetWarScoreFor(Clan perspectiveClan, Clan opponentClan)
        {
            if (perspectiveClan == null || opponentClan == null || perspectiveClan == opponentClan)
                return 0;

            string key = MakePairKey(perspectiveClan, opponentClan);
            if (!WarScores.TryGetValue(key, out int raw))
                return 0;

            bool perspectiveIsFirst = string.CompareOrdinal(perspectiveClan.StringId ?? "", opponentClan.StringId ?? "") <= 0;
            return perspectiveIsFirst ? raw : -raw;
        }

        public static void AddWarScore(Clan winnerClan, Clan loserClan, int points, string reasonLabel = null)
        {
            if (points <= 0 || winnerClan == null || loserClan == null || winnerClan == loserClan)
                return;

            if (!AreClansFeuding(winnerClan, loserClan))
                return;

            string key = MakePairKey(winnerClan, loserClan);
            bool winnerIsFirst = string.CompareOrdinal(winnerClan.StringId ?? "", loserClan.StringId ?? "") <= 0;

            WarScores.TryGetValue(key, out int currentRaw);
            int updatedRaw = Math.Max(-1000, Math.Min(1000, currentRaw + (winnerIsFirst ? points : -points)));
            WarScores[key] = updatedRaw;

            if (winnerClan == Clan.PlayerClan || loserClan == Clan.PlayerClan)
            {
                int playerScore = GetWarScoreFor(Clan.PlayerClan, winnerClan == Clan.PlayerClan ? loserClan : winnerClan);
                Clan rival = winnerClan == Clan.PlayerClan ? loserClan : winnerClan;
                string sign = playerScore > 0 ? "+" + playerScore : playerScore.ToString();
                string deltaText = winnerClan == Clan.PlayerClan ? $"+{points}" : $"-{points}";
                uint color = winnerClan == Clan.PlayerClan ? 0xFF4EC978u : 0xFFE07030u;
                string suffix = !string.IsNullOrEmpty(reasonLabel) ? $" ({reasonLabel})" : "";

                InformationManager.DisplayMessage(new InformationMessage(
                    $"[Clan War Score] {deltaText} vs {rival.Name}{suffix}  •  Total War Score: {sign}",
                    Color.FromUint(color)));
            }
        }

        public static void ResetWarScore(Clan clanA, Clan clanB)
        {
            if (clanA == null || clanB == null)
                return;
            WarScores.Remove(MakePairKey(clanA, clanB));
        }

        // Combines leader relation and worst clan-member blood grudge so executions & deep hatred resist early peace
        public static int GetEffectiveGrudgeRelation(Clan clanA, Clan clanB)
        {
            int leaderRel = GetLeaderRelation(clanA, clanB);
            FeudRecord rec = GetFeudRecord(clanA, clanB);
            if (rec == null)
                return leaderRel;

            return Math.Min(leaderRel, (leaderRel + rec.WorstRelation) / 2);
        }

        // Computes daily random % chance (0..100, like Execution Chance) that losingClan proposes peace to winningClan.
        // Increases with how long they have been enemies (war exhaustion), decreases when relation is deeply negative (blood grudge).
        public static int ComputeDailyPeaceOfferChance(
            Clan winningClan,
            Clan losingClan,
            out int daysAtWar,
            out int effectiveRelation,
            out int warScoreLead)
        {
            daysAtWar = 0;
            effectiveRelation = 0;
            warScoreLead = 0;

            var settings = ClanFeudSettings.Get();
            if (!settings.EnableMod ||
                !settings.EnableAiPeaceOffers ||
                settings.BasePeaceProposalChancePercent <= 0 ||
                winningClan == null ||
                losingClan == null ||
                winningClan == losingClan ||
                losingClan.IsEliminated)
            {
                return 0;
            }

            daysAtWar = GetDaysAtWar(winningClan, losingClan);
            effectiveRelation = GetEffectiveGrudgeRelation(winningClan, losingClan);
            warScoreLead = GetWarScoreFor(winningClan, losingClan);

            int survivingAdultLords = Hero.AllAliveHeroes.Count(h =>
                h != null &&
                h.IsAlive &&
                h.Clan == losingClan &&
                !h.IsChild &&
                (h.IsLord || h == losingClan.Leader));

            bool nearExtinction = survivingAdultLords <= 1 &&
                                  warScoreLead >= Math.Max(15, settings.MinWarScoreForAiPeaceOffer / 2);

            if (!nearExtinction)
            {
                if (daysAtWar < settings.MinDaysBeforePeaceOffer)
                    return 0;

                if (warScoreLead < settings.MinWarScoreForAiPeaceOffer)
                    return 0;
            }

            if (settings.BasePeaceProposalChancePercent >= 100)
                return 100;

            float baseChance = settings.BasePeaceProposalChancePercent;

            // 1. War Duration Bonus: +1.5% per day past minimum war length (up to +45% war exhaustion)
            int extraDays = Math.Max(0, daysAtWar - settings.MinDaysBeforePeaceOffer);
            float durationBonus = Math.Min(45f, extraDays * 1.5f);

            // 2. Battlefield Loss Pressure: +0.35% per War Score point above minimum threshold (up to +25%)
            int extraScore = Math.Max(0, warScoreLead - settings.MinWarScoreForAiPeaceOffer);
            float scoreBonus = Math.Min(25f, extraScore * 0.35f);

            // 3. Bad Relation / Blood-Grudge Resistance: up to -36% at -100 relation so bitter enemies fight longer
            int hatredDepth = Math.Max(0, -effectiveRelation);
            float badRelationPenalty = Math.Max(0f, (hatredDepth - 20) * 0.45f);

            // 4. Last-Lord Desperation Bonus: +20% if down to 1 surviving adult lord
            float desperationBonus = nearExtinction ? 20f : 0f;

            int rawChance = (int)Math.Round(baseChance + durationBonus + scoreBonus + desperationBonus - badRelationPenalty);
            int floorChance = Math.Min(2, settings.BasePeaceProposalChancePercent);
            return Math.Max(floorChance, Math.Min(85, rawChance));
        }

        public static int CalculateAiPeaceOfferGold(
            Clan enemyClan,
            int warScoreLead,
            int daysAtWar,
            int effectiveRelation,
            bool applyRandomVariance)
        {
            var settings = ClanFeudSettings.Get();
            if (enemyClan == null)
                return settings.BaseAiPeaceReparationsGold;

            int tierBonus = Math.Max(1, enemyClan.Tier) * 3000;
            int scoreSurplus = Math.Max(0, warScoreLead - settings.MinWarScoreForAiPeaceOffer);
            int scoreBonus = scoreSurplus * 200;
            int durationBonus = Math.Min(15000, Math.Max(0, daysAtWar) * 300);
            int grudgeWergildBonus = Math.Max(0, -effectiveRelation - 50) * 120;

            float total = settings.BaseAiPeaceReparationsGold + tierBonus + scoreBonus + durationBonus + grudgeWergildBonus;
            if (applyRandomVariance)
            {
                total *= MBRandom.RandomFloatRanged(0.90f, 1.10f);
            }

            int rounded = ((int)Math.Round(total / 50.0)) * 50;
            return Math.Max(2500, Math.Min(95000, rounded));
        }

        // ========================= MANUAL WARS & DIPLOMATIC STANCES =========================

        public static string SerializeManualWars()
        {
            if (ManualWars.Count == 0)
                return string.Empty;

            var sb = new StringBuilder();
            foreach (string key in ManualWars)
            {
                if (string.IsNullOrEmpty(key) || !key.Contains("|"))
                    continue;

                if (sb.Length + key.Length + 1 > 15000)
                    break;

                if (sb.Length > 0)
                    sb.Append(';');
                sb.Append(key);
            }

            return sb.ToString();
        }

        public static void DeserializeManualWars(string serialized)
        {
            ManualWars.Clear();
            if (string.IsNullOrEmpty(serialized))
                return;

            string[] parts = serialized.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string entry = parts[i].Trim();
                if (entry.Length > 2 && entry.Contains("|"))
                {
                    ManualWars.Add(entry);
                }
            }
        }

        public static List<Clan> GetFeudingOpponents(Clan clan)
        {
            var opponents = new List<Clan>();
            if (clan == null)
                return opponents;

            if (ActiveFeuds.TryGetValue(clan, out var map) && map != null)
            {
                foreach (Clan enemy in map.Keys)
                {
                    if (enemy != null)
                        opponents.Add(enemy);
                }
            }

            return opponents;
        }

        public static void RemoveDestroyedClanRecords(Clan clan)
        {
            if (clan == null)
                return;

            string id = clan.StringId ?? "";
            if (!string.IsNullOrEmpty(id))
            {
                ManualWars.RemoveWhere(key =>
                    key.StartsWith(id + "|", StringComparison.Ordinal) ||
                    key.EndsWith("|" + id, StringComparison.Ordinal));

                var warScoreKeys = WarScores.Keys.Where(key =>
                    key.StartsWith(id + "|", StringComparison.Ordinal) ||
                    key.EndsWith("|" + id, StringComparison.Ordinal)).ToList();
                for (int i = 0; i < warScoreKeys.Count; i++)
                    WarScores.Remove(warScoreKeys[i]);

                var startDayKeys = WarStartDays.Keys.Where(key =>
                    key.StartsWith(id + "|", StringComparison.Ordinal) ||
                    key.EndsWith("|" + id, StringComparison.Ordinal)).ToList();
                for (int i = 0; i < startDayKeys.Count; i++)
                    WarStartDays.Remove(startDayKeys[i]);
            }

            if (ActiveFeuds.TryGetValue(clan, out var enemies))
            {
                foreach (Clan enemy in enemies.Keys.ToList())
                {
                    if (ActiveFeuds.TryGetValue(enemy, out var reverseMap))
                        reverseMap.Remove(clan);
                }
                ActiveFeuds.Remove(clan);
            }

            AllFeudRecords.RemoveAll(r => r.ClanA == clan || r.ClanB == clan);
        }

        public static bool IsManualWarPair(Clan clanA, Clan clanB)
        {
            if (clanA == null || clanB == null || clanA == clanB)
                return false;
            return ManualWars.Contains(MakePairKey(clanA, clanB));
        }

        public static void DeclareManualClanWar(Clan initiator, Clan target)
        {
            if (initiator == null || target == null || initiator == target)
                return;

            var settings = ClanFeudSettings.Get();
            string pairKey = MakePairKey(initiator, target);
            bool alreadyAtWar = AreClansFeuding(initiator, target);

            ManualWars.Add(pairKey);
            if (!alreadyAtWar)
            {
                WarScores.Remove(pairKey);
                WarStartDays[pairKey] = GetCurrentCampaignDays();
            }
            else
            {
                EnsureWarStartRecorded(initiator, target);
            }

            Hero leaderA = initiator.Leader ?? Hero.MainHero;
            Hero leaderB = target.Leader;
            if (leaderA != null && leaderB != null)
            {
                int current = CharacterRelationManager.GetHeroRelation(leaderA, leaderB);
                int targetRel = Math.Min(current - 25, settings.FeudRelationThreshold);
                int delta = targetRel - current;
                if (delta < 0)
                {
                    try
                    {
                        ChangeRelationAction.ApplyRelationChangeBetweenHeroes(leaderA, leaderB, delta, showQuickNotification: true);
                    }
                    catch
                    {
                        CharacterRelationManager.SetHeroRelation(leaderA, leaderB, Math.Max(-100, targetRel));
                    }
                }
            }

            EvaluateSingleClanPair(initiator, target);
        }

        public static void MakePeaceBetweenClans(Clan clanA, Clan clanB)
        {
            if (clanA == null || clanB == null || clanA == clanB)
                return;

            var settings = ClanFeudSettings.Get();
            string pairKey = MakePairKey(clanA, clanB);
            ManualWars.Remove(pairKey);
            WarScores.Remove(pairKey);
            WarStartDays.Remove(pairKey);

            int peaceFloor = Math.Min(100, settings.FeudRelationThreshold + 12);
            var heroesA = Hero.AllAliveHeroes.Where(h => h.Clan == clanA && IsEligibleFeudHero(h)).ToList();
            var heroesB = Hero.AllAliveHeroes.Where(h => h.Clan == clanB && IsEligibleFeudHero(h)).ToList();

            for (int i = 0; i < heroesA.Count; i++)
            {
                for (int j = 0; j < heroesB.Count; j++)
                {
                    int rel = CharacterRelationManager.GetHeroRelation(heroesA[i], heroesB[j]);
                    if (rel <= settings.FeudRelationThreshold)
                    {
                        CharacterRelationManager.SetHeroRelation(heroesA[i], heroesB[j], peaceFloor);
                    }
                }
            }

            EvaluateSingleClanPair(clanA, clanB);
        }

        public static int CalculatePeaceGoldCost(Clan playerClan, Clan enemyClan)
        {
            var settings = ClanFeudSettings.Get();
            if (enemyClan == null)
                return settings.BasePeaceGoldCost;

            int effectiveRel = GetEffectiveGrudgeRelation(playerClan, enemyClan);
            int grudgeDepth = Math.Max(0, -effectiveRel);
            int tierFactor = Math.Max(1, enemyClan.Tier) * 3500;
            int warScore = GetWarScoreFor(playerClan, enemyClan);
            int daysAtWar = GetDaysAtWar(playerClan, enemyClan);

            int scoreAdjustment = warScore >= 0 ? -(warScore * 350) : (-warScore * 250);
            int exhaustionDiscount = daysAtWar > settings.MinDaysBeforePeaceOffer
                ? Math.Min(12000, (daysAtWar - settings.MinDaysBeforePeaceOffer) * 250)
                : 0;

            return Math.Max(0, settings.BasePeaceGoldCost + tierFactor + (grudgeDepth * 260) + scoreAdjustment - exhaustionDiscount);
        }

        public static int GetLeaderRelation(Clan clanA, Clan clanB)
        {
            Hero leaderA = clanA?.Leader ?? Hero.MainHero;
            Hero leaderB = clanB?.Leader;
            if (leaderA == null || leaderB == null)
                return 0;
            return CharacterRelationManager.GetHeroRelation(leaderA, leaderB);
        }

        public static ClanDiplomaticStance GetStance(Clan clanA, Clan clanB)
        {
            if (clanA == null || clanB == null || clanA == clanB)
                return ClanDiplomaticStance.Neutral;

            if (AreClansFeuding(clanA, clanB))
                return ClanDiplomaticStance.Enemy;

            var settings = ClanFeudSettings.Get();
            if (IsPairAllowed(clanA, clanB, settings) && GetLeaderRelation(clanA, clanB) >= settings.AllyRelationThreshold)
                return ClanDiplomaticStance.Ally;

            return ClanDiplomaticStance.Neutral;
        }

        public static List<Clan> GetAllEligibleForeignClansForPlayer()
        {
            var result = new List<Clan>();
            var settings = ClanFeudSettings.Get();
            Clan playerClan = Clan.PlayerClan;
            if (playerClan == null || Clan.All == null)
                return result;

            for (int i = 0; i < Clan.All.Count; i++)
            {
                Clan other = Clan.All[i];
                if (other == null || other == playerClan || other.IsEliminated || other.IsBanditFaction)
                    continue;

                if (IsPairAllowed(playerClan, other, settings) || IsManualWarPair(playerClan, other))
                {
                    result.Add(other);
                }
            }

            return result;
        }

        public static List<Clan> GetPlayerAlliedClans()
        {
            var allies = new List<Clan>();
            var foreign = GetAllEligibleForeignClansForPlayer();
            for (int i = 0; i < foreign.Count; i++)
            {
                if (GetStance(Clan.PlayerClan, foreign[i]) == ClanDiplomaticStance.Ally)
                {
                    allies.Add(foreign[i]);
                }
            }
            return allies;
        }

        public static bool HasAnyFeud(Clan clan)
        {
            if (clan == null || !ClanFeudSettings.Get().EnableMod)
                return false;

            return ActiveFeuds.TryGetValue(clan, out var map) && map.Count > 0;
        }

        public static bool AreClansFeuding(Clan clan1, Clan clan2)
        {
            if (clan1 == null || clan2 == null || clan1 == clan2 || clan1.IsEliminated || clan2.IsEliminated || !ClanFeudSettings.Get().EnableMod)
                return false;

            if (clan1.MapFaction == clan2.MapFaction || (clan1.Kingdom != null && clan1.Kingdom == clan2.Kingdom))
                return false;

            if (ActiveFeuds.TryGetValue(clan1, out var map) && map.ContainsKey(clan2))
                return true;

            return IsManualWarPair(clan1, clan2);
        }

        public static FeudRecord GetFeudRecord(Clan clan1, Clan clan2)
        {
            if (clan1 == null || clan2 == null)
                return null;

            return ActiveFeuds.TryGetValue(clan1, out var map) && map.TryGetValue(clan2, out var rec)
                ? rec
                : null;
        }

        public static Clan GetOwningClan(Settlement settlement) => settlement?.OwnerClan;

        public static Clan GetOwningClan(PartyBase partyBase)
        {
            if (partyBase == null)
                return null;

            if (partyBase.IsSettlement)
                return partyBase.Settlement?.OwnerClan;

            if (partyBase.IsMobile)
                return GetOwningClan(partyBase.MobileParty);

            return partyBase.Owner?.Clan;
        }

        public static Clan GetOwningClan(MobileParty party)
        {
            if (party == null || party.IsBandit)
                return null;

            if (party.IsLordParty)
                return party.LeaderHero?.Clan ?? party.ActualClan;

            if (party.IsCaravan)
            {
                if (party.Party?.Owner?.Clan != null)
                    return party.Party.Owner.Clan;

                if (party.ActualClan != null && !party.ActualClan.IsBanditFaction)
                    return party.ActualClan;

                if (ClanFeudSettings.Get().AllowTownNotableCaravans)
                {
                    Clan notableTownClan = party.Party?.Owner?.CurrentSettlement?.OwnerClan
                                           ?? party.HomeSettlement?.OwnerClan;
                    if (notableTownClan != null && !notableTownClan.IsBanditFaction)
                        return notableTownClan;
                }

                return null;
            }

            if (party.IsVillager)
            {
                Settlement home = party.HomeSettlement;
                if (home != null)
                {
                    return home.Village?.Bound?.OwnerClan ?? home.OwnerClan;
                }
                return null;
            }

            if (party.ActualClan != null && !party.ActualClan.IsBanditFaction)
                return party.ActualClan;

            return party.LeaderHero?.Clan;
        }

        public static bool IsClanEligible(Clan clan, ClanFeudSettings settings)
        {
            if (clan == null || clan.IsEliminated || clan.IsBanditFaction)
                return false;

            if (string.Equals(clan.StringId, "neutral", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(clan.StringId, "test_clan", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (clan == Clan.PlayerClan)
            {
                if (!settings.IncludePlayerClan)
                    return false;

                return clan.Kingdom != null || settings.AllowIndependentPlayerClan;
            }

            if (clan.Kingdom == null)
                return false;

            bool isRulerClan = clan.Kingdom.RulingClan == clan;
            if (isRulerClan && !settings.IncludeRulerClans)
                return false;

            if (clan.IsMinorFaction || clan.IsClanTypeMercenary)
                return settings.IncludeMinorFactions;

            return clan.IsNoble || isRulerClan || (clan.Fiefs != null && clan.Fiefs.Count > 0);
        }

        public static bool IsPairAllowed(Clan clanA, Clan clanB, ClanFeudSettings settings)
        {
            if (clanA == null || clanB == null || clanA == clanB)
                return false;

            if (clanA.MapFaction == clanB.MapFaction)
                return false;

            if (clanA.Kingdom != null && clanA.Kingdom == clanB.Kingdom)
                return false;

            if (clanA.Kingdom == null && clanB.Kingdom == null)
                return false;

            return IsClanEligible(clanA, settings) && IsClanEligible(clanB, settings);
        }

        public static bool IsEligibleFeudHero(Hero hero)
        {
            if (hero == null || !hero.IsAlive || hero.IsChild || hero.Clan == null)
                return false;

            return hero.IsLord || hero == hero.Clan.Leader || hero == Hero.MainHero;
        }

        public static void ApplyExecutionClanGrudge(Hero victim, Clan victimClan, Hero executer, Clan executerClan)
        {
            var settings = ClanFeudSettings.Get();
            if (victimClan == null || executerClan == null || victimClan == executerClan)
                return;

            if (victimClan.IsEliminated || executerClan.IsEliminated)
            {
                RefreshAllFeuds(silent: true);
                return;
            }

            int penalty = -Math.Abs(settings.ExecutionGrudgePenalty);
            var victimLords = Hero.AllAliveHeroes.Where(h => h.Clan == victimClan && IsEligibleFeudHero(h)).ToList();
            var executerLords = Hero.AllAliveHeroes.Where(h => h.Clan == executerClan && IsEligibleFeudHero(h)).ToList();

            if (victimLords.Count > 0 && executerLords.Count > 0)
            {
                Hero primaryVictimHero = (victimClan.Leader != null && victimClan.Leader.IsAlive)
                    ? victimClan.Leader
                    : victimLords[0];

                Hero primaryExecHero = (executer != null && executer.IsAlive)
                    ? executer
                    : ((executerClan.Leader != null && executerClan.Leader.IsAlive) ? executerClan.Leader : executerLords[0]);

                try
                {
                    ChangeRelationAction.ApplyRelationChangeBetweenHeroes(
                        primaryVictimHero,
                        primaryExecHero,
                        penalty,
                        showQuickNotification: false);
                }
                catch
                {
                }

                int guaranteedFeudFloor = Math.Max(-100, settings.FeudRelationThreshold - 10);
                for (int i = 0; i < victimLords.Count; i++)
                {
                    Hero vHero = victimLords[i];
                    for (int j = 0; j < executerLords.Count; j++)
                    {
                        Hero eHero = executerLords[j];
                        int current = CharacterRelationManager.GetHeroRelation(vHero, eHero);
                        int target = current + penalty;

                        if (vHero == primaryVictimHero && (eHero == primaryExecHero || eHero == executerClan.Leader))
                        {
                            target = Math.Min(target, guaranteedFeudFloor);
                        }

                        target = Math.Max(-100, Math.Min(100, target));
                        if (target < current)
                        {
                            CharacterRelationManager.SetHeroRelation(vHero, eHero, target);
                        }
                    }
                }
            }

            EvaluateSingleClanPair(victimClan, executerClan);
        }

        public static void RefreshAllFeuds(bool silent)
        {
            var settings = ClanFeudSettings.Get();
            if (!settings.EnableMod || Campaign.Current == null || Clan.All == null)
            {
                ActiveFeuds.Clear();
                AllFeudRecords.Clear();
                return;
            }

            var previousPairs = new HashSet<string>();
            foreach (var rec in AllFeudRecords)
            {
                previousPairs.Add(MakePairKey(rec.ClanA, rec.ClanB));
            }

            var lordsByClan = new Dictionary<Clan, List<Hero>>();
            foreach (Hero hero in Hero.AllAliveHeroes)
            {
                if (!IsEligibleFeudHero(hero))
                    continue;

                if (!lordsByClan.TryGetValue(hero.Clan, out var list))
                {
                    list = new List<Hero>(6);
                    lordsByClan[hero.Clan] = list;
                }
                list.Add(hero);
            }

            var candidateClans = new List<Clan>();
            for (int i = 0; i < Clan.All.Count; i++)
            {
                Clan c = Clan.All[i];
                if (c != null && !c.IsEliminated && !c.IsBanditFaction)
                {
                    candidateClans.Add(c);
                }
            }

            var newRecords = new List<FeudRecord>();
            var newMap = new Dictionary<Clan, Dictionary<Clan, FeudRecord>>();
            int threshold = settings.FeudRelationThreshold;

            for (int i = 0; i < candidateClans.Count; i++)
            {
                Clan clanA = candidateClans[i];
                lordsByClan.TryGetValue(clanA, out List<Hero> heroesA);

                for (int j = i + 1; j < candidateClans.Count; j++)
                {
                    Clan clanB = candidateClans[j];
                    if (clanA.MapFaction == clanB.MapFaction || (clanA.Kingdom != null && clanA.Kingdom == clanB.Kingdom))
                        continue;

                    bool manual = IsManualWarPair(clanA, clanB);
                    if (!manual && !IsPairAllowed(clanA, clanB, settings))
                        continue;

                    Hero hA = null;
                    Hero hB = null;
                    int worst = int.MaxValue;
                    bool relationFeud = false;

                    if (heroesA != null && heroesA.Count > 0 &&
                        lordsByClan.TryGetValue(clanB, out List<Hero> heroesB) && heroesB.Count > 0)
                    {
                        relationFeud = TryFindWorstRelation(heroesA, heroesB, threshold, out hA, out hB, out worst);
                    }

                    if (relationFeud || manual)
                    {
                        var record = new FeudRecord
                        {
                            ClanA = clanA,
                            ClanB = clanB,
                            TriggerHeroA = hA ?? clanA.Leader ?? (heroesA != null && heroesA.Count > 0 ? heroesA[0] : Hero.MainHero),
                            TriggerHeroB = hB ?? clanB.Leader,
                            WorstRelation = worst == int.MaxValue ? GetLeaderRelation(clanA, clanB) : worst,
                            IsManualWar = manual
                        };

                        EnsureWarStartRecorded(clanA, clanB);
                        newRecords.Add(record);
                        AddToMap(newMap, clanA, clanB, record);
                        AddToMap(newMap, clanB, clanA, record);
                    }
                }
            }

            var currentKeys = new HashSet<string>(newRecords.Select(r => MakePairKey(r.ClanA, r.ClanB)));
            foreach (var oldRec in AllFeudRecords)
            {
                string oldKey = MakePairKey(oldRec.ClanA, oldRec.ClanB);
                if (!currentKeys.Contains(oldKey))
                {
                    WarScores.Remove(oldKey);
                    WarStartDays.Remove(oldKey);
                    if (!silent && !oldRec.ClanA.IsEliminated && !oldRec.ClanB.IsEliminated)
                    {
                        NotifyFeudEnded(oldRec, settings);
                    }
                }
            }

            ActiveFeuds.Clear();
            foreach (var kvp in newMap)
            {
                ActiveFeuds[kvp.Key] = kvp.Value;
            }

            AllFeudRecords.Clear();
            AllFeudRecords.AddRange(newRecords);

            if (!silent)
            {
                foreach (var rec in newRecords)
                {
                    if (!previousPairs.Contains(MakePairKey(rec.ClanA, rec.ClanB)))
                    {
                        NotifyFeudStarted(rec, settings);
                    }
                }
            }
        }

        public static void EvaluateSingleClanPair(Clan clanA, Clan clanB)
        {
            var settings = ClanFeudSettings.Get();
            if (!settings.EnableMod || clanA == null || clanB == null || clanA == clanB)
                return;

            bool wasFeuding = ActiveFeuds.TryGetValue(clanA, out var existingMap) && existingMap.ContainsKey(clanB);
            FeudRecord oldRecord = GetFeudRecord(clanA, clanB);

            bool sameRealm = clanA.MapFaction == clanB.MapFaction || (clanA.Kingdom != null && clanA.Kingdom == clanB.Kingdom);
            bool manual = !sameRealm && !clanA.IsEliminated && !clanB.IsEliminated && IsManualWarPair(clanA, clanB);
            bool nowFeuding = manual;

            Hero trigA = null;
            Hero trigB = null;
            int worst = int.MaxValue;

            if (!sameRealm && (manual || IsPairAllowed(clanA, clanB, settings)))
            {
                var heroesA = Hero.AllAliveHeroes.Where(h => h.Clan == clanA && IsEligibleFeudHero(h)).ToList();
                var heroesB = Hero.AllAliveHeroes.Where(h => h.Clan == clanB && IsEligibleFeudHero(h)).ToList();

                if (heroesA.Count > 0 && heroesB.Count > 0)
                {
                    bool relTrigger = TryFindWorstRelation(heroesA, heroesB, settings.FeudRelationThreshold, out trigA, out trigB, out worst);
                    nowFeuding = relTrigger || manual;
                }

                if (trigA == null) trigA = clanA.Leader ?? (heroesA.Count > 0 ? heroesA[0] : Hero.MainHero);
                if (trigB == null) trigB = clanB.Leader ?? (heroesB.Count > 0 ? heroesB[0] : null);
                if (worst == int.MaxValue) worst = GetLeaderRelation(clanA, clanB);
            }

            if (nowFeuding)
            {
                EnsureWarStartRecorded(clanA, clanB);

                if (wasFeuding && oldRecord != null)
                {
                    oldRecord.TriggerHeroA = oldRecord.ClanA == clanA ? trigA : trigB;
                    oldRecord.TriggerHeroB = oldRecord.ClanA == clanA ? trigB : trigA;
                    oldRecord.WorstRelation = worst;
                    oldRecord.IsManualWar = manual;
                }
                else
                {
                    var rec = new FeudRecord
                    {
                        ClanA = clanA,
                        ClanB = clanB,
                        TriggerHeroA = trigA,
                        TriggerHeroB = trigB,
                        WorstRelation = worst,
                        IsManualWar = manual
                    };

                    AllFeudRecords.Add(rec);
                    AddToMap(ActiveFeuds, clanA, clanB, rec);
                    AddToMap(ActiveFeuds, clanB, clanA, rec);
                    NotifyFeudStarted(rec, settings);
                }
            }
            else if (wasFeuding && oldRecord != null)
            {
                if (ActiveFeuds.TryGetValue(clanA, out var mapA)) mapA.Remove(clanB);
                if (ActiveFeuds.TryGetValue(clanB, out var mapB)) mapB.Remove(clanA);
                AllFeudRecords.Remove(oldRecord);
                ResetWarScore(clanA, clanB);
                WarStartDays.Remove(MakePairKey(clanA, clanB));

                if (!clanA.IsEliminated && !clanB.IsEliminated)
                {
                    NotifyFeudEnded(oldRecord, settings);
                }
            }
        }

        private static bool TryFindWorstRelation(
            List<Hero> heroesA,
            List<Hero> heroesB,
            int threshold,
            out Hero worstHeroA,
            out Hero worstHeroB,
            out int worstRelation)
        {
            worstHeroA = null;
            worstHeroB = null;
            worstRelation = int.MaxValue;

            for (int i = 0; i < heroesA.Count; i++)
            {
                Hero hA = heroesA[i];
                for (int j = 0; j < heroesB.Count; j++)
                {
                    Hero hB = heroesB[j];
                    int rel = CharacterRelationManager.GetHeroRelation(hA, hB);
                    if (rel < worstRelation)
                    {
                        worstRelation = rel;
                        worstHeroA = hA;
                        worstHeroB = hB;
                    }
                }
            }

            return worstHeroA != null && worstRelation <= threshold;
        }

        private static void AddToMap(
            Dictionary<Clan, Dictionary<Clan, FeudRecord>> root,
            Clan key,
            Clan target,
            FeudRecord rec)
        {
            if (!root.TryGetValue(key, out var inner))
            {
                inner = new Dictionary<Clan, FeudRecord>();
                root[key] = inner;
            }
            inner[target] = rec;
        }

        public static string MakePairKey(Clan a, Clan b)
        {
            string idA = a?.StringId ?? "";
            string idB = b?.StringId ?? "";
            return string.CompareOrdinal(idA, idB) <= 0 ? idA + "|" + idB : idB + "|" + idA;
        }

        private static void NotifyFeudStarted(FeudRecord rec, ClanFeudSettings settings)
        {
            bool involvesPlayer = rec.ClanA == Clan.PlayerClan || rec.ClanB == Clan.PlayerClan;
            if (involvesPlayer)
            {
                Clan enemy = rec.GetOpponent(Clan.PlayerClan);
                string realm = enemy.Kingdom != null ? enemy.Kingdom.Name.ToString() : "Independent";
                string cause = rec.IsManualWar
                    ? "Declared via Clan Diplomacy"
                    : $"{rec.TriggerHeroA?.Name} & {rec.TriggerHeroB?.Name}: {rec.WorstRelation}";

                string msg = $"[Clan War] {Clan.PlayerClan.Name} and {enemy.Name} ({realm}) are now at Clan War! Marked in Orange on the map ({cause}).";
                InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFFFF8C1Au)));

                if (settings.ShowPlayerFeudPopup && !rec.IsManualWar)
                {
                    string body =
                        $"Hostility between {rec.TriggerHeroA?.Name} and {rec.TriggerHeroB?.Name} (Relation: {rec.WorstRelation}) has ignited a Clan War with {enemy.Name} ({realm})!\n\n" +
                        $"• {enemy.Name}'s parties and fiefs are marked in Orange on the campaign map.\n" +
                        $"• Hostile actions against their parties, caravans, and villages are enabled.\n" +
                        $"• Losing clans may send peace envoys over time (delayed if your blood grudge is deeply negative).";

                    InformationManager.ShowInquiry(new InquiryData(
                        "Clan Blood Feud Declared!",
                        body,
                        true,
                        false,
                        "To Arms!",
                        null,
                        null,
                        null));
                }
            }
            else if (settings.ShowGlobalFeudMessages)
            {
                string msg = $"[Blood Feud] {rec.ClanA.Name} and {rec.ClanB.Name} have entered a cross-kingdom clan war ({rec.WorstRelation}).";
                InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFFE59A38u)));
            }
        }

        private static void NotifyFeudEnded(FeudRecord rec, ClanFeudSettings settings)
        {
            bool involvesPlayer = rec.ClanA == Clan.PlayerClan || rec.ClanB == Clan.PlayerClan;
            if (involvesPlayer)
            {
                Clan enemy = rec.GetOpponent(Clan.PlayerClan);
                string msg = $"[Clan Peace] The clan war between {Clan.PlayerClan.Name} and {enemy.Name} has ended.";
                InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFF4EC978u)));
            }
            else if (settings.ShowGlobalFeudMessages)
            {
                string msg = $"[Clan Peace] {rec.ClanA.Name} and {rec.ClanB.Name} have ended their clan war.";
                InformationManager.DisplayMessage(new InformationMessage(msg, Color.FromUint(0xFF9AC9A6u)));
            }
        }
    }
}