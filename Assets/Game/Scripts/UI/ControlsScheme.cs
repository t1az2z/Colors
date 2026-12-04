using System.Collections.Generic;
using ColorsAction.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Схема управления в меню паузы (правая часть экрана): нарисованные клавиатура с мышью, геймпад Xbox или геймпад PlayStation
    /// (Art/UI/Controls; клавиша I на клавиатуре дорисована в арт — Art/Concepts/Controls/KeyboardMouse_withI.png)
    /// под активное устройство (PS — когда <see cref="GameInput.GamepadFamily"/> = "ps") и выноски — подпись с кнопкой (<see cref="PromptLine"/>, <c>{action:id}</c>) и линия к кнопке
    /// на картинке. Окно и картинки — в префабе меню (<see cref="MainMenuView.Build"/>), выноски строятся в <see cref="Init"/>
    /// по таблицам <see cref="GamepadCallouts"/> / <see cref="PsGamepadCallouts"/> / <see cref="KeyboardCallouts"/>; тексты — <c>controls.&lt;id&gt;</c> в файле языка.
    /// </summary>
    public sealed class ControlsScheme : MonoBehaviour
    {
        /// <summary>С какой стороны подпись от точки на картинке.</summary>
        public enum Side
        {
            /// <summary>Слева: подпись выровнена вправо, линия от её правого края.</summary>
            Left,

            /// <summary>Справа: подпись выровнена влево, линия от левого края.</summary>
            Right,

            /// <summary>Над картинкой: линия от низа подписи.</summary>
            Above,

            /// <summary>Под картинкой: линия от верха подписи.</summary>
            Below
        }

        /// <summary>Выноска: действие (id кнопки и ключ текста), точка на картинке (0..1 от левого нижнего угла), где подпись.</summary>
        public readonly struct Callout
        {
            public readonly string Action;
            public readonly string Text;
            public readonly Vector2 Point;
            public readonly Vector2 Label;
            public readonly Side Side;

            /// <summary>Рисовать кнопку в подписи. У клавиатуры не нужно: клавиши подписаны на самой картинке.</summary>
            public readonly bool Icon;

            public Callout(string action, string text, float u, float v, float x, float y, Side side, bool icon = true)
            {
                Icon = icon;
                Action = action;
                Text = text;
                Point = new Vector2(u, v);
                Label = new Vector2(x, y);
                Side = side;
            }
        }

        public static readonly Color LineColor = new Color(1f, 0.72f, 0.38f, 0.75f);

        private const int FontSize = 24;
        private const float LabelHalfHeight = 22f;

        // Координаты точек — по картинкам Art/UI/Controls (Gamepad 860×602, KeyboardMouse 1200×600), подписи — от центра окна.
        public static readonly Callout[] GamepadCallouts =
        {
            new Callout("block", "block", 0.27f, 0.83f, -205f, 200f, Side.Left),
            new Callout("cameraRight", "cameraRight", 0.33f, 0.785f, -205f, 130f, Side.Left),
            new Callout("move", "move", 0.29f, 0.61f, -205f, 50f, Side.Left),
            new Callout("run", "run", 0.29f, 0.6f, -205f, -10f, Side.Left),
            new Callout("items", "items", 0.385f, 0.42f, -205f, -140f, Side.Left),
            new Callout("inventory", "inventory", 0.437f, 0.58f, -100f, 290f, Side.Above),
            new Callout("pause", "pause", 0.545f, 0.58f, 100f, 290f, Side.Above),
            new Callout("attack", "attack", 0.73f, 0.83f, 205f, 200f, Side.Right),
            new Callout("cameraLeft", "cameraLeft", 0.66f, 0.785f, 205f, 130f, Side.Right),
            new Callout("wheel", "wheel", 0.727f, 0.67f, 205f, 60f, Side.Right),
            new Callout("roll", "rollRun", 0.779f, 0.59f, 205f, 0f, Side.Right),
            new Callout("interact", "interact", 0.672f, 0.59f, 205f, -60f, Side.Right),
            new Callout("jump", "jump", 0.727f, 0.506f, 205f, -120f, Side.Right),
            new Callout("switchTarget", "switchTarget", 0.59f, 0.42f, 205f, -220f, Side.Right),
            new Callout("lockOn", "lockOn", 0.59f, 0.415f, 205f, -280f, Side.Right),
        };

        // GamepadPS 860×600: крестовина вверху слева, стики внизу, L1/L2 и R1/R2 на верхних углах (исходник — Art/Concepts/Controls/GamepadPS_source.png).
        public static readonly Callout[] PsGamepadCallouts =
        {
            new Callout("block", "block", 0.22f, 0.93f, -205f, 200f, Side.Left),
            new Callout("cameraRight", "cameraRight", 0.29f, 0.885f, -205f, 130f, Side.Left),
            new Callout("items", "items", 0.225f, 0.675f, -205f, 50f, Side.Left),
            new Callout("move", "move", 0.35f, 0.47f, -205f, -40f, Side.Left),
            new Callout("run", "run", 0.35f, 0.465f, -205f, -100f, Side.Left),
            new Callout("inventory", "inventory", 0.29f, 0.808f, -100f, 290f, Side.Above),
            new Callout("pause", "pause", 0.721f, 0.808f, 100f, 290f, Side.Above),
            new Callout("attack", "attack", 0.78f, 0.93f, 205f, 200f, Side.Right),
            new Callout("cameraLeft", "cameraLeft", 0.71f, 0.885f, 205f, 130f, Side.Right),
            new Callout("wheel", "wheel", 0.79f, 0.755f, 205f, 60f, Side.Right),
            new Callout("roll", "rollRun", 0.855f, 0.67f, 205f, 0f, Side.Right),
            new Callout("interact", "interact", 0.735f, 0.67f, 205f, -60f, Side.Right),
            new Callout("jump", "jump", 0.79f, 0.58f, 205f, -120f, Side.Right),
            new Callout("switchTarget", "switchTarget", 0.66f, 0.47f, 205f, -220f, Side.Right),
            new Callout("lockOn", "lockOn", 0.66f, 0.465f, 205f, -280f, Side.Right),
        };

        /// <summary>
        /// Альтернативная схема геймпада (Xbox): L2/LT — бег (нажатие), B — перекат и бег на удержании, L1/LB — взаимодействие, R2/RT — атака, R1/RB — блок,
        /// D-pad — выбор слота, X — предмет из слота, правый стик — поворот камеры / смена цели.
        /// </summary>
        public static readonly Callout[] GamepadAltCallouts =
        {
            new Callout("run", "run", 0.27f, 0.83f, -205f, 200f, Side.Left),
            new Callout("interact", "interact", 0.33f, 0.785f, -205f, 130f, Side.Left),
            new Callout("move", "move", 0.29f, 0.61f, -205f, 50f, Side.Left),
            new Callout("items", "itemSlot", 0.385f, 0.42f, -205f, -140f, Side.Left),
            new Callout("inventory", "inventory", 0.437f, 0.58f, -100f, 290f, Side.Above),
            new Callout("pause", "pause", 0.545f, 0.58f, 100f, 290f, Side.Above),
            new Callout("attack", "attack", 0.73f, 0.83f, 205f, 200f, Side.Right),
            new Callout("block", "blockShort", 0.66f, 0.785f, 205f, 130f, Side.Right),
            new Callout("wheel", "wheel", 0.727f, 0.67f, 205f, 60f, Side.Right),
            new Callout("roll", "rollRun", 0.779f, 0.59f, 205f, 0f, Side.Right),
            new Callout("useItem", "useItem", 0.672f, 0.59f, 205f, -70f, Side.Right),
            new Callout("jump", "jump", 0.727f, 0.506f, 205f, -120f, Side.Right),
            new Callout("cameraTurn", "cameraStick", 0.59f, 0.42f, 205f, -205f, Side.Right),
            new Callout("lockOn", "lockOn", 0.59f, 0.415f, 205f, -280f, Side.Right),
        };

        /// <summary>
        /// «Тип 3» (Xbox): кнопки как в «Тип 2», D-pad вверх-вниз — слот предмета, влево-вправо — поворот камеры,
        /// правый стик — как в «Тип 1» (смена цели, фиксация).
        /// </summary>
        public static readonly Callout[] GamepadThirdCallouts =
        {
            new Callout("run", "run", 0.27f, 0.83f, -205f, 200f, Side.Left),
            new Callout("interact", "interact", 0.33f, 0.785f, -205f, 130f, Side.Left),
            new Callout("move", "move", 0.29f, 0.61f, -205f, 50f, Side.Left),
            new Callout("items", "itemSlotUpDown", 0.385f, 0.42f, -205f, -140f, Side.Left, false),
            new Callout("cameraTurn", "cameraDpad", 0.385f, 0.42f, -205f, -200f, Side.Left, false),
            new Callout("inventory", "inventory", 0.437f, 0.58f, -100f, 290f, Side.Above),
            new Callout("pause", "pause", 0.545f, 0.58f, 100f, 290f, Side.Above),
            new Callout("attack", "attack", 0.73f, 0.83f, 205f, 200f, Side.Right),
            new Callout("block", "blockShort", 0.66f, 0.785f, 205f, 130f, Side.Right),
            new Callout("wheel", "wheel", 0.727f, 0.67f, 205f, 60f, Side.Right),
            new Callout("roll", "rollRun", 0.779f, 0.59f, 205f, 0f, Side.Right),
            new Callout("useItem", "useItem", 0.672f, 0.59f, 205f, -70f, Side.Right),
            new Callout("jump", "jump", 0.727f, 0.506f, 205f, -120f, Side.Right),
            new Callout("switchTarget", "switchTarget", 0.59f, 0.42f, 205f, -220f, Side.Right),
            new Callout("lockOn", "lockOn", 0.59f, 0.415f, 205f, -280f, Side.Right),
        };

        /// <summary>«Тип 3» на картинке PlayStation.</summary>
        public static readonly Callout[] PsGamepadThirdCallouts =
        {
            new Callout("run", "run", 0.22f, 0.93f, -205f, 200f, Side.Left),
            new Callout("interact", "interact", 0.29f, 0.885f, -205f, 130f, Side.Left),
            new Callout("items", "itemSlotUpDown", 0.225f, 0.675f, -205f, 50f, Side.Left, false),
            new Callout("cameraTurn", "cameraDpad", 0.225f, 0.675f, -205f, -10f, Side.Left, false),
            new Callout("move", "move", 0.35f, 0.47f, -205f, -100f, Side.Left),
            new Callout("inventory", "inventory", 0.29f, 0.808f, -100f, 290f, Side.Above),
            new Callout("pause", "pause", 0.721f, 0.808f, 100f, 290f, Side.Above),
            new Callout("attack", "attack", 0.78f, 0.93f, 205f, 200f, Side.Right),
            new Callout("block", "blockShort", 0.71f, 0.885f, 205f, 130f, Side.Right),
            new Callout("wheel", "wheel", 0.79f, 0.755f, 205f, 60f, Side.Right),
            new Callout("roll", "rollRun", 0.855f, 0.67f, 205f, 0f, Side.Right),
            new Callout("useItem", "useItem", 0.735f, 0.67f, 205f, -70f, Side.Right),
            new Callout("jump", "jump", 0.79f, 0.58f, 205f, -120f, Side.Right),
            new Callout("switchTarget", "switchTarget", 0.66f, 0.47f, 205f, -220f, Side.Right),
            new Callout("lockOn", "lockOn", 0.66f, 0.465f, 205f, -280f, Side.Right),
        };

        /// <summary>Альтернативная схема геймпада на картинке PlayStation.</summary>
        public static readonly Callout[] PsGamepadAltCallouts =
        {
            new Callout("run", "run", 0.22f, 0.93f, -205f, 200f, Side.Left),
            new Callout("interact", "interact", 0.29f, 0.885f, -205f, 130f, Side.Left),
            new Callout("items", "itemSlot", 0.225f, 0.675f, -205f, 50f, Side.Left),
            new Callout("move", "move", 0.35f, 0.47f, -205f, -40f, Side.Left),
            new Callout("inventory", "inventory", 0.29f, 0.808f, -100f, 290f, Side.Above),
            new Callout("pause", "pause", 0.721f, 0.808f, 100f, 290f, Side.Above),
            new Callout("attack", "attack", 0.78f, 0.93f, 205f, 200f, Side.Right),
            new Callout("block", "blockShort", 0.71f, 0.885f, 205f, 130f, Side.Right),
            new Callout("wheel", "wheel", 0.79f, 0.755f, 205f, 60f, Side.Right),
            new Callout("roll", "rollRun", 0.855f, 0.67f, 205f, 0f, Side.Right),
            new Callout("useItem", "useItem", 0.735f, 0.67f, 205f, -70f, Side.Right),
            new Callout("jump", "jump", 0.79f, 0.58f, 205f, -120f, Side.Right),
            new Callout("cameraTurn", "cameraStick", 0.66f, 0.47f, 205f, -205f, Side.Right),
            new Callout("lockOn", "lockOn", 0.66f, 0.465f, 205f, -280f, Side.Right),
        };

        public static readonly Callout[] KeyboardCallouts =
        {
            new Callout("pause", "pause", 0.12f, 0.700f, -420f, 300f, Side.Above, false),
            new Callout("items", "items", 0.262f, 0.700f, -170f, 235f, Side.Above, false),
            new Callout("inventory", "inventory", 0.559f, 0.624f, 150f, 300f, Side.Above, false),
            new Callout("attack", "attack", 0.795f, 0.69f, 330f, 300f, Side.Above),
            new Callout("wheel", "wheel", 0.131f, 0.607f, -400f, 235f, Side.Above, false),
            new Callout("move", "move", 0.268f, 0.514f, -60f, 300f, Side.Above, false),
            new Callout("block", "block", 0.895f, 0.69f, 355f, 235f, Side.Above),
            new Callout("slowWalk", "slowWalk", 0.102f, 0.265f, -440f, -340f, Side.Below, false),
            new Callout("jump", "jump", 0.397f, 0.265f, -105f, -340f, Side.Below, false),
            new Callout("interact", "interact", 0.372f, 0.454f, 60f, -340f, Side.Below, false),
            new Callout("lockOn", "lockOn", 0.844f, 0.67f, 330f, -340f, Side.Below),
            new Callout("switchTarget", "switchTarget", 0.844f, 0.64f, 330f, -400f, Side.Below),
        };

        /// <summary>Клавиатура в основной схеме: бег на Shift, перекат на Alt.</summary>
        public static readonly Callout[] KeyboardMainCallouts =
        {
            new Callout("run", "run", 0.141f, 0.361f, -325f, -340f, Side.Below, false),
            new Callout("roll", "roll", 0.236f, 0.265f, -215f, -340f, Side.Below, false),
        };

        /// <summary>Клавиатура во второй схеме: перекат на Shift, удержание — бег; Alt не используется.</summary>
        public static readonly Callout[] KeyboardAltCallouts =
        {
            // В одну строку и рядом ниже: две строки «перекат, / удерживать — бег» заходят на «тихий шаг».
            new Callout("roll", "rollRunLine", 0.141f, 0.361f, -300f, -400f, Side.Below, false),
        };

        /// <summary>Четыре угла камеры: Q/E. В свободной камере не работают — выноска скрыта.</summary>
        public static readonly Callout[] KeyboardFixedCameraCallouts =
        {
            new Callout("cameraTurn", "cameraTurn", 0.206f, 0.607f, -250f, 300f, Side.Above, false),
        };

        /// <summary>
        /// Свободная камера (настройка «Свободное вращение камеры»): мышь крутит камеру — выноска к корпусу мыши поверх
        /// обычных выносок клавиатуры.
        /// </summary>
        public static readonly Callout[] KeyboardFreeCameraCallouts =
        {
            new Callout("camera", "cameraTurn", 0.844f, 0.40f, 60f, 235f, Side.Above, false),
        };

        [SerializeField] private TMP_Text title;
        [SerializeField] private RectTransform gamepad;
        [SerializeField] private RectTransform gamepadPs;
        [SerializeField] private RectTransform keyboard;

        private InputGlyphs glyphs;
        private bool built;
        private readonly List<GameObject> mainGroups = new List<GameObject>();
        private readonly List<GameObject> altGroups = new List<GameObject>();
        private readonly List<GameObject> thirdGroups = new List<GameObject>();
        private GameObject keyboardMainGroup;
        private GameObject keyboardAltGroup;
        private GameObject freeCameraGroup;
        private GameObject fixedCameraGroup;

        /// <summary>Создать выноски (кнопки под устройство рисует <see cref="PromptLine"/>).</summary>
        public void Init(InputGlyphs inputGlyphs, Strings strings)
        {
            glyphs = inputGlyphs;
            if (built)
                return;
            built = true;
            if (title != null && strings != null)
                title.text = strings.Get("controls.title");
            // У геймпадов — две группы выносок (основная и альтернативная схема), видна та, что выбрана в настройках.
            mainGroups.Add(BuildCallouts(gamepad, GamepadCallouts, strings, "Main"));
            altGroups.Add(BuildCallouts(gamepad, GamepadAltCallouts, strings, "Alt"));
            mainGroups.Add(BuildCallouts(gamepadPs, PsGamepadCallouts, strings, "Main"));
            altGroups.Add(BuildCallouts(gamepadPs, PsGamepadAltCallouts, strings, "Alt"));
            thirdGroups.Add(BuildCallouts(gamepad, GamepadThirdCallouts, strings, "Third"));
            thirdGroups.Add(BuildCallouts(gamepadPs, PsGamepadThirdCallouts, strings, "Third"));
            BuildCallouts(keyboard, KeyboardCallouts, strings, "Common");
            // Клавиатура: Shift-перекат — в «Тип 2» и «Тип 3».
            keyboardMainGroup = BuildCallouts(keyboard, KeyboardMainCallouts, strings, "Main");
            keyboardAltGroup = BuildCallouts(keyboard, KeyboardAltCallouts, strings, "Alt");
            fixedCameraGroup = BuildCallouts(keyboard, KeyboardFixedCameraCallouts, strings, "FixedCamera");
            freeCameraGroup = BuildCallouts(keyboard, KeyboardFreeCameraCallouts, strings, "FreeCamera");
            Refresh();
        }

        private void Update() => Refresh();

        private void Refresh()
        {
            var pad = glyphs != null && glyphs.UsingGamepad;
            // Схема PS — для DualShock / DualSense; нет её в префабе (меню не пересобрано) — схема Xbox.
            var ps = pad && gamepadPs != null && glyphs.Input.GamepadFamily == "ps";
            var xbox = pad && !ps;
            if (gamepad != null && gamepad.gameObject.activeSelf != xbox)
                gamepad.gameObject.SetActive(xbox);
            if (gamepadPs != null && gamepadPs.gameObject.activeSelf != ps)
                gamepadPs.gameObject.SetActive(ps);
            if (keyboard != null && keyboard.gameObject.activeSelf == pad)
                keyboard.gameObject.SetActive(!pad);
            var scheme = glyphs != null && glyphs.Input != null ? glyphs.Input.PadScheme : ColorsAction.Settings.PadScheme.Main;
            Show(mainGroups, scheme == ColorsAction.Settings.PadScheme.Main);
            Show(altGroups, scheme == ColorsAction.Settings.PadScheme.Alternative);
            Show(thirdGroups, scheme == ColorsAction.Settings.PadScheme.Third);
            var altKeys = scheme != ColorsAction.Settings.PadScheme.Main;
            if (keyboardMainGroup != null && keyboardMainGroup.activeSelf == altKeys)
                keyboardMainGroup.SetActive(!altKeys);
            if (keyboardAltGroup != null && keyboardAltGroup.activeSelf != altKeys)
                keyboardAltGroup.SetActive(altKeys);
            var free = glyphs != null && glyphs.Input != null && glyphs.Input.FreeCamera;
            if (freeCameraGroup != null && freeCameraGroup.activeSelf != free)
                freeCameraGroup.SetActive(free);
            if (fixedCameraGroup != null && fixedCameraGroup.activeSelf == free)
                fixedCameraGroup.SetActive(!free);
        }

        private static void Show(List<GameObject> groups, bool visible)
        {
            foreach (var g in groups)
                if (g != null && g.activeSelf != visible)
                    g.SetActive(visible);
        }

        /// <summary>Выноски одной схемы — в группе <c>Callouts_&lt;name&gt;</c> поверх картинки; null — нет картинки.</summary>
        private GameObject BuildCallouts(RectTransform root, Callout[] callouts, Strings strings, string name)
        {
            if (root == null)
                return null;
            var art = (RectTransform)root.Find("Art");
            if (art == null)
                return null;
            var group = UiFactory.Rect(root, "Callouts_" + name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var lines = UiFactory.Rect(group, "Lines", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var labels = UiFactory.Rect(group, "Labels", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            var drawnDots = new HashSet<Vector2>();
            foreach (var c in callouts)
            {
                var point = PointOnArt(art, c.Point);
                var from = c.Label + c.Side switch
                {
                    Side.Left => new Vector2(8f, 0f),
                    Side.Right => new Vector2(-8f, 0f),
                    Side.Above => new Vector2(0f, -LabelHalfHeight),
                    _ => new Vector2(0f, LabelHalfHeight)
                };
                Line(lines, from, point);
                if (drawnDots.Add(c.Point))
                    Dot(lines, point);
                Label(labels, c, strings);
            }

            return group.gameObject;
        }

        private static Vector2 PointOnArt(RectTransform art, Vector2 uv)
        {
            var size = art.sizeDelta;
            return art.anchoredPosition + new Vector2((uv.x - 0.5f) * size.x, (uv.y - 0.5f) * size.y);
        }

        private static void Line(RectTransform parent, Vector2 a, Vector2 b)
        {
            var d = b - a;
            var img = UiFactory.Image(parent, "Line", LineColor, new Vector2(0.5f, 0.5f), new Vector2(0f, 0.5f), a, new Vector2(d.magnitude, 2f));
            img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
            img.raycastTarget = false;
        }

        private static void Dot(RectTransform parent, Vector2 at)
        {
            var img = UiFactory.Image(parent, "Dot", MainMenuView.TitleColor, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), at, new Vector2(9f, 9f));
            UiSprites.Apply(img, UiSprites.Circle, false);
            img.raycastTarget = false;
        }

        private void Label(RectTransform parent, Callout c, Strings strings)
        {
            var pivot = c.Side switch
            {
                Side.Left => new Vector2(1f, 0.5f),
                Side.Right => new Vector2(0f, 0.5f),
                _ => new Vector2(0.5f, 0.5f)
            };
            // Подложка подписи — цвет окна: линии уходят под подпись, а не перечёркивают её.
            var plate = UiFactory.Image(parent, "Callout_" + c.Action, new Color(0.13f, 0.1f, 0.15f, 0.96f), new Vector2(0.5f, 0.5f), pivot, c.Label, new Vector2(100f, 40f));
            UiSprites.Apply(plate, UiSprites.Rounded, true);
            plate.raycastTarget = false;
            var layout = plate.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(10, 10, 4, 4);
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            var fitter = plate.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var style = new PromptStyle
            {
                Font = UiFonts.Main,
                FontSize = FontSize,
                FontStyle = FontStyles.Normal,
                TextColor = MainMenuView.SoftText,
                // Две строки — по краю у линии: у правых подписей влево, у левых вправо.
                Alignment = c.Side == Side.Right ? TextAnchor.MiddleLeft : c.Side == Side.Left ? TextAnchor.MiddleRight : TextAnchor.MiddleCenter,
                KeyColor = new Color(0.93f, 0.93f, 0.9f, 0.95f),
                KeyTextColor = new Color(0.16f, 0.16f, 0.19f, 1f),
                PadColor = new Color(0.32f, 0.32f, 0.36f, 1f),
                PadTextColor = new Color(0.95f, 0.95f, 0.95f, 1f)
            };
            var line = PromptLine.Create(plate.transform, "Text", new Vector2(100f, 30f), style, glyphs);
            var text = strings != null ? strings.Get("controls." + c.Text) : c.Text;
            var key = "{action:" + c.Action + "}";
            // Кнопка — снаружи, как на референсе: слева от текста у левых подписей, справа — у правых.
            // Длинная подпись в две строки (текст с \n, например у B): кнопка — у первой строки.
            var lines = text.Split('\n');
            var first = !c.Icon ? lines[0] : c.Side == Side.Right ? lines[0] + " " + key : key + " " + lines[0];
            line.SetText(lines.Length > 1 ? first + "\n" + string.Join("\n", lines, 1, lines.Length - 1) : first);
        }

        /// <summary>
        /// Окно схемы для префаба меню: справа на весь рост, заголовок, три картинки устройств (видна одна).
        /// <paramref name="sprite"/> — как в <see cref="MainMenuView.Build"/>.
        /// </summary>
        public static ControlsScheme Build(Transform parent, System.Func<string, Sprite> sprite, Image panel)
        {
            var scheme = panel.gameObject.AddComponent<ControlsScheme>();
            scheme.title = UiFactory.Text(panel.transform, "Title", "Управление", 52, TextAnchor.MiddleLeft, MainMenuView.TitleColor);
            scheme.title.fontStyle = FontStyles.Bold;
            var tr = scheme.title.rectTransform;
            tr.anchorMin = tr.anchorMax = tr.pivot = new Vector2(0f, 1f);
            tr.anchoredPosition = new Vector2(70f, -34f);
            tr.sizeDelta = new Vector2(700f, 70f);
            UiFactory.Outline(scheme.title);

            scheme.gamepad = Device(panel.transform, "Gamepad", sprite("Controls/Gamepad"), new Vector2(0f, -40f), 470f);
            // Геймпад PS на картинке занимает почти всю ширину (у Xbox поля шире) — уже, чтобы на экране был того же размера.
            scheme.gamepadPs = Device(panel.transform, "GamepadPS", sprite("Controls/GamepadPS"), new Vector2(0f, -40f), 400f);
            scheme.keyboard = Device(panel.transform, "KeyboardMouse", sprite("Controls/KeyboardMouse"), new Vector2(0f, -40f), 1000f);
            return scheme;
        }

        private static RectTransform Device(Transform parent, string name, Sprite art, Vector2 center, float width)
        {
            var root = UiFactory.Rect(parent, name, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var aspect = art != null ? art.rect.height / art.rect.width : 0.6f;
            var img = UiFactory.Image(root, "Art", Color.white, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), center, new Vector2(width, width * aspect));
            img.sprite = art;
            img.preserveAspect = true;
            img.raycastTarget = false;
            img.enabled = art != null;
            return root;
        }
    }
}
