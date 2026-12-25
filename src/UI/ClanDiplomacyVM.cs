using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using HarmonyLib;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.ClanManagement;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;

namespace ClanBloodFeuds.UI
{
    internal static class NativeVmFactory
    {
        private static Type _bannerVmType;
        private static ConstructorInfo _bannerBoolCtor;
        private static ConstructorInfo _bannerSingleCtor;
        private static bool _bannerResolved;

        private static Type _heroVmType;
        private static ConstructorInfo _heroBoolCtor;
        private static ConstructorInfo _heroSingleCtor;
        private static bool _heroResolved;

        public static ViewModel CreateBannerVM(Banner banner, ClanManagementVM referenceVm = null)
        {
            if (banner == null)
                return null;

            if (!_bannerResolved)
            {
                _bannerVmType = referenceVm?.GetType().GetProperty("ClanBanner")?.PropertyType
                    ?? AccessTools.TypeByName("TaleWorlds.Core.ViewModelCollection.ImageIdentifiers.BannerImageIdentifierVM")
                    ?? AccessTools.TypeByName("TaleWorlds.Core.ImageIdentifierVM");

                if (_bannerVmType != null)
                {
                    _bannerBoolCtor = _bannerVmType.GetConstructor(new[] { typeof(Banner), typeof(bool) });
                    _bannerSingleCtor = _bannerVmType.GetConstructor(new[] { typeof(Banner) });
                }
                _bannerResolved = true;
            }

            try
            {
                if (_bannerBoolCtor != null)
                    return _bannerBoolCtor.Invoke(new object[] { banner, true }) as ViewModel;
                if (_bannerSingleCtor != null)
                    return _bannerSingleCtor.Invoke(new object[] { banner }) as ViewModel;
            }
            catch
            {
            }

            return null;
        }

        public static ViewModel CreateHeroVM(Hero hero, ClanManagementVM referenceVm = null)
        {
            if (hero == null)
                return null;

            if (!_heroResolved)
            {
                _heroVmType = referenceVm?.GetType().GetProperty("Leader")?.PropertyType
                    ?? AccessTools.TypeByName("TaleWorlds.CampaignSystem.ViewModelCollection.HeroVM");

                if (_heroVmType != null)
                {
                    _heroBoolCtor = _heroVmType.GetConstructor(new[] { typeof(Hero), typeof(bool) });
                    _heroSingleCtor = _heroVmType.GetConstructor(new[] { typeof(Hero) });
                }
                _heroResolved = true;
            }

            try
            {
                if (_heroBoolCtor != null)
                    return _heroBoolCtor.Invoke(new object[] { hero, false }) as ViewModel;
                if (_heroSingleCtor != null)
                    return _heroSingleCtor.Invoke(new object[] { hero }) as ViewModel;
            }
            catch
            {
            }

            return null;
        }
    }

    internal static class ClanUiLayoutFixer
    {
        private static WeakReference<Widget> _lastSizedRoot;

        public static void ResetCache()
        {
            _lastSizedRoot = null;
        }

        public static void Tick()
        {
            try
            {
                ScreenBase topScreen = ScreenManager.TopScreen;
                if (topScreen == null ||
                    topScreen.GetType().Name.IndexOf("Clan", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return;
                }

                if (ClanManagementVMMixin.GetActiveMixin() == null || topScreen.Layers == null)
                    return;

                Widget activeRoot = null;
                ButtonWidget diplomacyBtn = null;

                for (int i = 0; i < topScreen.Layers.Count; i++)
                {
                    if (topScreen.Layers[i] is GauntletLayer gauntletLayer &&
                        gauntletLayer.UIContext?.Root != null &&
                        gauntletLayer.UIContext.EventManager != null)
                    {
                        Widget root = gauntletLayer.UIContext.Root;
                        if (_lastSizedRoot != null &&
                            _lastSizedRoot.TryGetTarget(out Widget prevRoot) &&
                            ReferenceEquals(prevRoot, root))
                        {
                            return;
                        }

                        if (FindWidgetById(root, "ClanDiplomacyHeaderTabButton") is ButtonWidget found &&
                            found.EventManager != null)
                        {
                            activeRoot = root;
                            diplomacyBtn = found;
                            break;
                        }
                    }
                }

                if (activeRoot == null || diplomacyBtn == null)
                    return;

                ApplyOneShotHeaderTabDimensions(diplomacyBtn);
                _lastSizedRoot = new WeakReference<Widget>(activeRoot);
            }
            catch
            {
                _lastSizedRoot = null;
            }
        }

        private static void ApplyOneShotHeaderTabDimensions(ButtonWidget diplomacyBtn)
        {
            Widget tabStrip = diplomacyBtn.ParentWidget;
            if (tabStrip == null)
                return;

            var tabButtons = new List<ButtonWidget>();
            ButtonWidget referenceMiddleTab = null;

            for (int i = 0; i < tabStrip.ChildCount; i++)
            {
                if (tabStrip.GetChild(i) is ButtonWidget btn && btn.EventManager != null)
                {
                    tabButtons.Add(btn);
                    if (btn != diplomacyBtn && i > 0 && i < tabStrip.ChildCount - 1 && referenceMiddleTab == null)
                    {
                        referenceMiddleTab = btn;
                    }
                }
            }

            if (referenceMiddleTab != null)
            {
                diplomacyBtn.HeightSizePolicy = referenceMiddleTab.HeightSizePolicy;
                diplomacyBtn.SuggestedHeight = referenceMiddleTab.SuggestedHeight;
                diplomacyBtn.VerticalAlignment = referenceMiddleTab.VerticalAlignment;
                diplomacyBtn.PositionYOffset = referenceMiddleTab.PositionYOffset;
                diplomacyBtn.MarginTop = referenceMiddleTab.MarginTop;
                diplomacyBtn.MarginBottom = referenceMiddleTab.MarginBottom;
                diplomacyBtn.MarginLeft = referenceMiddleTab.MarginLeft;
                diplomacyBtn.MarginRight = referenceMiddleTab.MarginRight;
            }

            if (tabButtons.Count >= 5)
            {
                float targetWidth = tabButtons.Count >= 6 ? 162f : 192f;
                for (int i = 0; i < tabButtons.Count; i++)
                {
                    tabButtons[i].WidthSizePolicy = SizePolicy.Fixed;
                    tabButtons[i].SuggestedWidth = targetWidth;
                }
            }
        }

        private static Widget FindWidgetById(Widget current, string id)
        {
            if (current == null)
                return null;

            if (string.Equals(current.Id, id, StringComparison.Ordinal))
                return current;

            for (int i = 0; i < current.ChildCount; i++)
            {
                Widget found = FindWidgetById(current.GetChild(i), id);
                if (found != null)
                    return found;
            }

            return null;
        }
    }

    [ViewModelMixin("RefreshValues")]
    public class ClanManagementVMMixin : BaseViewModelMixin<ClanManagementVM>
    {
        private static WeakReference<ClanManagementVMMixin> _activeMixin;

        private ClanDiplomacyTabVM _clanDiplomacy;
        private bool _isClanDiplomacySelected;
        private bool _suppressVanillaTabDeselect;

        public ClanManagementVMMixin(ClanManagementVM vm) : base(vm)
        {
            _clanDiplomacy = new ClanDiplomacyTabVM(vm);
            _activeMixin = new WeakReference<ClanManagementVMMixin>(this);
        }

        internal static ClanManagementVMMixin GetActiveMixin()
        {
            return _activeMixin != null && _activeMixin.TryGetTarget(out var mixin) && mixin.ViewModel != null
                ? mixin
                : null;
        }

