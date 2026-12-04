using ColorsAction.Configs;
using ColorsAction.States;
using ColorsAction.WorldTime;
using GameCore.Config;
using GameCore.DI;
using GameCore.Fsm;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Мост логики времени суток (<see cref="WorldClock"/>) к картинке: каждый кадр отдаёт час атмосфере
    /// (<see cref="Atmosphere.ClockHour"/> — профиль суток локации смешивает пресеты по часу). У костра, пока время
    /// проматывается (<see cref="BonfireState.Resting"/>) и открыто меню, HUD уходит в фейд (<see cref="HudFade"/>),
    /// а персонаж садится (поза сидя из MainMenu.json). В паузе и инвентаре боевой интерфейс тоже прячется (свой запрос
    /// <see cref="MenuFade"/>, быстрее). Создаётся бутстрапом.
    /// </summary>
    public sealed class DayNightDriver : GameBehaviour
    {
        private const float HudFadeSeconds = 0.4f;
        private const float SitSeconds = 0.5f;

        /// <summary>За сколько секунд HUD уходит и возвращается при открытии паузы или инвентаря.</summary>
        private const float MenuFadeSeconds = 0.15f;

        /// <summary>Ключ запроса <see cref="HudFade"/> от паузы и инвентаря (отдельно от костра).</summary>
        private static readonly object MenuFade = new object();

        private WorldClock clock;
        private StateMachine fsm;
        private MainMenuSitConfig sit;
        private PlayerController player;
        private float sitWeight;

        protected override void OnConstruct(IResolver resolver)
        {
            clock = resolver.Resolve<WorldClock>();
            fsm = resolver.Resolve<StateMachine>();
            var configs = resolver.Resolve<ConfigService>();
            sit = configs.Exists(MainMenuConfig.Key) ? configs.Load<MainMenuConfig>(MainMenuConfig.Key).Sit : new MainMenuSitConfig();
        }

        private void Update()
        {
            if (clock == null)
                return;
            Atmosphere.ClockHour = clock.Hour;

            var atBonfire = fsm.Current is BonfireState;
            HudFade.Set(this, atBonfire ? 0f : 1f, HudFadeSeconds);
            var inMenu = fsm.Current is PauseState || fsm.Current is InventoryState;
            HudFade.Set(MenuFade, inMenu ? 0f : 1f, MenuFadeSeconds);

            if (player == null)
                player = FindAnyObjectByType<PlayerController>();
            if (player == null)
                return;
            var target = atBonfire ? 1f : 0f;
            if (Mathf.Approximately(sitWeight, target) && target == 0f)
                return;
            var wasSitting = sitWeight > 0f;
            sitWeight = Mathf.MoveTowards(sitWeight, target, Time.unscaledDeltaTime / SitSeconds);
            if (sitWeight <= 0f)
            {
                if (wasSitting)
                    player.SetSit(default);
                return;
            }

            var e = sitWeight * sitWeight * (3f - 2f * sitWeight);
            player.SetSit(new PlayerController.SitPose
            {
                Weight = e,
                Squash = sit.Squash,
                Pitch = sit.Pitch,
                EyesClosed = sit.EyesClosed,
                LookDown = sit.LookDown
            });
        }

        private void OnDisable()
        {
            Atmosphere.ClockHour = null;
            HudFade.Set(this, 1f, 0f);
            HudFade.Set(MenuFade, 1f, 0f);
        }
    }
}
