using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.Save;
using ColorsAction.States;
using ColorsAction.WorldTime;
using GameCore.Config;
using GameCore.DI;
using GameCore.Fsm;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Мир под главным меню: пока игра в <see cref="MainMenuState"/>, камера стоит близко к персонажу чуть сбоку от лица и
    /// медленно покачивается (<see cref="CameraRig.SetShot"/>), персонаж — справа, меню — слева, HUD скрыт. Поза
    /// (<see cref="Posture"/>): без сохранения — сидит на точке старта; с сохранением — у последнего костра, днём стоит,
    /// опираясь на воткнутое в землю оружие, щит прислонён к нему, ночью спит на боку, оружие лежит рядом (час —
    /// <see cref="WorldClock"/>, граница ночи — <see cref="MainMenuConfig.IsNight"/>). После «Продолжить»/«Новая игра» за
    /// <see cref="MainMenuConfig.StartBlend"/> секунд персонаж встаёт (с подскоком) и подбирает оружие дугой в руки
    /// (<see cref="PlayerCombat.GroundWeight"/>), камера возвращается к обычному виду, HUD проявляется. В
    /// <see cref="PauseState"/> время почти стоит (<see cref="GameTimeScale.SetPaused"/>). Числа — Configs/MainMenu.json.
    /// Создаётся бутстрапом.
    /// </summary>
    public sealed class MainMenuStage : GameBehaviour
    {
        /// <summary>Поза персонажа под меню.</summary>
        public enum MenuPose
        {
            /// <summary>Сидит (новая игра, точка старта).</summary>
            Sit,

            /// <summary>День у костра: опирается на воткнутое оружие.</summary>
            Lean,

            /// <summary>Ночь у костра: спит на боку, оружие рядом.</summary>
            Sleep,

            /// <summary>День у костра с дробовиком: сидит, дробовик стоит рядом дулом вверх, прислонён к нему.</summary>
            GunSit,

            /// <summary>Ночь у костра с дробовиком: спит на боку головой к костру в обнимку с ним, дуло у лица.</summary>
            GunSleep
        }

        private bool Sleeping => Posture == MenuPose.Sleep || Posture == MenuPose.GunSleep;

        private MainMenuConfig config;
        private StateMachine fsm;
        private WorldClock clock;
        private SaveService saves;
        private PlayerCombat combat;
        private bool poseChosen;

        private PlayerController player;
        private CameraRig rig;
        private CanvasGroup hudGroup;
        private SleepZs zs;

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

        /// <summary>Игра уже началась, но камера ещё отъезжает от персонажа (<see cref="MainMenuConfig.StartBlend"/>): музыка ждёт.</summary>
        public static bool Leaving { get; private set; }

        /// <summary>Поза под меню (выбирается в первом кадре меню).</summary>
        public MenuPose Posture { get; private set; }

        /// <summary>
        /// Начать игру сразу после первого кадра меню (перезапуск «Новой игры»): персонаж встаёт и камера отъезжает так же,
        /// как после нажатия в меню.
        /// </summary>
        public bool StartOnFirstFrame { get; set; }

        protected override void OnConstruct(IResolver resolver)
        {
            var configs = resolver.Resolve<ConfigService>();
            config = configs.Exists(MainMenuConfig.Key) ? configs.Load<MainMenuConfig>(MainMenuConfig.Key) : new MainMenuConfig();
            fsm = resolver.Resolve<StateMachine>();
            clock = resolver.TryResolve<WorldClock>(out var c) ? c : null;
            saves = resolver.TryResolve<SaveService>(out var s) ? s : null;
        }

        /// <summary>
        /// Проснулся у костра (сохранение): повернуться от огня на <see cref="MainMenuConfig.BonfireFacing"/> градусов —
        /// камера смотрит в лицо, костёр виден сбоку за персонажем.
        /// </summary>
        private void FaceAwayFromBonfire()
        {
            var builder = FindAnyObjectByType<LevelBuilder>();
            var fire = builder != null ? builder.LastBonfirePosition : null;
            if (!fire.HasValue)
                return;
            var away = player.transform.position - fire.Value;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f)
                return;
            var angle = Posture == MenuPose.GunSleep ? config.Gun.NightFacing : config.BonfireFacing;
            player.FaceNow(Quaternion.Euler(0f, angle, 0f) * away.normalized);
        }

        /// <summary>
        /// Поза по сохранению и времени суток: без сохранения — сидит; ночью — спит; днём — опирается на оружие (если оно
        /// в руках, иначе сидит).
        /// </summary>
        private MenuPose ChoosePose()
        {
            if (saves == null || !saves.Loaded)
                return MenuPose.Sit;
            var night = clock != null && config.IsNight(clock.Hour);
            var held = combat != null && combat.HeldId(Hand.Right) != null;
            // Дробовик не втыкается в землю: свои позы — сидит рядом с ним днём, спит в обнимку ночью.
            if (held && combat.HeldConfig(Hand.Right)?.IsRanged == true)
                return night ? MenuPose.GunSleep : MenuPose.GunSit;
            if (night)
                return MenuPose.Sleep;
            return held ? MenuPose.Lean : MenuPose.Sit;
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
            if (combat == null)
                combat = player.GetComponent<PlayerCombat>();

            if (inMenu)
            {
                weight = 1f;
                if (!poseChosen)
                {
                    poseChosen = true;
                    Posture = ChoosePose();
                    FaceAwayFromBonfire();
                }

                if (StartOnFirstFrame)
                {
                    StartOnFirstFrame = false;
                    ((MainMenuState)fsm.Current).StartGame();
                }
            }
            else
            {
                if (wasInMenu)
                    StandUp();
                weight = Mathf.MoveTowards(weight, 0f, Time.unscaledDeltaTime / Mathf.Max(0.05f, config.StartBlend));
            }

            wasInMenu = inMenu;
            Leaving = !inMenu && weight > 0f;
            UpdateHud();
            UpdateSnore(inMenu);
            if (weight <= 0f)
            {
                if (shot)
                {
                    shot = false;
                    player.SetSit(default);
                    rig.ClearShot();
                    ReleaseWeapons();
                }

                return;
            }

            var e = weight * weight * (3f - 2f * weight);
            player.SetSit(SitPoseFor(Posture, e));
            UpdateCamera(e, inMenu);
            UpdateWeapons(e, inMenu);
        }

        private PlayerController.SitPose SitPoseFor(MenuPose pose, float weight)
        {
            switch (pose)
            {
                case MenuPose.Lean:
                    var lean = config.Lean;
                    return new PlayerController.SitPose
                    {
                        Weight = weight, Squash = lean.Squash, Pitch = lean.Pitch, EyesClosed = lean.EyesClosed, LookDown = lean.LookDown,
                        Roll = lean.Roll
                    };
                case MenuPose.Sleep:
                case MenuPose.GunSleep:
                    var sleep = config.Sleep;
                    return new PlayerController.SitPose
                    {
                        Weight = weight, Squash = sleep.Squash, EyesClosed = sleep.EyesClosed, Roll = sleep.Roll
                    };
                default:
                    var sit = config.Sit;
                    return new PlayerController.SitPose
                    {
                        Weight = weight, Squash = sit.Squash, Pitch = sit.Pitch, EyesClosed = sit.EyesClosed, LookDown = sit.LookDown
                    };
            }
        }

        /// <summary>
        /// Оружие на земле: днём воткнуто перед персонажем, щит прислонён сбоку; ночью оба лежат рядом. Места считаются от
        /// ног персонажа и застывшего угла лица; после старта игры <see cref="PlayerCombat.GroundWeight"/> уходит к нулю между
        /// <see cref="MainMenuPickupConfig.From"/> и <see cref="MainMenuPickupConfig.To"/> — персонаж подбирает оружие.
        /// </summary>
        private void UpdateWeapons(float e, bool inMenu)
        {
            if (combat == null || Posture == MenuPose.Sit)
                return;
            if (inMenu)
            {
                var feet = player.transform.position;
                var facing = Quaternion.Euler(0f, faceYaw, 0f);
                var forward = facing * Vector3.forward;
                var right = facing * Vector3.right;
                if (Posture == MenuPose.Lean)
                    PlaceLean(feet, forward, right);
                else if (Posture == MenuPose.GunSit)
                    PlaceGunSit(feet, forward, right);
                else if (Posture == MenuPose.GunSleep)
                    PlaceGunSleep(feet, forward, right);
                else
                    PlaceSleep(feet, facing, forward, right);
            }

            var p = config.Pickup;
            var k = Mathf.Clamp01((e - p.To) / Mathf.Max(0.01f, p.From - p.To));
            combat.GroundArc = p.Arc;
            combat.GroundWeight = k * k * (3f - 2f * k);
        }

        private void PlaceLean(Vector3 feet, Vector3 forward, Vector3 right)
        {
            var c = config.Lean;
            var baseOnGround = feet + forward * c.WeaponForward + right * c.WeaponSide;
            // Клинок (+Y сокета) смотрит вниз, рукоять чуть наклонена к персонажу.
            var tilt = c.WeaponTilt * Mathf.Deg2Rad;
            var blade = (-Vector3.up * Mathf.Cos(tilt) + forward * Mathf.Sin(tilt)).normalized;
            // Рукоять на высоте GripHeight; клинок уходит в землю настолько, насколько длиннее.
            var grip = baseOnGround - forward * (Mathf.Sin(tilt) * c.GripHeight) + Vector3.up * c.GripHeight;
            var face = Quaternion.AngleAxis(c.WeaponTwist, blade) * -forward;
            combat.SetGroundPose(Hand.Right, new UnityEngine.Pose(grip, Quaternion.LookRotation(Vector3.ProjectOnPlane(face, blade), blade)));

            if (combat.HeldId(Hand.Left) == null)
            {
                combat.SetGroundPose(Hand.Left, null);
                return;
            }

            // Щит стоит на нижнем крае сбоку от оружия (знак ShieldSide — с какой стороны), лицом наружу, верхом
            // прислонён к оружию.
            var shieldTilt = c.ShieldTilt * Mathf.Deg2Rad;
            var outward = right * (c.ShieldSide < 0f ? -1f : 1f);
            var up = (Vector3.up * Mathf.Cos(shieldTilt) - outward * Mathf.Sin(shieldTilt)).normalized;
            var shieldFace = Quaternion.AngleAxis(c.ShieldYaw, Vector3.up) * outward;
            var shieldPos = baseOnGround + right * c.ShieldSide + forward * c.ShieldForward + Vector3.up * c.ShieldHeight;
            combat.SetGroundPose(Hand.Left, new UnityEngine.Pose(shieldPos, Quaternion.LookRotation(Vector3.ProjectOnPlane(shieldFace, up), up)));
        }

        /// <summary>
        /// День с дробовиком: приклад на земле сбоку от сидящего персонажа, ствол вверх с наклоном к нему — верх ружья
        /// прислонён к кубу. Щит (если есть) лежит плашмя с другой стороны.
        /// </summary>
        private void PlaceGunSit(Vector3 feet, Vector3 forward, Vector3 right)
        {
            var c = config.Gun;
            var side = right * (c.DaySide < 0f ? -1f : 1f);
            var tilt = c.DayTilt * Mathf.Deg2Rad;
            var barrel = (Vector3.up * Mathf.Cos(tilt) - side * Mathf.Sin(tilt)).normalized;
            var stock = feet + side * c.DayDistance + forward * c.DayForward;
            var grip = stock + barrel * c.StockLength;
            var top = Quaternion.AngleAxis(c.DayTwist, barrel) * side;
            combat.SetGroundPose(Hand.Right, new UnityEngine.Pose(grip, Quaternion.LookRotation(barrel, Vector3.ProjectOnPlane(top, barrel))));
            PlaceShieldFlat(feet - side * 0.75f + forward * 0.1f, forward);
        }

        /// <summary>
        /// Ночь с дробовиком: персонаж лежит на боку головой к костру (голова — в сторону <c>-right</c> при Roll +90),
        /// ружьё лежит на боку перед ним вдоль тела, дуло у лица, верх ружья прижат к телу.
        /// </summary>
        private void PlaceGunSleep(Vector3 feet, Vector3 forward, Vector3 right)
        {
            var c = config.Gun;
            var head = config.Sleep.Roll >= 0f ? -right : right;
            var pitch = c.NightPitch * Mathf.Deg2Rad;
            var barrel = (head * Mathf.Cos(pitch) + Vector3.up * Mathf.Sin(pitch)).normalized;
            var muzzle = feet + forward * c.NightForward + head * c.NightMuzzleToHead + Vector3.up * c.NightHeight;
            var grip = muzzle - barrel * c.MuzzleLength;
            var top = Quaternion.AngleAxis(c.NightTwist, barrel) * -forward;
            combat.SetGroundPose(Hand.Right, new UnityEngine.Pose(grip, Quaternion.LookRotation(barrel, Vector3.ProjectOnPlane(top, barrel))));
            PlaceShieldFlat(feet - head * 0.85f - forward * 0.1f, forward);
        }

        /// <summary>Щит (если в руке) лежит плашмя лицом к небу в точке <paramref name="pos"/> (высота — от земли).</summary>
        private void PlaceShieldFlat(Vector3 pos, Vector3 forward)
        {
            if (combat.HeldId(Hand.Left) == null)
            {
                combat.SetGroundPose(Hand.Left, null);
                return;
            }

            combat.SetGroundPose(Hand.Left, new UnityEngine.Pose(pos + Vector3.up * config.Sleep.ShieldHeight, Quaternion.LookRotation(Vector3.up, forward)));
        }

        private void PlaceSleep(Vector3 feet, Quaternion facing, Vector3 forward, Vector3 right)
        {
            var c = config.Sleep;
            // Лежат плашмя: клинок (+Y сокета) по земле, щит лицом (+Z сокета) к небу.
            var weaponDir = Quaternion.AngleAxis(c.WeaponYaw, Vector3.up) * forward;
            var weaponPos = feet + forward * c.WeaponForward + right * c.WeaponSide + Vector3.up * c.WeaponHeight;
            // Плоскость клинка — ось Y и Z сокета, так что Z кладём по земле поперёк клинка: клинок лежит плашмя.
            combat.SetGroundPose(Hand.Right, new UnityEngine.Pose(weaponPos, Quaternion.LookRotation(Vector3.Cross(weaponDir, Vector3.up), weaponDir)));
            if (combat.HeldId(Hand.Left) == null)
            {
                combat.SetGroundPose(Hand.Left, null);
                return;
            }

            var shieldDir = Quaternion.AngleAxis(c.ShieldYaw, Vector3.up) * forward;
            var shieldPos = feet + forward * c.ShieldForward + right * c.ShieldSide + Vector3.up * c.ShieldHeight;
            combat.SetGroundPose(Hand.Left, new UnityEngine.Pose(shieldPos, Quaternion.LookRotation(Vector3.up, shieldDir)));
        }

        private void ReleaseWeapons()
        {
            if (combat == null)
                return;
            combat.GroundWeight = 0f;
            combat.SetGroundPose(Hand.Left, null);
            combat.SetGroundPose(Hand.Right, null);
        }

        /// <summary>Сразу обычный вид, без перехода (автопрогоны пропускают меню).</summary>
        public void EndNow()
        {
            weight = 0f;
            wasInMenu = false;
            Leaving = false;
            if (shot && rig != null)
                rig.ClearShot();
            shot = false;
            if (player != null)
                player.SetSit(default);
            ReleaseWeapons();
            if (zs != null)
                zs.Clear();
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
            var lookHeight = Sleeping ? config.Sleep.LookHeight : c.LookHeight;
            var shift = Posture == MenuPose.Sit ? c.ScreenShift : config.BonfireScreenShift;
            var look = player.transform.position + Vector3.up * lookHeight - right * shift;

            var yaw = Mathf.LerpAngle(rig.Yaw, menuYaw, e);
            var pitch = Mathf.Lerp(rig.Pitch, c.Pitch, e);
            // Расстояние — по логарифму, как в сцене подбора: отъезд камеры идёт равномерно на глаз.
            var distance = Mathf.Exp(Mathf.Lerp(Mathf.Log(Mathf.Max(0.1f, rig.Distance)), Mathf.Log(Mathf.Max(0.1f, c.Distance)), e));
            rig.SetShot(yaw, pitch, distance, Vector3.Lerp(rig.FollowPoint, look, e));
            shot = true;
        }

        /// <summary>
        /// Буквы Z над головой спящего (<see cref="SleepZs"/>): выпускаются только в меню в позе сна, после старта игры
        /// новые не появляются, а летящие тают вместе с весом меню.
        /// </summary>
        private void UpdateSnore(bool inMenu)
        {
            if (!Sleeping || (weight <= 0f && zs == null))
                return;
            if (zs == null)
                zs = SleepZs.Create(transform, config.Sleep.Snore);
            var facing = Quaternion.Euler(0f, faceYaw, 0f);
            // Лежит на боку: макушка смотрит вбок (как в позе с дробовиком).
            var headDir = facing * (config.Sleep.Roll >= 0f ? Vector3.left : Vector3.right);
            var c = config.Sleep.Snore;
            var head = player.transform.position + Vector3.up * c.Height + headDir * c.ToHead;
            zs.Tick(inMenu, weight, head, headDir);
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
            Leaving = false;
            if (GameTimeScale.Paused)
                GameTimeScale.SetPaused(-1f);
            if (shot && rig != null)
                rig.ClearShot();
            shot = false;
            if (player != null)
                player.SetSit(default);
            ReleaseWeapons();
            if (hudGroup != null)
                hudGroup.alpha = 1f;
        }
    }
}