        internal static void NotifyVanillaTabSelected(ClanManagementVM instance)
        {
            if (_activeMixin != null && _activeMixin.TryGetTarget(out var mixin))
            {
                if (mixin._suppressVanillaTabDeselect)
                    return;

                if (instance == null || mixin.ViewModel == null || ReferenceEquals(mixin.ViewModel, instance))
                {
                    mixin.IsClanDiplomacySelected = false;
                }
            }
        }

        [DataSourceProperty]
        public string ClanDiplomacyTabText => "Diplomacy";

        [DataSourceProperty]
        public ClanDiplomacyTabVM ClanDiplomacy
        {
            get => _clanDiplomacy;
            set
            {
                if (_clanDiplomacy != value)
                {
                    _clanDiplomacy = value;
                    ViewModel?.OnPropertyChangedWithValue(value, nameof(ClanDiplomacy));
                }
            }
        }

        [DataSourceProperty]
        public bool IsClanDiplomacySelected
        {
            get => _isClanDiplomacySelected;
            set
            {
                if (_isClanDiplomacySelected != value)
                {
                    _isClanDiplomacySelected = value;
                    ViewModel?.OnPropertyChangedWithValue(value, nameof(IsClanDiplomacySelected));
                }
            }
        }

        [DataSourceMethod]
        public void ExecuteSelectClanDiplomacy()
        {
            ClanManagementVM vm = ViewModel;
            if (vm == null)
                return;

            _suppressVanillaTabDeselect = true;
            try
            {
                vm.SetSelectedCategory(0);
            }
            catch
            {
            }
            finally
            {
                _suppressVanillaTabDeselect = false;
            }

            if (vm.ClanMembers != null) vm.ClanMembers.IsSelected = false;
            if (vm.ClanParties != null) vm.ClanParties.IsSelected = false;
            if (vm.ClanFiefs != null) vm.ClanFiefs.IsSelected = false;
            if (vm.ClanIncome != null) vm.ClanIncome.IsSelected = false;

            IsClanDiplomacySelected = true;
            _clanDiplomacy?.RefreshAll();
        }

        public override void OnRefresh()
        {
            _clanDiplomacy?.RefreshAll();
        }

        public override void OnFinalize()
        {
            ClanUiLayoutFixer.ResetCache();
            _clanDiplomacy?.OnFinalize();
            base.OnFinalize();
        }
    }

    public class ClanNoblePortraitItemVM : ViewModel
    {
        private ViewModel _nobleHero;

        public ClanNoblePortraitItemVM(Hero hero, ClanManagementVM referenceVm)
        {
            _nobleHero = NativeVmFactory.CreateHeroVM(hero, referenceVm);
        }

        [DataSourceProperty]
        public ViewModel NobleHero
        {
            get => _nobleHero;
            set { if (_nobleHero != value) { _nobleHero = value; OnPropertyChangedWithValue(value, nameof(NobleHero)); } }
        }
    }

    public class ClanDiplomacyTabVM : ViewModel
    {
        private const float MaxHalfBarWidth = 334f;

        private sealed class MarriagePair
        {
            public Hero OurHero;
            public Hero TheirHero;
        }

        private sealed class ClanMetrics
        {
            public int AdultNobles;
            public int LordParties;
            public int Fiefs;
            public int PrisonersHeld;
            public int Renown;
            public int TotalStrength;
        }

        private readonly ClanManagementVM _parentClanVm;
        private readonly List<MarriagePair> _eligibleCouples = new List<MarriagePair>();
        private readonly List<Kingdom> _availableKingdoms = new List<Kingdom>();
        private int _kingdomFilterIndex;
        private int _marriageIndex;

        private bool _isWarsExpanded = true;
        private bool _isAlliesExpanded = true;
        private bool _isNeutralsExpanded = true;

        private Clan _selectedClan;
        private MBBindingList<ClanDiplomacyItemVM> _enemyClans = new MBBindingList<ClanDiplomacyItemVM>();
        private MBBindingList<ClanDiplomacyItemVM> _alliedClans = new MBBindingList<ClanDiplomacyItemVM>();
        private MBBindingList<ClanDiplomacyItemVM> _neutralClans = new MBBindingList<ClanDiplomacyItemVM>();
        private MBBindingList<ClanStatComparisonRowVM> _statComparisons = new MBBindingList<ClanStatComparisonRowVM>();
        private MBBindingList<ClanNoblePortraitItemVM> _playerOtherLords = new MBBindingList<ClanNoblePortraitItemVM>();
        private MBBindingList<ClanNoblePortraitItemVM> _selectedOtherLords = new MBBindingList<ClanNoblePortraitItemVM>();

        private string _kingdomFilterButtonText = "Kingdom: All";
        private string _warsHeaderText = "Wars (0)";
        private string _alliesHeaderText = "Alliances (0)";
        private string _neutralsHeaderText = "Other Clans (0)";
        private bool _showWarsList;
        private bool _showNoWarsHint = true;
        private bool _showAlliesList;
        private bool _showNoAlliesHint = true;
        private bool _showNeutralsList;
        private string _noWarsHintText = "No active Clan Wars.";
        private string _noAlliesHintText = "No Allied Clans yet.";

        private bool _hasSelectedClan;
        private ViewModel _playerClanBanner;
        private ViewModel _playerLeader;
        private bool _hasPlayerOtherLords;
        private string _playerClanNameText = "";
        private string _playerKingdomNameText = "";

        private ViewModel _selectedClanBanner;
        private ViewModel _selectedClanLeader;
        private bool _hasSelectedOtherLords;
        private string _selectedClanTitle = "";
        private string _selectedKingdomAndLeaderText = "";

        private Color _selectedStatusBadgeColor = Color.FromUint(0xFF2B231Cu);
        private string _selectedStatusBadgeText = "";
        private string _centerRelationSummaryText = "";
        private string _selectedStanceReasonText = "";
        private string _centerPactBonusText = "";

        private string _warActionButtonText = "";
        private string _warActionStatusText = "";
        private bool _canExecuteWarAction;

        private bool _hasMarriageMatch;
        private ViewModel _ourMarriageHero;
        private ViewModel _theirMarriageHero;
        private string _marriageCandidateText = "";
        private string _marriageButtonText = "Propose Marriage";
        private bool _canCycleMarriageMatch;
        private bool _canExecuteMarriage;

        private string _influenceSupportInfoText = "";
        private string _influenceSupportButtonText = "Request Support";
        private bool _canRequestInfluenceSupport;

        public ClanDiplomacyTabVM(ClanManagementVM parentClanVm)
        {
            _parentClanVm = parentClanVm;
            RefreshAll();
        }

