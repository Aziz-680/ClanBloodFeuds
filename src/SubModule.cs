using Bannerlord.UIExtenderEx;
using ClanBloodFeuds.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.InputSystem;
using TaleWorlds.MountAndBlade;

namespace ClanBloodFeuds
{
    public class SubModule : MBSubModuleBase
    {
        private UIExtender _uiExtender;
        private ClanFeudCampaignBehavior _behavior;

        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            try
            {
                _uiExtender = UIExtender.Create("ClanBloodFeuds");
                _uiExtender.Register(typeof(SubModule).Assembly);
                _uiExtender.Enable();
            }
            catch
            {
            }
        }

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);

            if (game.GameType is Campaign && gameStarterObject is CampaignGameStarter campaignStarter)
            {
                HarmonyPatches.Install();
                _behavior = new ClanFeudCampaignBehavior();
                campaignStarter.AddBehavior(_behavior);
            }
        }

        public override void OnGameEnd(Game game)
        {
            HarmonyPatches.Uninstall();
            ClanUiLayoutFixer.ResetCache();
            FeudManager.Clear();
            _behavior = null;
            base.OnGameEnd(game);
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);

            if (_behavior == null || Campaign.Current == null)
                return;

            ClanUiLayoutFixer.Tick();

            if (Mission.Current != null)
                return;

            if (!ClanFeudSettings.Get().EnableMod || !ClanFeudSettings.Get().EnableFeudLedgerHotkey)
                return;

            if (Game.Current?.GameStateManager?.ActiveState is MapState mapState &&
                !mapState.AtMenu &&
                Input.IsKeyPressed(InputKey.F9))
            {
                _behavior.ShowFeudLedger();
            }
        }
    }
}