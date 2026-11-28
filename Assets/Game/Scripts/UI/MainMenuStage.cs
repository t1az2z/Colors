using ColorsAction.Configs;
using ColorsAction.States;
using GameCore.Config;
using GameCore.DI;
using GameCore.Fsm;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Мир под главным меню: пока игра в <see cref="MainMenuState"/>, персонаж сидит (<see cref="PlayerController.SetSit"/>),
    /// камера стоит близко к нему чуть сбоку от лица и медленно покачивается (<see cref="CameraRig.SetShot"/>), персонаж —
    /// справа, меню — слева, HUD скрыт. После «Начать игру» за <see cref="MainMenuConfig.StartBlend"/> секунд персонаж
    /// встаёт (с подскоком), камера возвращается к обычному виду, HUD проявляется. В <see cref="PauseState"/> время почти
    /// стоит (<see cref="GameTimeScale.SetPaused"/>). Числа — Configs/MainMenu.json.
    /// Создаётся бутстрапом.
    /// </summary>
    public sealed class MainMenuStage : GameBehaviour
    {
        private MainMenuConfig config;
        private StateMachine fsm;

        private PlayerController player;
        private CameraRig rig;
        private CanvasGroup hudGroup;

        /// <summary>1 — меню, 0 — игра; между ними — переход.</summary>
        private float weight;
        private bool wasInMenu;
        private bool shot;
        private float swayTime;

        /// <summary>
        /// Угол лица персонажа для кадра меню. Пока игра в меню, обновляется каждый кадр; на переходе в игру застывает:
        /// иначе камера крутилась бы вслед за поворотом персонажа, а персонаж поворачивается к курсору и идёт
        /// относительно камеры — обратная связь, камера раскручивается от мыши или стика.
        /// </summary>
        private float faceYaw;
        private bool faceYawKnown;

        /// <summary>Вес меню 0..1 (для автотестов и вью: меню проявляется вместе с ним).</summary>
        public float Weight => weight;

        public static bool InMenu { get; private set; }

        protected override void OnConstruct(IResolver resolver)
        {
            var configs = resolver.Resolve<ConfigService>();
            config = configs.Exists(MainMenuConfig.Key) ? configs.Load<MainMenuConfig>(MainMenuConfig.Key) : new MainMenuConfig();
            fsm = resolver.Resolve<StateMachine>();
        }

        private void Update()
        {
            if (fsm == null)
                return;
            var inMenu = fsm.Current is MainMenuState;
            InMenu = inMenu;
            // Пауза: время почти стоит (Configs/MainMenu.json pauseTimeScale).
            var pause = fsm.Current is PauseState;
            if (pause != GameTimeScale.Paused)
                GameTimeScale.SetPaused(pause ? config.PauseTimeScale : -1f);
            if (player == null)
                player = FindAnyObjectByType<PlayerController>();
            if (rig == null)
                rig = FindAnyObjectByType<CameraRig>();
            if (player == null || rig == null)
                return;

            if (inMenu)
            {
                weight = 1f;
            }
            else
            {
                if (wasInMenu)
                    StandUp();
                weight = Mathf.MoveTowards(weight, 0f, Time.unscaledDeltaTime / Mathf.Max(0.05f, config.StartBlend));
            }

            wasInMenu = inMenu;
            UpdateHud();
            if (weight <= 0f)
            {
                if (shot)
                {
                    shot = false;
                    player.SetSit(default);
                    rig.ClearShot();
                }

                return;
            }

            var e = weight * weight * (3f - 2f * weight);
            var sit = config.Sit;
            player.SetSit(new PlayerController.SitPose
            {
                Weight = e,
                Squash = sit.Squash,
                Pitch = sit.Pitch,
                EyesClosed = sit.EyesClosed,
                LookDown = sit.LookDown
            });
            UpdateCamera(e, inMenu);
        }

        /// <summary>Сразу обычный вид, без перехода (автопрогоны пропускают меню).</summary>
        public void EndNow()
        {
            weight = 0f;
            wasInMenu = false;
            if (shot && rig != null)
                rig.ClearShot();
            shot = false;
            if (player != null)
                player.SetSit(default);
            if (hudGroup != null)
            {
                hudGroup.alpha = 1f;
                hudGroup.blocksRaycasts = true;
            }
        }

        private void UpdateCamera(float e, bool inMenu)
        {
            var c = config.Camera;
            swayTime += Time.unscaledDeltaTime;
            var sway = c.SwayPeriod > 0f ? Mathf.Sin(swayTime * 2f * Mathf.PI / c.SwayPeriod) * c.SwayYaw : 0f;
            if (inMenu || !faceYawKnown)
            {
                var forward = player.Forward;
                faceYaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
                faceYawKnown = true;
            }
            // Камера смотрит персонажу в лицо (против его взгляда), сдвинута на Yaw градусов вбок.
            var menuYaw = faceYaw + 180f + c.Yaw + sway;
            var right = Quaternion.Euler(0f, menuYaw, 0f) * Vector3.right;
            // Точка взгляда левее персонажа — сам он на экране справа, слева место для меню.
            var look = player.transform.position + Vector3.up * c.LookHeight - right * c.ScreenShift;

            var yaw = Mathf.LerpAngle(rig.Yaw, menuYaw, e);
            var pitch = Mathf.Lerp(rig.Pitch, c.Pitch, e);
            // Расстояние — по логарифму, как в сцене подбора: отъезд камеры идёт равномерно на глаз.
            var distance = Mathf.Exp(Mathf.Lerp(Mathf.Log(Mathf.Max(0.1f, rig.Distance)), Mathf.Log(Mathf.Max(0.1f, c.Distance)), e));
            rig.SetShot(yaw, pitch, distance, Vector3.Lerp(rig.FollowPoint, look, e));
            shot = true;
        }

        private void StandUp()
        {
            var deformer = player.Deformer;
            if (deformer != null && config.Sit.StandImpulse > 0f)
                deformer.Impulse(config.Sit.StandImpulse);
        }

        private void UpdateHud()
        {
            if (hudGroup == null)
            {
                var hud = FindAnyObjectByType<Hud>();
                if (hud == null)
                    return;
                hudGroup = hud.GetComponent<CanvasGroup>();
                if (hudGroup == null)
                    hudGroup = hud.gameObject.AddComponent<CanvasGroup>();
            }

            // Меню × остальные источники (костёр — HudFade).
            hudGroup.alpha = (1f - weight) * HudFade.Alpha;
            hudGroup.blocksRaycasts = weight <= 0f;
        }

        private void OnDisable()
        {
            InMenu = false;
            if (GameTimeScale.Paused)
                GameTimeScale.SetPaused(-1f);
            if (shot && rig != null)
                rig.ClearShot();
            shot = false;
            if (player != null)
                player.SetSit(default);
            if (hudGroup != null)
                hudGroup.alpha = 1f;
        }
    }
}