        public void RefreshAll()
        {
            if (Campaign.Current == null || Clan.PlayerClan == null)
                return;

            FeudManager.RefreshAllFeuds(silent: true);
            var settings = ClanFeudSettings.Get();
            Clan playerClan = Clan.PlayerClan;

            List<Clan> allForeign = FeudManager.GetAllEligibleForeignClansForPlayer();

            Kingdom previousFilterKingdom = (_kingdomFilterIndex > 0 && _kingdomFilterIndex - 1 < _availableKingdoms.Count)
                ? _availableKingdoms[_kingdomFilterIndex - 1]
                : null;

            _availableKingdoms.Clear();
            for (int i = 0; i < allForeign.Count; i++)
            {
                Kingdom k = allForeign[i].Kingdom;
                if (k != null && !_availableKingdoms.Contains(k))
                    _availableKingdoms.Add(k);
            }
            _availableKingdoms.Sort((a, b) => string.Compare(a.Name?.ToString(), b.Name?.ToString(), StringComparison.CurrentCultureIgnoreCase));

            if (previousFilterKingdom != null)
            {
                int foundIdx = _availableKingdoms.IndexOf(previousFilterKingdom);
                _kingdomFilterIndex = foundIdx >= 0 ? foundIdx + 1 : 0;
            }
            else
            {
                _kingdomFilterIndex = 0;
            }

            Kingdom activeKingdomFilter = _kingdomFilterIndex > 0 ? _availableKingdoms[_kingdomFilterIndex - 1] : null;
            KingdomFilterButtonText = activeKingdomFilter != null
                ? $"Filter Realm: {activeKingdomFilter.Name}"
                : $"Filter Realm: All Kingdoms ({allForeign.Count})";

            var enemies = new List<Clan>();
            var allies = new List<Clan>();
            var neutrals = new List<Clan>();

            for (int i = 0; i < allForeign.Count; i++)
            {
                Clan c = allForeign[i];
                if (activeKingdomFilter != null && c.Kingdom != activeKingdomFilter)
                    continue;

                switch (FeudManager.GetStance(playerClan, c))
                {
                    case ClanDiplomaticStance.Enemy:
                        enemies.Add(c);
                        break;
                    case ClanDiplomaticStance.Ally:
                        allies.Add(c);
                        break;
                    default:
                        neutrals.Add(c);
                        break;
                }
            }

            enemies.Sort((a, b) => FeudManager.GetWarScoreFor(playerClan, b).CompareTo(FeudManager.GetWarScoreFor(playerClan, a)));
            allies.Sort((a, b) => FeudManager.GetLeaderRelation(playerClan, b).CompareTo(FeudManager.GetLeaderRelation(playerClan, a)));
            neutrals.Sort((a, b) => string.Compare(a.Name?.ToString(), b.Name?.ToString(), StringComparison.CurrentCultureIgnoreCase));

            var visiblePool = new List<Clan>(enemies.Count + allies.Count + neutrals.Count);
            visiblePool.AddRange(enemies);
            visiblePool.AddRange(allies);
            visiblePool.AddRange(neutrals);

            if (_selectedClan == null || !visiblePool.Contains(_selectedClan))
            {
                _selectedClan = visiblePool.Count > 0 ? visiblePool[0] : null;
            }

            EnemyClans.Clear();
            for (int i = 0; i < enemies.Count; i++)
                EnemyClans.Add(new ClanDiplomacyItemVM(enemies[i], ClanDiplomaticStance.Enemy, enemies[i] == _selectedClan, _parentClanVm, OnSelectClanItem));

            AlliedClans.Clear();
            for (int i = 0; i < allies.Count; i++)
                AlliedClans.Add(new ClanDiplomacyItemVM(allies[i], ClanDiplomaticStance.Ally, allies[i] == _selectedClan, _parentClanVm, OnSelectClanItem));

            NeutralClans.Clear();
            for (int i = 0; i < neutrals.Count; i++)
                NeutralClans.Add(new ClanDiplomacyItemVM(neutrals[i], ClanDiplomaticStance.Neutral, neutrals[i] == _selectedClan, _parentClanVm, OnSelectClanItem));

            UpdateSectionVisibility(settings);
            RefreshSelectedClanDetails();
        }

        private void UpdateSectionVisibility(ClanFeudSettings settings)
        {
            WarsHeaderText = $"{(_isWarsExpanded ? "v" : ">")}  Clan Wars ({EnemyClans.Count})";
            AlliesHeaderText = $"{(_isAlliesExpanded ? "v" : ">")}  Allied Clans ({AlliedClans.Count})";
            NeutralsHeaderText = $"{(_isNeutralsExpanded ? "v" : ">")}  Other Clans ({NeutralClans.Count})";

            ShowWarsList = _isWarsExpanded && EnemyClans.Count > 0;
            ShowNoWarsHint = _isWarsExpanded && EnemyClans.Count == 0;
            NoWarsHintText = $"No active Clan Wars (War at {settings.FeudRelationThreshold} relation).";

            ShowAlliesList = _isAlliesExpanded && AlliedClans.Count > 0;
            ShowNoAlliesHint = _isAlliesExpanded && AlliedClans.Count == 0;
            NoAlliesHintText = $"No Allied Clans (Ally at +{settings.AllyRelationThreshold} relation).";

            ShowNeutralsList = _isNeutralsExpanded && NeutralClans.Count > 0;
        }

        private void OnSelectClanItem(ClanDiplomacyItemVM clicked)
        {
            if (clicked?.TargetClan == null)
                return;

            _selectedClan = clicked.TargetClan;
            _marriageIndex = 0;

            SyncSelectionAcrossLists(_selectedClan);
            RefreshSelectedClanDetails();
        }

        private void SyncSelectionAcrossLists(Clan selected)
        {
            for (int i = 0; i < EnemyClans.Count; i++)
                EnemyClans[i].IsSelected = EnemyClans[i].TargetClan == selected;
            for (int i = 0; i < AlliedClans.Count; i++)
                AlliedClans[i].IsSelected = AlliedClans[i].TargetClan == selected;
            for (int i = 0; i < NeutralClans.Count; i++)
                NeutralClans[i].IsSelected = NeutralClans[i].TargetClan == selected;
        }

        private static ClanMetrics ComputeClanMetrics(Clan clan)
        {
            var m = new ClanMetrics();
            if (clan == null)
                return m;

            float strength = 0f;
            int prisoners = 0;

            if (MobileParty.All != null)
            {
                for (int i = 0; i < MobileParty.All.Count; i++)
                {
                    MobileParty mp = MobileParty.All[i];
                    if (mp == null || !mp.IsActive || FeudManager.GetOwningClan(mp) != clan)
                        continue;

                    if (mp.IsLordParty)
                    {
                        m.LordParties++;
                        strength += CompatHelper.GetPartyStrength(mp.Party);
                        if (mp.PrisonRoster != null)
                            prisoners += mp.PrisonRoster.TotalManCount;
                    }
                }
            }

            if (clan.Fiefs != null)
            {
                m.Fiefs = clan.Fiefs.Count;
                for (int i = 0; i < clan.Fiefs.Count; i++)
                {
                    Town fief = clan.Fiefs[i];
                    if (fief?.Settlement?.Party?.PrisonRoster != null)
                    {
                        prisoners += fief.Settlement.Party.PrisonRoster.TotalManCount;
                    }
                }
            }

            m.AdultNobles = Hero.AllAliveHeroes.Count(h =>
                h.Clan == clan &&
                !h.IsChild &&
                (h.IsLord || h == clan.Leader || h.IsPlayerCompanion));

            m.PrisonersHeld = prisoners;
            m.Renown = Math.Max(0, (int)Math.Round(clan.Renown));
            m.TotalStrength = Math.Max(0, (int)Math.Round(strength));
            return m;
        }

        private void PopulateClanNoblePortraits(
            Clan clan,
            Hero leader,
            MBBindingList<ClanNoblePortraitItemVM> list,
            out bool hasItems)
        {
            list.Clear();
            if (clan != null)
            {
                var others = Hero.AllAliveHeroes
                    .Where(h => h != null &&
                                h.Clan == clan &&
                                h != leader &&
                                !h.IsChild &&
                                (h.IsLord || h.IsPlayerCompanion))
                    .OrderByDescending(h => h.IsLord)
                    .ThenByDescending(h => h.Level)
                    .Take(4)
                    .ToList();

                for (int i = 0; i < others.Count; i++)
                {
                    list.Add(new ClanNoblePortraitItemVM(others[i], _parentClanVm));
                }
            }
            hasItems = list.Count > 0;
        }

