using System.Collections.Generic;
using ColorsAction.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Схема управления в меню паузы (правая часть экрана): нарисованные клавиатура с мышью или геймпад (Art/UI/Controls)
    /// под активное устройство и выноски — подпись с кнопкой (<see cref="PromptLine"/>, <c>{action:id}</c>) и линия к кнопке
    /// на картинке. Окно и картинки — в префабе меню (<see cref="MainMenuView.Build"/>), выноски строятся в <see cref="Init"/>
    /// по таблицам <see cref="GamepadCallouts"/> / <see cref="KeyboardCallouts"/>; тексты — <c>controls.&lt;id&gt;</c> в файле языка.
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
            new Callout("block", "block", 0.27f, 0.83f, -240f, 200f, Side.Left),
            new Callout("cameraRight", "cameraRight", 0.33f, 0.785f, -240f, 130f, Side.Left),
            new Callout("move", "move", 0.29f, 0.61f, -240f, 50f, Side.Left),
            new Callout("run", "run", 0.29f, 0.6f, -240f, -10f, Side.Left),
            new Callout("items", "items", 0.385f, 0.42f, -240f, -140f, Side.Left),
            new Callout("inventory", "inventory", 0.437f, 0.58f, -100f, 240f, Side.Above),
            new Callout("pause", "pause", 0.545f, 0.58f, 100f, 240f, Side.Above),
            new Callout("attack", "attack", 0.73f, 0.83f, 240f, 200f, Side.Right),
            new Callout("cameraLeft", "cameraLeft", 0.66f, 0.785f, 240f, 130f, Side.Right),
            new Callout("wheel", "wheel", 0.727f, 0.67f, 240f, 60f, Side.Right),
            new Callout("roll", "roll", 0.779f, 0.59f, 240f, 0f, Side.Right),
            new Callout("interact", "interact", 0.672f, 0.59f, 240f, -60f, Side.Right),
            new Callout("jump", "jump", 0.727f, 0.506f, 240f, -120f, Side.Right),
            new Callout("switchTarget", "switchTarget", 0.59f, 0.42f, 240f, -220f, Side.Right),
            new Callout("lockOn", "lockOn", 0.59f, 0.415f, 240f, -280f, Side.Right),
        };

        public static readonly Callout[] KeyboardCallouts =
        {
            new Callout("pause", "pause", 0.12f, 0.700f, -420f, 300f, Side.Above, false),
            new Callout("cameraTurn", "cameraTurn", 0.206f, 0.607f, -250f, 300f, Side.Above, false),
            new Callout("items", "items", 0.262f, 0.700f, -170f, 235f, Side.Above, false),
            new Callout("inventory", "inventory", 0.559f, 0.607f, 150f, 300f, Side.Above, false),
            new Callout("attack", "attack", 0.795f, 0.69f, 330f, 300f, Side.Above),
            new Callout("wheel", "wheel", 0.131f, 0.607f, -400f, 235f, Side.Above, false),
            new Callout("move", "move", 0.268f, 0.514f, -60f, 300f, Side.Above, false),
            new Callout("block", "block", 0.895f, 0.69f, 390f, 235f, Side.Above),
            new Callout("run", "run", 0.141f, 0.361f, -420f, -340f, Side.Below, false),
            new Callout("roll", "roll", 0.236f, 0.265f, -280f, -340f, Side.Below, false),
            new Callout("jump", "jump", 0.397f, 0.265f, -120f, -340f, Side.Below, false),
            new Callout("interact", "interact", 0.372f, 0.454f, 60f, -340f, Side.Below, false),
            new Callout("lockOn", "lockOn", 0.844f, 0.67f, 330f, -340f, Side.Below),
            new Callout("switchTarget", "switchTarget", 0.844f, 0.64f, 330f, -400f, Side.Below),
        };

        /// <summary>Пустая клавиша на картинке клавиатуры, где стоит I (инвентарь) — подпись рисуется поверх.</summary>
        public static readonly Vector2 InventoryKey = new Vector2(0.559f, 0.574f);

        [SerializeField] private TMP_Text title;
        [SerializeField] private RectTransform gamepad;
        [SerializeField] private RectTransform keyboard;

        private InputGlyphs glyphs;
        private bool built;

        /// <summary>Создать выноски (кнопки под устройство рисует <see cref="PromptLine"/>).</summary>
        public void Init(InputGlyphs inputGlyphs, Strings strings)
        {
            glyphs = inputGlyphs;
            if (built)
                return;
            built = true;
            if (title != null && strings != null)
                title.text = strings.Get("controls.title");
            BuildCallouts(gamepad, GamepadCallouts, false, strings);
            BuildCallouts(keyboard, KeyboardCallouts, true, strings);
            Refresh();
        }

        private void Update() => Refresh();

        private void Refresh()
        {
            var pad = glyphs != null && glyphs.UsingGamepad;
            if (gamepad != null && gamepad.gameObject.activeSelf != pad)
                gamepad.gameObject.SetActive(pad);
            if (keyboard != null && keyboard.gameObject.activeSelf == pad)
                keyboard.gameObject.SetActive(!pad);
        }

        private void BuildCallouts(RectTransform root, Callout[] callouts, bool keyboardDevice, Strings strings)
        {
            if (root == null)
                return;
            var art = (RectTransform)root.Find("Art");
            if (art == null)
                return;
            var lines = UiFactory.Rect(root, "Lines", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            lines.SetSiblingIndex(art.GetSiblingIndex() + 1);
            var labels = UiFactory.Rect(root, "Labels", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);

            if (keyboardDevice)
            {
                // На картинке клавиша I пустая — подсвечиваем её, как остальные клавиши игры: светлая клавиша, тёмная буква.
                var cap = UiFactory.Image(art, "KeyICap", new Color(0.96f, 0.85f, 0.73f, 1f), InventoryKey, new Vector2(0.5f, 0.5f), new Vector2(0f, 2f), new Vector2(40f, 40f));
                UiSprites.Apply(cap, UiSprites.Rounded, true);
                cap.pixelsPerUnitMultiplier = 2.5f;
                cap.raycastTarget = false;
                var key = UiFactory.Text(art, "KeyI", "I", 30, TextAnchor.MiddleCenter, new Color(0.24f, 0.13f, 0.2f, 1f));
                key.fontStyle = FontStyles.Bold;
                key.raycastTarget = false;
                var r = key.rectTransform;
                r.anchorMin = r.anchorMax = InventoryKey;
                r.anchoredPosition = Vector2.zero;
                r.sizeDelta = new Vector2(50, 50);
            }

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
                Alignment = TextAnchor.MiddleCenter,
                KeyColor = new Color(0.93f, 0.93f, 0.9f, 0.95f),
                KeyTextColor = new Color(0.16f, 0.16f, 0.19f, 1f),
                PadColor = new Color(0.32f, 0.32f, 0.36f, 1f),
                PadTextColor = new Color(0.95f, 0.95f, 0.95f, 1f)
            };
            var line = PromptLine.Create(plate.transform, "Text", new Vector2(100f, 30f), style, glyphs);
            var text = strings != null ? strings.Get("controls." + c.Text) : c.Text;
            var key = "{action:" + c.Action + "}";
            // Кнопка — снаружи, как на референсе: слева от текста у левых подписей, справа — у правых.
            line.SetText(!c.Icon ? text : c.Side == Side.Right ? text + " " + key : key + " " + text);
        }

        /// <summary>
        /// Окно схемы для префаба меню: справа на весь рост, заголовок, две картинки устройств (видна одна).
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

            scheme.gamepad = Device(panel.transform, "Gamepad", sprite("Controls/Gamepad"), new Vector2(0f, -40f), 520f);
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
