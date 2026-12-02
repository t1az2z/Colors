using System.Collections.Generic;
using ColorsAction.Localization;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ColorsAction.Unity
{
    /// <summary>Как рисовать кнопку: клавиша, кнопка мыши, круглая кнопка геймпада, прочие кнопки геймпада.</summary>
    public enum GlyphShape
    {
        Key,
        Mouse,
        FaceButton,
        PadButton
    }

    /// <summary>Одна кнопка для подсказки: подпись, иконка (если есть спрайт) и форма.</summary>
    public readonly struct InputGlyph
    {
        public readonly string Label;
        public readonly Sprite Icon;
        public readonly GlyphShape Shape;

        /// <summary>Цвет круглой кнопки геймпада (A зелёная, B красная…); null — цвет стиля.</summary>
        public readonly Color? Tint;

        public InputGlyph(string label, Sprite icon, GlyphShape shape, Color? tint)
        {
            Label = label;
            Icon = icon;
            Shape = shape;
            Tint = tint;
        }
    }

    /// <summary>
    /// Кнопки действий под текущее устройство (<see cref="GameInput.UsingGamepad"/>): что показать на месте
    /// <c>{action:id}</c> в тексте подсказки. Пути кнопок — из привязок <see cref="GameInput"/> (переназначение подхватится само),
    /// подписи — <c>controls</c> в файле языка (<see cref="Strings.ControlLabel"/>), иначе имя из Input System.
    /// <para>Иконки: спрайт <c>Resources/UI/InputGlyphs/&lt;папка&gt;/&lt;кнопка&gt;</c> (папка — keyboard, mouse, xbox, ps5 — для семейства ps;
    /// кнопка — конец пути с <c>_</c> вместо <c>/</c>: <c>buttonSouth</c>, <c>dpad_up</c>, <c>leftButton</c>); спрайты режет
    /// Tools/UI/make_ui_sprites.py из атласа Tools/UI/input_glyphs_atlas.png (кроме LB/RB/LT/RT Xbox и всей папки ps5 — они нарисованы
    /// отдельно, из листа Tools/UI/input_glyphs_ps_sheet.png). Нет спрайта — интерфейс рисует подпись
    /// на пустой клавише или кнопке того же атласа (<see cref="BlankKey"/>, <see cref="BlankPad"/>).</para>
    /// </summary>
    public sealed class InputGlyphs
    {
        private const string IconFolder = "UI/InputGlyphs/";

        private readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();

        public InputGlyphs(GameInput input, Strings strings)
        {
            Input = input;
            Strings = strings;
        }

        public GameInput Input { get; }

        public Strings Strings { get; }

        public bool UsingGamepad => Input != null && Input.UsingGamepad;

        /// <summary>Кнопки действия для текущего устройства (у составных — несколько, у WASD — одна на клавишу).</summary>
        public List<InputGlyph> Resolve(string actionId) => Resolve(actionId, UsingGamepad);

        public List<InputGlyph> Resolve(string actionId, bool gamepad)
        {
            var result = new List<InputGlyph>();
            if (Input == null)
            {
                result.Add(new InputGlyph(actionId, null, GlyphShape.Key, null));
                return result;
            }

            var family = gamepad ? Input.GamepadFamily : null;
            // Предметы 1–4 на геймпаде — одна крестовина целиком, а не четыре её стрелки.
            if (gamepad && actionId == "items" && Dpad != null)
            {
                result.Add(new InputGlyph(Label("items", true), Dpad, GlyphShape.PadButton, null));
                return result;
            }

            // Одна кнопка у нескольких действий (поворот камеры правым стиком влево и вправо) — одна иконка.
            var seen = new HashSet<string>();
            foreach (var action in Input.ActionsFor(actionId))
                foreach (var path in Input.ControlPaths(action, gamepad))
                    if (seen.Add(path))
                        result.Add(Glyph(path, family));
            // У действия нет кнопки на этом устройстве (F1 — только клавиатура): показать кнопку другого устройства.
            if (result.Count == 0)
            {
                var other = gamepad ? null : Input.GamepadFamily;
                foreach (var action in Input.ActionsFor(actionId))
                    foreach (var path in Input.ControlPaths(action, !gamepad))
                        result.Add(Glyph(path, other));
            }

            if (result.Count == 0)
                result.Add(new InputGlyph(actionId, null, GlyphShape.Key, null));
            return result;
        }

        /// <summary>Пустая клавиша (9-slice) — под подпись кнопки, у которой нет своего спрайта.</summary>
        public Sprite BlankKey => Icon("blank/BlankKey");

        /// <summary>Пустая круглая кнопка геймпада — под подпись кнопки без своего спрайта.</summary>
        public Sprite BlankPad => Icon("blank/BlankGamepad");

        /// <summary>
        /// Крестовина геймпада целиком — в центре блока предметов 1–4 (HUD и инвентарь), пока играют с геймпада.
        /// Под семейство геймпада: у PlayStation своя (ps5/dpad), нет её — крестовина Xbox.
        /// </summary>
        public Sprite Dpad => (Input != null && Input.GamepadFamily == "ps" ? Icon(Folder("ps") + "/dpad") : null) ?? Icon("xbox/dpad");

        /// <summary>Папка спрайтов семейства: у PlayStation — ps5 (DualSense), у остальных — имя семейства.</summary>
        private static string Folder(string family) => family == "ps" ? "ps5" : family;

        /// <summary>Подпись действия одной строкой ("F", "Q / E", "LB / RB") — для мест без иконок.</summary>
        public string Label(string actionId) => Label(actionId, UsingGamepad);

        private string Label(string actionId, bool gamepad)
        {
            var glyphs = new List<InputGlyph>();
            var seen = new HashSet<string>();
            if (Input != null)
                foreach (var action in Input.ActionsFor(actionId))
                    foreach (var path in Input.ControlPaths(action, gamepad))
                        if (seen.Add(path))
                            glyphs.Add(Glyph(path, gamepad ? Input.GamepadFamily : null));
            if (glyphs.Count == 0)
                glyphs = Resolve(actionId, gamepad);
            var parts = new string[glyphs.Count];
            for (int i = 0; i < glyphs.Count; i++)
                parts[i] = glyphs[i].Label;
            return string.Join(" / ", parts);
        }

        /// <summary>Текст подсказки без иконок: кнопки — "[F]".</summary>
        public string Plain(string text) => PromptText.Plain(text, Label);

        private InputGlyph Glyph(string path, string family)
        {
            var label = Strings?.ControlLabel(path, family)
                        ?? InputControlPath.ToHumanReadableString(path, InputControlPath.HumanReadableStringOptions.OmitDevice);
            var device = path.StartsWith("<Keyboard>") ? "keyboard" : path.StartsWith("<Mouse>") ? "mouse" : Folder(family ?? "xbox");
            var control = path.Substring(path.IndexOf('/') + 1).Replace('/', '_');
            // Цифры 1–4 — пустая клавиша с цифрой: на спрайтах атласа ещё и символ верхнего регистра («1 !»).
            var icon = device == "keyboard" && control.Length == 1 && char.IsDigit(control[0]) ? null : Icon(device + "/" + control);

            if (device == "keyboard")
                return new InputGlyph(label, icon, GlyphShape.Key, null);
            if (device == "mouse")
                return new InputGlyph(label, icon, GlyphShape.Mouse, null);
            var tint = FaceTint(control, family);
            return new InputGlyph(label, icon, tint.HasValue || control.StartsWith("button") ? GlyphShape.FaceButton : GlyphShape.PadButton, tint);
        }

        private Sprite Icon(string name)
        {
            if (!icons.TryGetValue(name, out var sprite))
            {
                sprite = Resources.Load<Sprite>(IconFolder + name);
                icons[name] = sprite;
            }

            return sprite;
        }

        /// <summary>Цвета кнопок Xbox: A зелёная, B красная, X синяя, Y жёлтая; у PlayStation кнопки тёмные (символ — подпись).</summary>
        private static Color? FaceTint(string control, string family)
        {
            if (family == "ps")
                return null;
            switch (control)
            {
                case "buttonSouth": return new Color(0.36f, 0.72f, 0.28f);
                case "buttonEast": return new Color(0.86f, 0.27f, 0.25f);
                case "buttonWest": return new Color(0.22f, 0.5f, 0.9f);
                case "buttonNorth": return new Color(0.93f, 0.72f, 0.16f);
                default: return null;
            }
        }
    }
}