        private void RefreshSelectedClanDetails()
        {
            Clan playerClan = Clan.PlayerClan;
            if (_selectedClan == null || playerClan == null)
            {
                HasSelectedClan = false;
                return;
            }

            HasSelectedClan = true;
            var settings = ClanFeudSettings.Get();
            Clan target = _selectedClan;

            Hero playerLeaderHero = playerClan.Leader ?? Hero.MainHero;
            Hero targetLeaderHero = target.Leader;

            PlayerClanBanner = NativeVmFactory.CreateBannerVM(playerClan.Banner, _parentClanVm);
            PlayerLeader = NativeVmFactory.CreateHeroVM(playerLeaderHero, _parentClanVm);
            PlayerClanNameText = playerClan.Name?.ToString() ?? "Your Clan";
            string playerRealm = playerClan.Kingdom != null ? playerClan.Kingdom.Name.ToString() : "Independent Clan";
            PlayerKingdomNameText = $"{playerRealm}  •  Tier {playerClan.Tier}";

            PopulateClanNoblePortraits(playerClan, playerLeaderHero, PlayerOtherLords, out bool hasOurLords);
            HasPlayerOtherLords = hasOurLords;

            SelectedClanBanner = NativeVmFactory.CreateBannerVM(target.Banner, _parentClanVm);
            SelectedClanLeader = NativeVmFactory.CreateHeroVM(targetLeaderHero, _parentClanVm);
            SelectedClanTitle = target.Name?.ToString() ?? "Unknown Clan";

            string kingdomName = target.Kingdom != null ? target.Kingdom.Name.ToString() : "Independent";
            string leaderName = targetLeaderHero != null ? targetLeaderHero.Name.ToString() : "None";
            bool isRuler = target.Kingdom != null && target.Kingdom.RulingClan == target;
            SelectedKingdomAndLeaderText = $"Tier {target.Tier}  •  {kingdomName}{(isRuler ? " (Ruler)" : "")}  •  {leaderName}";

            PopulateClanNoblePortraits(target, targetLeaderHero, SelectedOtherLords, out bool hasTheirLords);
            HasSelectedOtherLords = hasTheirLords;

            ClanDiplomaticStance stance = FeudManager.GetStance(playerClan, target);
            int leaderRel = FeudManager.GetLeaderRelation(playerClan, target);
            string relSign = leaderRel > 0 ? "+" + leaderRel : leaderRel.ToString();

            int totalAllies = FeudManager.GetPlayerAlliedClans().Count;
            float dailyAllyInf = totalAllies * settings.DailyInfluencePerAlly;

            Color playerBarColor = Color.FromUint(0xFF4C8E5Eu);
            Color targetBarColor;

            if (stance == ClanDiplomaticStance.Enemy)
            {
                SelectedStatusBadgeText = "AT WAR";
                SelectedStatusBadgeColor = Color.FromUint(0xFF6B1D1Du);
                targetBarColor = Color.FromUint(0xFFA63830u);
            }
            else if (stance == ClanDiplomaticStance.Ally)
            {
                SelectedStatusBadgeText = "ALLIED";
                SelectedStatusBadgeColor = Color.FromUint(0xFF1F5433u);
                targetBarColor = Color.FromUint(0xFF3E847Au);
            }
            else
            {
                SelectedStatusBadgeText = "AT PEACE";
                SelectedStatusBadgeColor = Color.FromUint(0xFF30271Eu);
                targetBarColor = Color.FromUint(0xFF8C6B3Eu);
            }

            bool playerInKingdomWar = FeudManager.IsFactionInAnyRealKingdomWar(playerClan.MapFaction);
            CenterPactBonusText = playerInKingdomWar
                ? $"Realm at Kingdom War (Clan parties prioritize Kingdom War)  •  Allies: {totalAllies}"
                : $"Active Clan Allies: {totalAllies} (+{dailyAllyInf:0.0} Influence / day)";

            if (stance == ClanDiplomaticStance.Enemy)
            {
                int peaceChance = FeudManager.ComputeDailyPeaceOfferChance(
                    playerClan,
                    target,
                    out int daysAtWar,
                    out int effectiveGrudgeRel,
                    out int warScore);

                string scoreSign = warScore > 0 ? "+" + warScore : warScore.ToString();
                CenterRelationSummaryText = $"Relation: {relSign}  |  War Score: {scoreSign}  |  Duration: {daysAtWar}d";

                FeudRecord rec = FeudManager.GetFeudRecord(playerClan, target);
                SelectedStanceReasonText = rec != null && !rec.IsManualWar
                    ? $"Blood Feud ({rec.TriggerHeroA?.Name} vs {rec.TriggerHeroB?.Name}: {rec.WorstRelation})"
                    : "Private Clan War  •  Kingdoms Unaffected";

                int peaceCost = FeudManager.CalculatePeaceGoldCost(playerClan, target);
                int playerGold = Hero.MainHero?.Gold ?? 0;
                WarActionButtonText = peaceCost > 0 ? $"Propose Peace ({peaceCost}d)" : "Grant White Peace (0d)";
                CanExecuteWarAction = playerGold >= peaceCost;

                if (peaceChance > 0)
                {
                    int estOffer = FeudManager.CalculateAiPeaceOfferGold(target, warScore, daysAtWar, effectiveGrudgeRel, applyRandomVariance: false);
                    WarActionStatusText = $"Enemy Peace Roll: {peaceChance}%/day ({daysAtWar}d war vs {effectiveGrudgeRel} grudge, ~{estOffer}d).";
                }
                else if (settings.EnableAiPeaceOffers && settings.BasePeaceProposalChancePercent > 0)
                {
                    WarActionStatusText = CanExecuteWarAction
                        ? $"Enemy peace rolls start at +{settings.MinWarScoreForAiPeaceOffer} Score & {settings.MinDaysBeforePeaceOffer}d war (Now: {scoreSign}, {daysAtWar}d)."
                        : $"Needs {peaceCost} Denars to settle now (You have {playerGold}).";
                }
                else
                {
                    WarActionStatusText = CanExecuteWarAction
                        ? (peaceCost > 0 ? $"Pay {peaceCost} Denars to end this Clan War." : "End this Clan War at no cost.")
                        : $"Needs {peaceCost} Denars for peace (You have {playerGold}).";
                }
            }
            else
            {
                CenterRelationSummaryText = $"Leader Relation: {relSign}";
                SelectedStanceReasonText = stance == ClanDiplomaticStance.Ally
                    ? $"Sworn Clan Ally (+{settings.DailyInfluencePerAlly:0.0} Inf/day and battle support)"
                    : $"Neutral House (War <= {settings.FeudRelationThreshold}  |  Ally >= +{settings.AllyRelationThreshold})";

                bool kingdomsAlreadyAtWar = HarmonyPatches.IsRealKingdomWar(playerClan.MapFaction, target.MapFaction);
                WarActionButtonText = "Declare War";
                CanExecuteWarAction = !kingdomsAlreadyAtWar;
                WarActionStatusText = kingdomsAlreadyAtWar
                    ? "Your two kingdoms are already formally at war."
                    : "Wage a private Clan War without starting a Kingdom war.";
            }

            ClanMetrics ours = ComputeClanMetrics(playerClan);
            ClanMetrics theirs = ComputeClanMetrics(target);

            StatComparisons.Clear();
            StatComparisons.Add(new ClanStatComparisonRowVM("Total Strength", ours.TotalStrength, theirs.TotalStrength, MaxHalfBarWidth, playerBarColor, targetBarColor));
            StatComparisons.Add(new ClanStatComparisonRowVM("Clan Renown", ours.Renown, theirs.Renown, MaxHalfBarWidth, playerBarColor, targetBarColor));
            StatComparisons.Add(new ClanStatComparisonRowVM("Clan Nobles", ours.AdultNobles, theirs.AdultNobles, MaxHalfBarWidth, playerBarColor, targetBarColor));
            StatComparisons.Add(new ClanStatComparisonRowVM("Active Parties", ours.LordParties, theirs.LordParties, MaxHalfBarWidth, playerBarColor, targetBarColor));
            StatComparisons.Add(new ClanStatComparisonRowVM("Fortifications (Fiefs)", ours.Fiefs, theirs.Fiefs, MaxHalfBarWidth, playerBarColor, targetBarColor));
            StatComparisons.Add(new ClanStatComparisonRowVM("Prisoners Held", ours.PrisonersHeld, theirs.PrisonersHeld, MaxHalfBarWidth, playerBarColor, targetBarColor));

            BuildEligibleMarriageCouples(playerClan, target);
            if (stance == ClanDiplomaticStance.Enemy)
            {
                HasMarriageMatch = false;
                OurMarriageHero = null;
                TheirMarriageHero = null;
                MarriageCandidateText = "Settle peace first to propose a marriage.";
                MarriageButtonText = "Propose Marriage";
                CanCycleMarriageMatch = false;
                CanExecuteMarriage = false;
            }
            else if (leaderRel < settings.MinRelationForMarriage)
            {
                HasMarriageMatch = false;
                OurMarriageHero = null;
                TheirMarriageHero = null;
                MarriageCandidateText = $"Requires +{settings.MinRelationForMarriage} relation with {leaderName} ({relSign}).";
                MarriageButtonText = "Propose Marriage";
                CanCycleMarriageMatch = false;
                CanExecuteMarriage = false;
            }
            else if (_eligibleCouples.Count == 0)
            {
                HasMarriageMatch = false;
                OurMarriageHero = null;
                TheirMarriageHero = null;
                MarriageCandidateText = "No eligible unmarried adult couples available.";
                MarriageButtonText = "Propose Marriage";
                CanCycleMarriageMatch = false;
                CanExecuteMarriage = false;
            }
            else
            {
                if (_marriageIndex >= _eligibleCouples.Count)
                    _marriageIndex = 0;

                MarriagePair pair = _eligibleCouples[_marriageIndex];
                int giftCost = settings.MarriageGiftGoldCost;
                int playerGold = Hero.MainHero?.Gold ?? 0;

                HasMarriageMatch = true;
                OurMarriageHero = NativeVmFactory.CreateHeroVM(pair.OurHero, _parentClanVm);
                TheirMarriageHero = NativeVmFactory.CreateHeroVM(pair.TheirHero, _parentClanVm);

                MarriageCandidateText =
                    $"[{_marriageIndex + 1}/{_eligibleCouples.Count}] {pair.OurHero.Name} ({(int)pair.OurHero.Age}) + {pair.TheirHero.Name} ({(int)pair.TheirHero.Age})";
                MarriageButtonText = giftCost > 0 ? $"Marry ({giftCost}d)" : "Marry";
                CanCycleMarriageMatch = _eligibleCouples.Count > 1;
                CanExecuteMarriage = playerGold >= giftCost;
            }

            if (stance != ClanDiplomaticStance.Ally)
            {
                InfluenceSupportInfoText = $"Reach +{settings.AllyRelationThreshold} relation for +{settings.DailyInfluencePerAlly:0.0} Inf/day and backing.";
                InfluenceSupportButtonText = "Ally Required";
                CanRequestInfluenceSupport = false;
            }
            else
            {
                int daysLeft = 0;
                bool ready = ClanFeudCampaignBehavior.Instance != null &&
                             ClanFeudCampaignBehavior.Instance.CanRequestAllySupport(target, out daysLeft);
                if (ready)
                {
                    InfluenceSupportInfoText =
                        $"Passive: +{settings.DailyInfluencePerAlly:0.0} Inf/day. Request favor (-5 Rel, 10d cooldown).";
                    InfluenceSupportButtonText = $"Request (+{settings.RequestedSupportInfluenceAmount} Inf)";
                    CanRequestInfluenceSupport = true;
                }
                else
                {
                    InfluenceSupportInfoText =
                        $"Passive: +{settings.DailyInfluencePerAlly:0.0} Inf/day. Next favor ready in {daysLeft} day(s).";
                    InfluenceSupportButtonText = $"Cooldown ({daysLeft}d)";
                    CanRequestInfluenceSupport = false;
                }
            }
        }

