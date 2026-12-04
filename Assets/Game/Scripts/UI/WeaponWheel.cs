using System;
using System.Collections.Generic;
using ColorsAction.Combat;
using ColorsAction.Configs;
using ColorsAction.Inventory;
using ColorsAction.Progression;
using GameCore.Config;
using GameCore.DI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Колесо выбора оружия (GDD, раздел 7). Короткое нажатие кнопки колеса (TAB / Y, отпущена раньше
    /// <see cref="WeaponWheelConfig.HoldTime"/>) берёт в руки предыдущее оружие (<see cref="PlayerInventory.Previous"/>, в HUD —
    /// маленький кружок справа снизу от текущего). Пока кнопка зажата дольше, время сильно замедлено, на экране —
    /// круг из 6 цветов (<see cref="CombatConfig.ColorWheel"/>, жёлтый сверху, по часовой). Найденное оружие стоит
    /// в секторе своего цвета; сектор без оружия виден сразу, но тусклый, со знаком «?». Сектор выбирается движением
    /// курсором мыши (лепесток под курсором, курсор при открытии — в центре) или левым стиком геймпада; отпускание кнопки делает оружие
    /// активным. У смены есть кулдаун (<see cref="WeaponWheelConfig"/>, Combat.json → weaponWheel).
    /// Вёрстка — префаб Resources/UI/WeaponWheel (собирает WeaponWheelPrefabBuilder по макету Tools/UI/ref_weapon_wheel.png,
    /// спрайты Art/UI/Wheel рисует Tools/UI/make_ui_sprites.py). Выбранный сектор ярче остальных, в белой обводке и
    /// с ромбом на рамке; середина залита его цветом, в ней название оружия и подпись.
    /// </summary>
    public sealed partial class WeaponWheel : GameBehaviour
    {
        public const string Resource = "UI/WeaponWheel";

        /// <summary>Геометрия колеса в пикселях 1080p — как WHEEL в Tools/UI/make_ui_sprites.py.</summary>
        public const float Radius = 392f;
        public const float SectorInner = 168f;
        public const float SectorOuter = 350f;

        /// <summary>Радиус ромба выбранного сектора — середина рамки.</summary>
        public const float MarkerRadius = Radius - 10f;

        private static readonly Color HubIdle = new Color(0.27f, 0.2f, 0.34f, 1f);
        private static readonly Color Muted = new Color(0.2f, 0.15f, 0.26f, 1f);

        [Serializable]
        public sealed class SectorView
        {
            public RectTransform Rect;
            public Image Fill;
            public Image Outline;
            public Image Icon;
            public TMP_Text Label;
        }

        [SerializeField] private RectTransform wheel;
        [SerializeField] private CanvasGroup group;
        [SerializeField] private Image hub;
        [SerializeField] private TMP_Text title;
        [SerializeField] private TMP_Text subtitle;
        [Tooltip("Ромб на рамке напротив выбранного сектора.")]
        [SerializeField] private RectTransform marker;
        [Tooltip("Секторы по часовой от верха; цвет i-го — i-й цвет круга Combat.json colorWheel.")]
        [SerializeField] private SectorView[] sectorViews = Array.Empty<SectorView>();
        [SerializeField] private Color titleLight = new Color(0.97f, 0.92f, 0.92f, 1f);
        [SerializeField] private Color subtitleLight = new Color(0.93f, 0.75f, 0.74f, 1f);

        /// <summary>Колесо открыто: камера и атаки не читают мышь и стик.</summary>
        public static bool IsOpen { get; private set; }

        /// <summary>Сколько раз оружие сменено через колесо (для автотестов).</summary>
        public int Switches { get; private set; }

        /// <summary>Сколько раз оружие сменено коротким нажатием на предыдущее (для автотестов).</summary>
        public int Swaps { get; private set; }

        /// <summary>Когда зажата кнопка колеса (реальное время); -1 — не зажата.</summary>
        private float pressStart = -1f;

        private GameSession session;
        private GameInput input;
        private Palette palette;
        private ItemIcons icons;
        private DamageRules rules;
        private WeaponWheelConfig config;

        private readonly List<Sector> sectors = new List<Sector>();

        private float openT;
        private int hovered = -1;

        /// <summary>
        /// Мышь выбирает сектор, на который указывает курсор (лепестки — как кнопки): пока колесо открыто, курсор свободен
        /// (CameraRig), при открытии он ставится в центр колеса. Пока мышь не сдвинулась после открытия, сектор не меняет.
        /// </summary>
        private Vector2 mouseAtOpen;
        private bool mouseMoved;
        private float cooldownUntil;
        private bool wasOpen;

        /// <summary>Сектор, выбранный автотестом вместо мыши и стика (null — обычный выбор).</summary>
        public int? ScriptedSector { get; set; }

        /// <summary>Сектор под курсором или стиком; -1 — ни один (для автотестов).</summary>
        public int Hovered => hovered;

        /// <summary>Поставить курсор мыши в точку экрана (для автотестов: у сборки редактора нет Input System).</summary>
        public static void ScriptMousePosition(Vector2 screen)
        {
            if (Mouse.current != null)
                InputState.Change(Mouse.current.position, screen);
        }

        /// <summary>Центр колеса на экране и сколько пикселей экрана в пикселе макета 1080p (для автотестов).</summary>
        public Vector2 ScreenCenter(out float scale)
        {
            scale = wheel.lossyScale.x;
            return RectTransformUtility.WorldToScreenPoint(null, wheel.position);
        }

        private RectTransform colorHint;

        /// <summary>Ромбики прокачки в середине колеса, над названием: всего <see cref="WeaponUpgrades.MaxTier"/>, залиты по уровню.</summary>
        private readonly List<Image> pips = new List<Image>();

        /// <summary>Высота ряда ромбиков над центром (там, где раньше был ромб рамки середины), px 1080p.</summary>
        private const float PipsY = 82f;
        private readonly List<HintCell> hintCells = new List<HintCell>();

        /// <summary>
        /// Ячейка блока «урон по цвету врага»: враги на расстоянии <see cref="Distance"/> по кругу от цвета оружия
        /// (квадраты их цветов) и стрелки по множителю урона из Combat.json colorDistanceMultipliers.
        /// </summary>
        private sealed class HintCell
        {
            public int Distance;
            public Image[] Swatches;
            public TMP_Text Arrow;
            public readonly List<string> Colors = new List<string>();
        }

        private sealed class Sector
        {
            public string Color;
            public SectorView View;
            public Item Weapon;
        }

        /// <summary>Создать колесо поверх HUD из префаба Resources/UI/WeaponWheel.</summary>
        public static WeaponWheel Create(Transform parent, IResolver resolver)
        {
            var prefab = Resources.Load<WeaponWheel>(Resource);
            if (prefab == null)
            {
                Debug.LogError($"WeaponWheel: нет префаба Resources/{Resource} (ColorsAction/UI/Rebuild Weapon Wheel)");
                return null;
            }

            var wheel = Instantiate(prefab, parent, false);
            wheel.name = "WeaponWheel";
            wheel.Construct(resolver);
            return wheel;
        }

        protected override void OnConstruct(IResolver resolver)
        {
            session = resolver.Resolve<GameSession>();
            input = resolver.Resolve<GameInput>();
            palette = resolver.Resolve<Palette>();
            rules = resolver.Resolve<DamageRules>();
            config = resolver.Resolve<ConfigService>().Load<CombatConfig>(ConfigKeys.Combat).WeaponWheel ?? new WeaponWheelConfig();
            Bind();
        }

        private void OnDisable()
        {
            pressStart = -1f;
            Close();
        }

        /// <summary>Цвета круга → секторы префаба (по порядку, по часовой от верха).</summary>
        private void Bind()
        {
            sectors.Clear();
            var colors = rules.Wheel.Colors;
            if (colors.Count != sectorViews.Length)
                Debug.LogWarning($"WeaponWheel: цветов в круге {colors.Count}, секторов в префабе {sectorViews.Length}");
            for (int i = 0; i < Mathf.Min(colors.Count, sectorViews.Length); i++)
                sectors.Add(new Sector { Color = colors[i], View = sectorViews[i] });
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;
            ScreenDim.Apply(group.transform);
            if (marker != null)
                marker.gameObject.SetActive(false);
            BuildColorHint();
            BuildPips();
            BuildRing();
        }

        // ------------------------------------------------------------------ инвентарь

        private Item ActiveWeapon => session.Inventory.Active;

        private bool Activate(Item item) => session.Inventory.SetActive(item);

        private Item WeaponOfColor(string color) => session.Inventory.WeaponOfColor(color);

        // ------------------------------------------------------------------ ход

        private bool WheelHeld => input.Held(GameAction.Wheel);

        private void Update()
        {
            if (session == null || wheel == null)
                return;
            if (icons == null)
            {
                var hud = FindAnyObjectByType<Hud>();
                icons = hud != null ? hud.Icons : null;
            }

            // Короткое нажатие (отпущена раньше HoldTime) — предыдущее оружие; удержание — колесо.
            var allowed = session.PlayerControl.Value && !PickupSequence.Playing && !RevealDirector.Playing;
            var held = WheelHeld && allowed;
            if (held && pressStart < 0f)
                pressStart = Time.unscaledTime;
            else if (!held && pressStart >= 0f)
            {
                if (!wasOpen && allowed)
                    SwapToPrevious();
                pressStart = -1f;
            }

            var wantOpen = held && (wasOpen || Time.unscaledTime - pressStart >= config.HoldTime);
            if (wantOpen && !wasOpen)
                Open();
            else if (!wantOpen && wasOpen)
            {
                Choose();
                Close();
            }

            wasOpen = wantOpen;
            var speed = 1f / Mathf.Max(0.01f, config.OpenTime);
            openT = Mathf.MoveTowards(openT, IsOpen ? 1f : 0f, Time.unscaledDeltaTime * speed);
            group.alpha = openT;
            wheel.localScale = Vector3.one * Mathf.Lerp(0.85f, 1f, openT);
            if (!IsOpen)
                return;

            var picked = PickSector();
            // Сектор с оружием под курсором сменился — нота его цвета (шесть фиксированных нот).
            if (picked != hovered && picked >= 0 && picked < sectors.Count && sectors[picked].Weapon != null)
                GameAudio.Play("ui.wheel." + sectors[picked].Color);
            hovered = picked;
            Refresh();
            UpdateRing(false);
        }

        /// <summary>Сколько кнопка была зажата перед последним открытием колеса, секунды (для автотестов).</summary>
        public float LastHoldBeforeOpen { get; private set; }

        private void Open()
        {
            IsOpen = true;
            LastHoldBeforeOpen = pressStart >= 0f ? Time.unscaledTime - pressStart : 0f;
            hovered = -1;
            mouseMoved = false;
            var m = Mouse.current;
            if (m != null && !input.UsingGamepad)
            {
                // Курсор — в центр колеса: оттуда до любого лепестка одинаково.
                var center = RectTransformUtility.WorldToScreenPoint(null, wheel.position);
                m.WarpCursorPosition(center);
                InputState.Change(m.position, center);
                mouseAtOpen = center;
            }
            else
                mouseAtOpen = m != null ? m.position.ReadValue() : Vector2.zero;
            GameTimeScale.SetSlowMotion(config.TimeScale);
            GameAudio.Play("ui.wheel_open");
            Refresh();
            UpdateRing(true);
        }

        private void Close()
        {
            if (!IsOpen)
                return;
            IsOpen = false;
            GameAudio.Play("ui.wheel_close");
            // Фриз-кадры удара, если идут, держат время сами (GameTimeScale).
            GameTimeScale.SetSlowMotion(1f);
        }

        /// <summary>Короткое нажатие кнопки колеса: взять в руки предыдущее оружие (тот же кулдаун, что у колеса).</summary>
        private void SwapToPrevious()
        {
            if (Time.unscaledTime < cooldownUntil || !session.Inventory.SwapToPrevious())
                return;
            Swaps++;
            cooldownUntil = Time.unscaledTime + config.SwitchCooldown;
            GameAudio.Play("ui.wheel." + ActiveWeapon?.Config.Color);
        }

        private void Choose()
        {
            if (hovered < 0 || hovered >= sectors.Count)
                return;
            var weapon = sectors[hovered].Weapon;
            if (weapon == null || weapon == ActiveWeapon || Time.unscaledTime < cooldownUntil)
                return;
            if (Activate(weapon))
            {
                Switches++;
                cooldownUntil = Time.unscaledTime + config.SwitchCooldown;
            }
        }

        /// <summary>
        /// Сектор под курсором мыши (по положению: середина колеса — ни один, за краем — по направлению) или по левому
        /// стику геймпада (по направлению, мёртвая зона); без нового ввода — прежний.
        /// </summary>
        private int PickSector()
        {
            if (ScriptedSector.HasValue)
                return ScriptedSector.Value;
            if (sectors.Count == 0)
                return hovered;
            var stick = input.WheelStick;
            if (stick.magnitude > config.DeadZone)
                return SectorAt(stick);

            var mouse = Mouse.current;
            if (mouse == null)
                return hovered;
            var pos = mouse.position.ReadValue();
            if (!mouseMoved)
            {
                if ((pos - mouseAtOpen).sqrMagnitude < 9f)
                    return hovered;
                mouseMoved = true;
            }

            // Точка в координатах колеса (px 1080p, с учётом масштаба холста и анимации открытия).
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(wheel, pos, null, out var local))
                return hovered;
            return local.magnitude < SectorInner ? -1 : SectorAt(local);
        }

        /// <summary>Сектор по направлению от центра: 0 — верх, по часовой.</summary>
        private int SectorAt(Vector2 dir)
        {
            var angle = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
            if (angle < 0f)
                angle += 360f;
            var step = 360f / sectors.Count;
            return Mathf.FloorToInt((angle + step * 0.5f) / step) % sectors.Count;
        }

        private void Refresh()
        {
            var active = ActiveWeapon;
            var cooling = Time.unscaledTime < cooldownUntil;
            for (int i = 0; i < sectors.Count; i++)
            {
                var s = sectors[i];
                var v = s.View;
                s.Weapon = WeaponOfColor(s.Color);
                var baseColor = palette.Get(s.Color);
                var owned = s.Weapon != null;
                var hover = i == hovered;
                // Сектор — приглушённый цвет круга; пустой — ещё глуше (игрок видит, сколько оружия ещё найти);
                // выбранный — ярче остальных и в белой обводке, чтобы бросался в глаза.
                Color color;
                if (hover)
                    color = Color.Lerp(baseColor, Color.white, 0.3f);
                else if (owned)
                    color = Color.Lerp(baseColor, Muted, s.Weapon == active ? 0.15f : 0.3f);
                else
                    color = Color.Lerp(baseColor, Muted, 0.5f);
                color.a = 1f;
                v.Fill.color = color;
                var scale = Vector3.one * (hover ? 1.03f : 1f);
                v.Rect.localScale = scale;
                if (v.Outline != null)
                {
                    v.Outline.enabled = hover;
                    v.Outline.rectTransform.localScale = scale;
                }

                if (owned && icons != null)
                {
                    icons.Apply(v.Icon, s.Weapon, baseColor);
                    v.Label.text = "";
                }
                else
                {
                    v.Icon.enabled = false;
                    v.Label.text = owned ? s.Weapon.Config.Name : "?";
                }
            }

            var h = hovered >= 0 && hovered < sectors.Count ? sectors[hovered] : null;
            PlaceMarker();
            PaintHub(h, active);
            RefreshPips(h != null ? h.Weapon : active);
            RefreshColorHint(h != null ? h.Color : active?.Config.Color);
            if (h?.Weapon != null)
            {
                title.text = h.Weapon.Config.Name;
                subtitle.text = h.Weapon == active ? "в руках" : cooling ? "перезарядка" : "отпусти — взять";
            }
            else if (h != null)
            {
                title.text = "—";
                subtitle.text = "оружие не найдено";
            }
            else
            {
                title.text = active != null ? active.Config.Name : "Без оружия";
                subtitle.text = "выбери цвет";
            }
        }

        /// <summary>Ромб на рамке — посередине выбранного сектора.</summary>
        private void PlaceMarker()
        {
            if (marker == null)
                return;
            // Выбранный сектор отмечает ромб внешнего кольца (WeaponWheel.Ring) — маленький ромб на рамке не нужен.
            if (ringPivot != null)
            {
                marker.gameObject.SetActive(false);
                return;
            }

            var show = hovered >= 0 && hovered < sectors.Count;
            marker.gameObject.SetActive(show);
            if (!show)
                return;
            var angle = hovered * (360f / sectors.Count) * Mathf.Deg2Rad;
            marker.anchoredPosition = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle)) * MarkerRadius;
        }

        /// <summary>
        /// Середина колеса — цвет выбранного сектора (пустой сектор — приглушённый), без выбора — цвет оружия в руках
        /// или тёмная. Текст тёмный на светлых цветах (жёлтый), светлый на тёмных.
        /// </summary>
        private void PaintHub(Sector h, Item active)
        {
            Color fill;
            if (h != null)
                fill = h.Weapon != null ? palette.Get(h.Color) : Color.Lerp(HubIdle, palette.Get(h.Color), 0.5f);
            else if (active != null && !string.IsNullOrEmpty(active.Config.Color))
                fill = Color.Lerp(HubIdle, palette.Get(active.Config.Color), 0.6f);
            else
                fill = HubIdle;
            fill.a = 1f;
            hub.color = fill;

            var light = 0.299f * fill.r + 0.587f * fill.g + 0.114f * fill.b > 0.55f;
            title.color = light ? new Color(0.12f, 0.08f, 0.14f) : titleLight;
            subtitle.color = light ? new Color(0.12f, 0.08f, 0.14f, 0.75f) : subtitleLight;
        }
    
        // ------------------------------------------------------------------ ромбики прокачки

        private void BuildPips()
        {
            if (pips.Count > 0 || wheel == null)
                return;
            const float size = 22f;
            const float step = 28f;
            var n = WeaponUpgrades.MaxTier;
            for (int i = 0; i < n; i++)
            {
                var x = (i - (n - 1) * 0.5f) * step;
                var pip = UiFactory.Image(wheel, "UpgradePip" + i, Color.white, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(x, PipsY), Vector2.one * size);
                pip.raycastTarget = false;
                pip.preserveAspect = true;
                pips.Add(pip);
            }
        }

        /// <summary>Уровень прокачки оружия <paramref name="weapon"/>: залито столько ромбиков, сколько ступеней куплено; нет оружия — ряд скрыт.</summary>
        private void RefreshPips(Item weapon)
        {
            var level = weapon != null ? session.Upgrades.Level(weapon.Config.Id) : -1;
            for (int i = 0; i < pips.Count; i++)
            {
                var pip = pips[i];
                pip.enabled = level >= 0;
                if (level < 0)
                    continue;
                pip.sprite = i < level ? UiSprites.Diamond : UiSprites.DiamondOutline;
                pip.color = title.color;
            }
        }

        /// <summary>Сколько ромбиков прокачки залито (для автотестов); -1 — ряд скрыт.</summary>
        public int PipsFilled
        {
            get
            {
                if (pips.Count == 0 || !pips[0].enabled)
                    return -1;
                var n = 0;
                foreach (var p in pips)
                    if (p.sprite == UiSprites.Diamond)
                        n++;
                return n;
            }
        }

        // ------------------------------------------------------------------ блок «урон по цвету врага»

        /// <summary>
        /// Блок внизу экрана, отдельно от секторов (чтобы не читалось как «оружие против оружия»): против каких врагов
        /// сильно оружие под курсором. Ячейки — враг напротив на круге (▲▲), его соседи (▲), соседи цвета оружия (▼)
        /// и враг того же цвета (▼▼);
        /// стрелки — по множителю урона на этом расстоянии. Строится кодом поверх префаба, как плашка подсказок HUD.
        /// </summary>
        private void BuildColorHint()
        {
            if (colorHint != null || group == null)
                return;
            var count = rules.Wheel.Count;
            if (count < 2)
                return;
            var panel = UiFactory.Image(group.transform, "ColorHint", UiFactory.PanelColor, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 28f), new Vector2(400f, 80f));
            UiSprites.Apply(panel, UiSprites.Rounded, true);
            panel.raycastTarget = false;
            colorHint = panel.rectTransform;
            Row(panel.gameObject, 40, new RectOffset(30, 34, 14, 14));
            var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var caption = UiFactory.Text(panel.transform, "Caption", "по врагам", 24, TextAnchor.MiddleLeft, UiFactory.MutedText);
            Size(caption.gameObject, -1f, 48f);

            // Ячейка на каждое расстояние по кругу, от противоположного цвета до своего: на круге из 6 — напротив,
            // соседи противоположного, соседи своего, свой. Квадратов в ячейке — сколько цветов на таком расстоянии.
            var half = count / 2;
            for (int c = 0; c <= half; c++)
            {
                var d = half - c;
                var width = d == 0 || d * 2 == count ? 1 : 2;
                var cell = new GameObject("Cell" + c, typeof(RectTransform));
                cell.transform.SetParent(panel.transform, false);
                Row(cell, 8, new RectOffset(0, 0, 0, 0));
                var view = new HintCell { Distance = d, Swatches = new Image[width] };
                for (int i = 0; i < width; i++)
                {
                    var swatch = UiFactory.Image(cell.transform, "Swatch" + i, Color.white, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.one * 40f);
                    UiSprites.Apply(swatch, UiSprites.Rounded, true);
                    swatch.pixelsPerUnitMultiplier = 2.5f;
                    swatch.raycastTarget = false;
                    Size(swatch.gameObject, 40f, 40f);
                    view.Swatches[i] = swatch;
                }

                var arrow = UiFactory.Text(cell.transform, "Arrow", "▲", 30, TextAnchor.MiddleCenter, UiFactory.TextColor);
                arrow.characterSpacing = -8f;
                Size(arrow.gameObject, 44f, 40f);
                view.Arrow = arrow;
                hintCells.Add(view);
            }

            colorHint.gameObject.SetActive(false);
        }

        private static void Row(GameObject go, float spacing, RectOffset padding)
        {
            var layout = go.AddComponent<HorizontalLayoutGroup>();
            layout.padding = padding;
            layout.spacing = spacing;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
        }

        private static void Size(GameObject go, float width, float height)
        {
            var e = go.AddComponent<LayoutElement>();
            if (width >= 0f)
                e.preferredWidth = width;
            e.preferredHeight = height;
        }

        /// <summary>Блок под цвет оружия <paramref name="weaponColor"/>; цвета нет на круге — блок скрыт.</summary>
        private void RefreshColorHint(string weaponColor)
        {
            if (colorHint == null)
                return;
            var wheelColors = rules.Wheel;
            var show = wheelColors.IndexOf(weaponColor) >= 0;
            colorHint.gameObject.SetActive(show);
            if (!show)
                return;
            foreach (var cell in hintCells)
            {
                cell.Colors.Clear();
                foreach (var color in wheelColors.Colors)
                    if (wheelColors.Distance(weaponColor, color) == cell.Distance && cell.Colors.Count < cell.Swatches.Length)
                        cell.Colors.Add(color);
                for (int i = 0; i < cell.Swatches.Length; i++)
                {
                    var on = i < cell.Colors.Count;
                    cell.Swatches[i].gameObject.SetActive(on);
                    if (on)
                    {
                        var c = palette.Get(cell.Colors[i]);
                        c.a = 1f;
                        cell.Swatches[i].color = c;
                    }
                }

                // Стрелки по множителю урона на этом расстоянии (Combat.json colorDistanceMultipliers): самый сильный — ▲▲,
                // выше 1 — ▲, ниже 1 — ▼, самый слабый — ▼▼.
                var m = cell.Colors.Count > 0 ? wheelColors.Multiplier(weaponColor, cell.Colors[0]) : 1f;
                MultiplierRange(weaponColor, out var lo, out var hi);
                const float eps = 1e-4f;
                var up = m > 1f + eps;
                var down = m < 1f - eps;
                var twice = up && m >= hi - eps || down && m <= lo + eps;
                cell.Arrow.text = up || down ? (twice ? "▲▲" : "▲") : "=";
                // ▼ в шрифте нет — тот же ▲, повёрнутый вниз; слабый удар — приглушённый.
                cell.Arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, down ? 180f : 0f);
                cell.Arrow.color = down ? UiFactory.MutedText : UiFactory.TextColor;
            }
        }

        /// <summary>Самый слабый и самый сильный множитель урона оружием цвета <paramref name="weaponColor"/> по цветам круга.</summary>
        private void MultiplierRange(string weaponColor, out float lo, out float hi)
        {
            lo = float.MaxValue;
            hi = float.MinValue;
            foreach (var c in rules.Wheel.Colors)
            {
                var m = rules.Wheel.Multiplier(weaponColor, c);
                lo = Mathf.Min(lo, m);
                hi = Mathf.Max(hi, m);
            }
        }

        /// <summary>
        /// Что показывает блок «урон по цвету врага» (для автотестов): «red ▲▲ | lilac,orange ▲ | yellow,blue ▼ | green ▼▼»;
        /// пустая строка — блок скрыт.
        /// </summary>
        public string ColorHintSummary
        {
            get
            {
                if (colorHint == null || !colorHint.gameObject.activeInHierarchy)
                    return "";
                var parts = new List<string>();
                foreach (var cell in hintCells)
                {
                    var down = Mathf.Abs(cell.Arrow.rectTransform.localEulerAngles.z - 180f) < 1f;
                    parts.Add(string.Join(",", cell.Colors) + " " + (down ? cell.Arrow.text.Replace('▲', '▼') : cell.Arrow.text));
                }

                return string.Join(" | ", parts);
            }
        }
    }
}