        private void BuildEligibleMarriageCouples(Clan playerClan, Clan targetClan)
        {
            _eligibleCouples.Clear();
            if (playerClan == null || targetClan == null || Campaign.Current?.Models?.MarriageModel == null)
                return;

            var marriageModel = Campaign.Current.Models.MarriageModel;
            var ourUnmarried = Hero.AllAliveHeroes.Where(h =>
                h.Clan == playerClan &&
                !h.IsChild &&
                h.Age >= 18f &&
                h.Spouse == null &&
                !h.IsPrisoner &&
                !h.IsTemplate).ToList();

            var theirUnmarried = Hero.AllAliveHeroes.Where(h =>
                h.Clan == targetClan &&
                !h.IsChild &&
                h.Age >= 18f &&
                h.Spouse == null &&
                !h.IsPrisoner &&
                !h.IsTemplate).ToList();

            for (int i = 0; i < ourUnmarried.Count; i++)
            {
                Hero ours = ourUnmarried[i];
                for (int j = 0; j < theirUnmarried.Count; j++)
                {
                    Hero theirs = theirUnmarried[j];
                    if (ours.IsFemale == theirs.IsFemale)
                        continue;

                    if (ours == playerClan.Leader && theirs == targetClan.Leader)
                        continue;

                    try
                    {
                        if (marriageModel.IsCoupleSuitableForMarriage(ours, theirs))
                        {
                            _eligibleCouples.Add(new MarriagePair { OurHero = ours, TheirHero = theirs });
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        public void ExecuteCycleKingdomFilter()
        {
            if (_availableKingdoms.Count == 0)
                return;

            _kingdomFilterIndex = (_kingdomFilterIndex + 1) % (_availableKingdoms.Count + 1);
            RefreshAll();
        }

        public void ExecuteToggleWarsSection()
        {
            _isWarsExpanded = !_isWarsExpanded;
            UpdateSectionVisibility(ClanFeudSettings.Get());
        }

        public void ExecuteToggleAlliesSection()
        {
            _isAlliesExpanded = !_isAlliesExpanded;
            UpdateSectionVisibility(ClanFeudSettings.Get());
        }

        public void ExecuteToggleNeutralsSection()
        {
            _isNeutralsExpanded = !_isNeutralsExpanded;
            UpdateSectionVisibility(ClanFeudSettings.Get());
        }

        public void ExecutePrimaryWarAction()
        {
            if (_selectedClan == null || Clan.PlayerClan == null)
                return;

            Clan target = _selectedClan;
            ClanDiplomaticStance stance = FeudManager.GetStance(Clan.PlayerClan, target);

            if (stance == ClanDiplomaticStance.Enemy)
            {
                int cost = FeudManager.CalculatePeaceGoldCost(Clan.PlayerClan, target);
                if ((Hero.MainHero?.Gold ?? 0) < cost)
                    return;

                string body = cost > 0
                    ? $"Pay {cost} Denars in reparations to {target.Name} to end your Clan War?"
                    : $"Your War Score and war duration outweigh {target.Name}'s demands. End this Clan War at no cost?";

                InformationManager.ShowInquiry(new InquiryData(
                    "Propose Clan Peace",
                    body,
                    true,
                    true,
                    cost > 0 ? "Pay and Make Peace" : "Make Peace",
                    "Cancel",
                    () =>
                    {
                        if (cost > 0 && Hero.MainHero != null)
                        {
                            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, target.Leader, cost, disableNotification: false);
                        }
                        FeudManager.MakePeaceBetweenClans(Clan.PlayerClan, target);
                        _isNeutralsExpanded = true;
                        _selectedClan = target;
                        RefreshAll();
                    },
                    null));
            }
            else
            {
                InformationManager.ShowInquiry(new InquiryData(
                    "Declare Clan War",
                    $"Declare a private Clan War against {target.Name}?\n\n" +
                    $"• Your clans fight on the open map (and raid if enabled in Mod Options).\n" +
                    $"• Active clan parties follow Leader Orders and Kingdom Wars first, hunting Clan War enemies in peacetime.\n" +
                    $"• Their wider Kingdom ({target.Kingdom?.Name}) stays out of this private conflict.",
                    true,
                    true,
                    "Declare War",
                    "Cancel",
                    () =>
                    {
                        FeudManager.DeclareManualClanWar(Clan.PlayerClan, target);
                        _isWarsExpanded = true;
                        _selectedClan = target;
                        RefreshAll();
                    },
                    null));
            }
        }

        public void ExecuteNextMarriageMatch()
        {
            if (_eligibleCouples.Count <= 1)
                return;

            _marriageIndex = (_marriageIndex + 1) % _eligibleCouples.Count;
            RefreshSelectedClanDetails();
        }

        public void ExecuteArrangeMarriage()
        {
            if (_selectedClan == null || _eligibleCouples.Count == 0 || Clan.PlayerClan == null)
                return;

            if (_marriageIndex >= _eligibleCouples.Count)
                _marriageIndex = 0;

            MarriagePair pair = _eligibleCouples[_marriageIndex];
            Clan target = _selectedClan;
            int cost = ClanFeudSettings.Get().MarriageGiftGoldCost;

            if ((Hero.MainHero?.Gold ?? 0) < cost)
                return;

            InformationManager.ShowInquiry(new InquiryData(
                "Arrange Diplomatic Marriage",
                $"Unite {pair.OurHero.Name} of {Clan.PlayerClan.Name} and {pair.TheirHero.Name} of {target.Name} in marriage?\n\n" +
                $"• Marriage Gift: {cost} Denars\n" +
                $"• Relation Bonus: +20 with {target.Name}",
                true,
                true,
                "Seal Marriage",
                "Cancel",
                () =>
                {
                    if (CompatHelper.ApplyMarriage(pair.OurHero, pair.TheirHero))
                    {
                        if (cost > 0 && Hero.MainHero != null)
                        {
                            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, target.Leader, cost, disableNotification: false);
                        }

                        if (Hero.MainHero != null && target.Leader != null)
                        {
                            ChangeRelationAction.ApplyRelationChangeBetweenHeroes(Hero.MainHero, target.Leader, 20, showQuickNotification: true);
                        }

                        _parentClanVm?.RefreshValues();
                    }
                    else
                    {
                        InformationManager.DisplayMessage(new InformationMessage("[Clan Diplomacy] Could not complete marriage."));
                    }

                    RefreshAll();
                },
                null));
        }

        public void ExecuteRequestInfluenceSupport()
        {
            if (_selectedClan == null || ClanFeudCampaignBehavior.Instance == null)
                return;

            if (ClanFeudCampaignBehavior.Instance.RequestImmediateAllySupport(_selectedClan))
            {
                _parentClanVm?.RefreshValues();
                RefreshAll();
            }
        }

        // ========================= DATA SOURCE PROPERTIES =========================

        [DataSourceProperty]
        public MBBindingList<ClanDiplomacyItemVM> EnemyClans
        {
            get => _enemyClans;
            set { if (_enemyClans != value) { _enemyClans = value; OnPropertyChangedWithValue(value, nameof(EnemyClans)); } }
        }

        [DataSourceProperty]
        public MBBindingList<ClanDiplomacyItemVM> AlliedClans
        {
            get => _alliedClans;
            set { if (_alliedClans != value) { _alliedClans = value; OnPropertyChangedWithValue(value, nameof(AlliedClans)); } }
        }

        [DataSourceProperty]
        public MBBindingList<ClanDiplomacyItemVM> NeutralClans
        {
            get => _neutralClans;
            set { if (_neutralClans != value) { _neutralClans = value; OnPropertyChangedWithValue(value, nameof(NeutralClans)); } }
        }

        [DataSourceProperty]
        public MBBindingList<ClanStatComparisonRowVM> StatComparisons
        {
            get => _statComparisons;
            set { if (_statComparisons != value) { _statComparisons = value; OnPropertyChangedWithValue(value, nameof(StatComparisons)); } }
        }

        [DataSourceProperty]
        public MBBindingList<ClanNoblePortraitItemVM> PlayerOtherLords
        {
            get => _playerOtherLords;
            set { if (_playerOtherLords != value) { _playerOtherLords = value; OnPropertyChangedWithValue(value, nameof(PlayerOtherLords)); } }
        }

        [DataSourceProperty]
        public MBBindingList<ClanNoblePortraitItemVM> SelectedOtherLords
        {
            get => _selectedOtherLords;
            set { if (_selectedOtherLords != value) { _selectedOtherLords = value; OnPropertyChangedWithValue(value, nameof(SelectedOtherLords)); } }
        }

        [DataSourceProperty]
        public bool HasPlayerOtherLords
        {
            get => _hasPlayerOtherLords;
            set { if (_hasPlayerOtherLords != value) { _hasPlayerOtherLords = value; OnPropertyChangedWithValue(value, nameof(HasPlayerOtherLords)); } }
        }

        [DataSourceProperty]
        public bool HasSelectedOtherLords
        {
            get => _hasSelectedOtherLords;
            set { if (_hasSelectedOtherLords != value) { _hasSelectedOtherLords = value; OnPropertyChangedWithValue(value, nameof(HasSelectedOtherLords)); } }
        }

        [DataSourceProperty]
        public string KingdomFilterButtonText
        {
            get => _kingdomFilterButtonText;
            set { if (_kingdomFilterButtonText != value) { _kingdomFilterButtonText = value; OnPropertyChangedWithValue(value, nameof(KingdomFilterButtonText)); } }
        }

        [DataSourceProperty]
        public string WarsHeaderText
        {
            get => _warsHeaderText;
            set { if (_warsHeaderText != value) { _warsHeaderText = value; OnPropertyChangedWithValue(value, nameof(WarsHeaderText)); } }
        }

        [DataSourceProperty]
        public string AlliesHeaderText
        {
            get => _alliesHeaderText;
            set { if (_alliesHeaderText != value) { _alliesHeaderText = value; OnPropertyChangedWithValue(value, nameof(AlliesHeaderText)); } }
        }

        [DataSourceProperty]
        public string NeutralsHeaderText
        {
            get => _neutralsHeaderText;
            set { if (_neutralsHeaderText != value) { _neutralsHeaderText = value; OnPropertyChangedWithValue(value, nameof(NeutralsHeaderText)); } }
        }

        [DataSourceProperty]
        public bool ShowWarsList
        {
            get => _showWarsList;
            set { if (_showWarsList != value) { _showWarsList = value; OnPropertyChangedWithValue(value, nameof(ShowWarsList)); } }
        }

        [DataSourceProperty]
        public bool ShowNoWarsHint
        {
            get => _showNoWarsHint;
            set { if (_showNoWarsHint != value) { _showNoWarsHint = value; OnPropertyChangedWithValue(value, nameof(ShowNoWarsHint)); } }
        }

        [DataSourceProperty]
        public bool ShowAlliesList
        {
            get => _showAlliesList;
            set { if (_showAlliesList != value) { _showAlliesList = value; OnPropertyChangedWithValue(value, nameof(ShowAlliesList)); } }
        }

        [DataSourceProperty]
        public bool ShowNoAlliesHint
        {
            get => _showNoAlliesHint;
            set { if (_showNoAlliesHint != value) { _showNoAlliesHint = value; OnPropertyChangedWithValue(value, nameof(ShowNoAlliesHint)); } }
        }

        [DataSourceProperty]
        public bool ShowNeutralsList
        {
            get => _showNeutralsList;
            set { if (_showNeutralsList != value) { _showNeutralsList = value; OnPropertyChangedWithValue(value, nameof(ShowNeutralsList)); } }
        }

        [DataSourceProperty]
        public string NoWarsHintText
        {
            get => _noWarsHintText;
            set { if (_noWarsHintText != value) { _noWarsHintText = value; OnPropertyChangedWithValue(value, nameof(NoWarsHintText)); } }
        }

        [DataSourceProperty]
        public string NoAlliesHintText
        {
            get => _noAlliesHintText;
            set { if (_noAlliesHintText != value) { _noAlliesHintText = value; OnPropertyChangedWithValue(value, nameof(NoAlliesHintText)); } }
        }

        [DataSourceProperty]
        public bool HasSelectedClan
        {
            get => _hasSelectedClan;
            set { if (_hasSelectedClan != value) { _hasSelectedClan = value; OnPropertyChangedWithValue(value, nameof(HasSelectedClan)); } }
        }

        [DataSourceProperty]
        public ViewModel PlayerClanBanner
        {
            get => _playerClanBanner;
            set { if (_playerClanBanner != value) { _playerClanBanner = value; OnPropertyChangedWithValue(value, nameof(PlayerClanBanner)); } }
        }

        [DataSourceProperty]
        public ViewModel PlayerLeader
        {
            get => _playerLeader;
            set { if (_playerLeader != value) { _playerLeader = value; OnPropertyChangedWithValue(value, nameof(PlayerLeader)); } }
        }

        [DataSourceProperty]
        public string PlayerClanNameText
        {
            get => _playerClanNameText;
            set { if (_playerClanNameText != value) { _playerClanNameText = value; OnPropertyChangedWithValue(value, nameof(PlayerClanNameText)); } }
        }

        [DataSourceProperty]
        public string PlayerKingdomNameText
        {
            get => _playerKingdomNameText;
            set { if (_playerKingdomNameText != value) { _playerKingdomNameText = value; OnPropertyChangedWithValue(value, nameof(PlayerKingdomNameText)); } }
        }

        [DataSourceProperty]
        public ViewModel SelectedClanBanner
        {
            get => _selectedClanBanner;
            set { if (_selectedClanBanner != value) { _selectedClanBanner = value; OnPropertyChangedWithValue(value, nameof(SelectedClanBanner)); } }
        }

        [DataSourceProperty]
        public ViewModel SelectedClanLeader
        {
            get => _selectedClanLeader;
            set { if (_selectedClanLeader != value) { _selectedClanLeader = value; OnPropertyChangedWithValue(value, nameof(SelectedClanLeader)); } }
        }

        [DataSourceProperty]
        public string SelectedClanTitle
        {
            get => _selectedClanTitle;
            set { if (_selectedClanTitle != value) { _selectedClanTitle = value; OnPropertyChangedWithValue(value, nameof(SelectedClanTitle)); } }
        }

        [DataSourceProperty]
        public string SelectedKingdomAndLeaderText
        {
            get => _selectedKingdomAndLeaderText;
            set { if (_selectedKingdomAndLeaderText != value) { _selectedKingdomAndLeaderText = value; OnPropertyChangedWithValue(value, nameof(SelectedKingdomAndLeaderText)); } }
        }

        [DataSourceProperty]
        public Color SelectedStatusBadgeColor
        {
            get => _selectedStatusBadgeColor;
            set { if (_selectedStatusBadgeColor != value) { _selectedStatusBadgeColor = value; OnPropertyChangedWithValue(value, nameof(SelectedStatusBadgeColor)); } }
        }

        [DataSourceProperty]
        public string SelectedStatusBadgeText
        {
            get => _selectedStatusBadgeText;
            set { if (_selectedStatusBadgeText != value) { _selectedStatusBadgeText = value; OnPropertyChangedWithValue(value, nameof(SelectedStatusBadgeText)); } }
        }

        [DataSourceProperty]
        public string CenterRelationSummaryText
        {
            get => _centerRelationSummaryText;
            set { if (_centerRelationSummaryText != value) { _centerRelationSummaryText = value; OnPropertyChangedWithValue(value, nameof(CenterRelationSummaryText)); } }
        }

        [DataSourceProperty]
        public string SelectedStanceReasonText
        {
            get => _selectedStanceReasonText;
            set { if (_selectedStanceReasonText != value) { _selectedStanceReasonText = value; OnPropertyChangedWithValue(value, nameof(SelectedStanceReasonText)); } }
        }

        [DataSourceProperty]
        public string CenterPactBonusText
        {
            get => _centerPactBonusText;
            set { if (_centerPactBonusText != value) { _centerPactBonusText = value; OnPropertyChangedWithValue(value, nameof(CenterPactBonusText)); } }
        }

        [DataSourceProperty]
        public string WarActionButtonText
        {
            get => _warActionButtonText;
            set { if (_warActionButtonText != value) { _warActionButtonText = value; OnPropertyChangedWithValue(value, nameof(WarActionButtonText)); } }
        }

        [DataSourceProperty]
        public string WarActionStatusText
        {
            get => _warActionStatusText;
            set { if (_warActionStatusText != value) { _warActionStatusText = value; OnPropertyChangedWithValue(value, nameof(WarActionStatusText)); } }
        }

        [DataSourceProperty]
        public bool CanExecuteWarAction
        {
            get => _canExecuteWarAction;
            set { if (_canExecuteWarAction != value) { _canExecuteWarAction = value; OnPropertyChangedWithValue(value, nameof(CanExecuteWarAction)); } }
        }

        [DataSourceProperty]
        public bool HasMarriageMatch
        {
            get => _hasMarriageMatch;
            set { if (_hasMarriageMatch != value) { _hasMarriageMatch = value; OnPropertyChangedWithValue(value, nameof(HasMarriageMatch)); } }
        }

        [DataSourceProperty]
        public ViewModel OurMarriageHero
        {
            get => _ourMarriageHero;
            set { if (_ourMarriageHero != value) { _ourMarriageHero = value; OnPropertyChangedWithValue(value, nameof(OurMarriageHero)); } }
        }

        [DataSourceProperty]
        public ViewModel TheirMarriageHero
        {
            get => _theirMarriageHero;
            set { if (_theirMarriageHero != value) { _theirMarriageHero = value; OnPropertyChangedWithValue(value, nameof(TheirMarriageHero)); } }
        }

        [DataSourceProperty]
        public string MarriageCandidateText
        {
            get => _marriageCandidateText;
            set { if (_marriageCandidateText != value) { _marriageCandidateText = value; OnPropertyChangedWithValue(value, nameof(MarriageCandidateText)); } }
        }

        [DataSourceProperty]
        public string MarriageButtonText
        {
            get => _marriageButtonText;
            set { if (_marriageButtonText != value) { _marriageButtonText = value; OnPropertyChangedWithValue(value, nameof(MarriageButtonText)); } }
        }

        [DataSourceProperty]
        public bool CanCycleMarriageMatch
        {
            get => _canCycleMarriageMatch;
            set { if (_canCycleMarriageMatch != value) { _canCycleMarriageMatch = value; OnPropertyChangedWithValue(value, nameof(CanCycleMarriageMatch)); } }
        }

        [DataSourceProperty]
        public bool CanExecuteMarriage
        {
            get => _canExecuteMarriage;
            set { if (_canExecuteMarriage != value) { _canExecuteMarriage = value; OnPropertyChangedWithValue(value, nameof(CanExecuteMarriage)); } }
        }

        [DataSourceProperty]
        public string InfluenceSupportInfoText
        {
            get => _influenceSupportInfoText;
            set { if (_influenceSupportInfoText != value) { _influenceSupportInfoText = value; OnPropertyChangedWithValue(value, nameof(InfluenceSupportInfoText)); } }
        }

        [DataSourceProperty]
        public string InfluenceSupportButtonText
        {
            get => _influenceSupportButtonText;
            set { if (_influenceSupportButtonText != value) { _influenceSupportButtonText = value; OnPropertyChangedWithValue(value, nameof(InfluenceSupportButtonText)); } }
        }

        [DataSourceProperty]
        public bool CanRequestInfluenceSupport
        {
            get => _canRequestInfluenceSupport;
            set { if (_canRequestInfluenceSupport != value) { _canRequestInfluenceSupport = value; OnPropertyChangedWithValue(value, nameof(CanRequestInfluenceSupport)); } }
        }
    }

    public class ClanStatComparisonRowVM : ViewModel
    {
        private string _playerValueText;
        private string _statLabelText;
        private string _targetValueText;
        private float _playerBarWidth;
        private float _targetBarWidth;
        private Color _playerBarColor;
        private Color _targetBarColor;

        public ClanStatComparisonRowVM(
            string label,
            int playerVal,
            int targetVal,
            float maxHalfWidth,
            Color playerColor,
            Color targetColor)
        {
            _statLabelText = label;
            _playerValueText = playerVal.ToString();
            _targetValueText = targetVal.ToString();
            _playerBarColor = playerColor;
            _targetBarColor = targetColor;

            int total = Math.Max(0, playerVal) + Math.Max(0, targetVal);
            if (total <= 0)
            {
                _playerBarWidth = 3f;
                _targetBarWidth = 3f;
            }
            else
            {
                _playerBarWidth = playerVal <= 0
                    ? 3f
                    : Math.Max(6f, (float)Math.Round(maxHalfWidth * ((float)playerVal / total)));

                _targetBarWidth = targetVal <= 0
                    ? 3f
                    : Math.Max(6f, (float)Math.Round(maxHalfWidth * ((float)targetVal / total)));
            }
        }

        [DataSourceProperty]
        public string PlayerValueText
        {
            get => _playerValueText;
            set { if (_playerValueText != value) { _playerValueText = value; OnPropertyChangedWithValue(value, nameof(PlayerValueText)); } }
        }

        [DataSourceProperty]
        public string StatLabelText
        {
            get => _statLabelText;
            set { if (_statLabelText != value) { _statLabelText = value; OnPropertyChangedWithValue(value, nameof(StatLabelText)); } }
        }

        [DataSourceProperty]
        public string TargetValueText
        {
            get => _targetValueText;
            set { if (_targetValueText != value) { _targetValueText = value; OnPropertyChangedWithValue(value, nameof(TargetValueText)); } }
        }

        [DataSourceProperty]
        public float PlayerBarWidth
        {
            get => _playerBarWidth;
            set { if (Math.Abs(_playerBarWidth - value) > 0.01f) { _playerBarWidth = value; OnPropertyChangedWithValue(value, nameof(PlayerBarWidth)); } }
        }

        [DataSourceProperty]
        public float TargetBarWidth
        {
            get => _targetBarWidth;
            set { if (Math.Abs(_targetBarWidth - value) > 0.01f) { _targetBarWidth = value; OnPropertyChangedWithValue(value, nameof(TargetBarWidth)); } }
        }

        [DataSourceProperty]
        public Color PlayerBarColor
        {
            get => _playerBarColor;
            set { if (_playerBarColor != value) { _playerBarColor = value; OnPropertyChangedWithValue(value, nameof(PlayerBarColor)); } }
        }

        [DataSourceProperty]
        public Color TargetBarColor
        {
            get => _targetBarColor;
            set { if (_targetBarColor != value) { _targetBarColor = value; OnPropertyChangedWithValue(value, nameof(TargetBarColor)); } }
        }
    }

    public class ClanDiplomacyItemVM : ViewModel
    {
        public Clan TargetClan { get; }

        private readonly Action<ClanDiplomacyItemVM> _onSelect;
        private ViewModel _playerClanBanner;
        private ViewModel _clanBanner;
        private string _clanNameText;
        private string _kingdomNameText;
        private string _relationText;
        private string _subDetailText;
        private bool _isSelected;

        internal ClanDiplomacyItemVM(
            Clan clan,
            ClanDiplomaticStance stance,
            bool isSelected,
            ClanManagementVM referenceVm,
            Action<ClanDiplomacyItemVM> onSelect)
        {
            TargetClan = clan;
            _onSelect = onSelect;
            _isSelected = isSelected;

            _playerClanBanner = NativeVmFactory.CreateBannerVM(Clan.PlayerClan?.Banner, referenceVm);
            _clanBanner = NativeVmFactory.CreateBannerVM(clan.Banner, referenceVm);
            _clanNameText = clan.Name?.ToString() ?? "Unknown";

            int rel = FeudManager.GetLeaderRelation(Clan.PlayerClan, clan);
            string relSign = rel > 0 ? "+" + rel : rel.ToString();
            string kingdom = clan.Kingdom != null ? clan.Kingdom.Name.ToString() : "Independent";

            _kingdomNameText = kingdom;

            if (stance == ClanDiplomaticStance.Enemy)
            {
                int score = FeudManager.GetWarScoreFor(Clan.PlayerClan, clan);
                int days = FeudManager.GetDaysAtWar(Clan.PlayerClan, clan);
                string scoreSign = score > 0 ? "+" + score : score.ToString();
                _relationText = $"Score: {scoreSign}";
                _subDetailText = $"{days}d • Rel: {relSign}";
            }
            else if (stance == ClanDiplomaticStance.Ally)
            {
                _relationText = $"+{ClanFeudSettings.Get().DailyInfluencePerAlly:0.0} Inf/d";
                _subDetailText = $"Rel: {relSign}";
            }
            else
            {
                _relationText = $"Rel: {relSign}";
                _subDetailText = $"Tier {clan.Tier}";
            }
        }

        public void ExecuteSelect()
        {
            _onSelect?.Invoke(this);
        }

        [DataSourceProperty]
        public ViewModel PlayerClanBanner
        {
            get => _playerClanBanner;
            set { if (_playerClanBanner != value) { _playerClanBanner = value; OnPropertyChangedWithValue(value, nameof(PlayerClanBanner)); } }
        }

        [DataSourceProperty]
        public ViewModel ClanBanner
        {
            get => _clanBanner;
            set { if (_clanBanner != value) { _clanBanner = value; OnPropertyChangedWithValue(value, nameof(ClanBanner)); } }
        }

        [DataSourceProperty]
        public string ClanNameText
        {
            get => _clanNameText;
            set { if (_clanNameText != value) { _clanNameText = value; OnPropertyChangedWithValue(value, nameof(ClanNameText)); } }
        }

        [DataSourceProperty]
        public string KingdomNameText
        {
            get => _kingdomNameText;
            set { if (_kingdomNameText != value) { _kingdomNameText = value; OnPropertyChangedWithValue(value, nameof(KingdomNameText)); } }
        }

        [DataSourceProperty]
        public string RelationText
        {
            get => _relationText;
            set { if (_relationText != value) { _relationText = value; OnPropertyChangedWithValue(value, nameof(RelationText)); } }
        }

        [DataSourceProperty]
        public string SubDetailText
        {
            get => _subDetailText;
            set { if (_subDetailText != value) { _subDetailText = value; OnPropertyChangedWithValue(value, nameof(SubDetailText)); } }
        }

        [DataSourceProperty]
        public bool IsSelected
        {
            get => _isSelected;
            set { if (_isSelected != value) { _isSelected = value; OnPropertyChangedWithValue(value, nameof(IsSelected)); } }
        }
    }
}