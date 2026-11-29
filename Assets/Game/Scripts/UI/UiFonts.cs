using TMPro;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Шрифт интерфейса TextMeshPro: Rubik со статичным SDF-атласом и фолбэками (значки кнопок, динамический Rubik)
    /// и пресеты материала. Ассеты — Resources/Fonts, собирает меню ColorsAction → UI → Rebuild Fonts
    /// (Editor/FontAssetBuilder).
    /// </summary>
    public static class UiFonts
    {
        public const string Folder = "Fonts";
        public const string MainName = "Rubik SDF";

        private static TMP_FontAsset main;
        private static Material outline;
        private static Material shadow;

        public static TMP_FontAsset Main => main != null ? main : main = Resources.Load<TMP_FontAsset>(Folder + "/" + MainName) ?? TMP_Settings.defaultFontAsset;

        /// <summary>Тёмная обводка (вместо uGUI Outline).</summary>
        public static Material Outline => outline != null ? outline : outline = Resources.Load<Material>(Folder + "/" + MainName + " - Outline");

        /// <summary>Мягкая тень снизу справа (вместо uGUI Shadow).</summary>
        public static Material Shadow => shadow != null ? shadow : shadow = Resources.Load<Material>(Folder + "/" + MainName + " - Shadow");

        public static TextAlignmentOptions Align(TextAnchor anchor)
        {
            switch (anchor)
            {
                case TextAnchor.UpperLeft: return TextAlignmentOptions.TopLeft;
                case TextAnchor.UpperCenter: return TextAlignmentOptions.Top;
                case TextAnchor.UpperRight: return TextAlignmentOptions.TopRight;
                case TextAnchor.MiddleLeft: return TextAlignmentOptions.Left;
                case TextAnchor.MiddleRight: return TextAlignmentOptions.Right;
                case TextAnchor.LowerLeft: return TextAlignmentOptions.BottomLeft;
                case TextAnchor.LowerCenter: return TextAlignmentOptions.Bottom;
                case TextAnchor.LowerRight: return TextAlignmentOptions.BottomRight;
                default: return TextAlignmentOptions.Center;
            }
        }

        /// <summary>Обратно к якорю uGUI (раскладка рядов <see cref="PromptLine"/>).</summary>
        public static TextAnchor Anchor(TextAlignmentOptions align)
        {
            var h = (int)align & 0xFF;
            var v = (int)align & 0xFF00;
            var col = (h & (int)HorizontalAlignmentOptions.Right) != 0 ? 2 : (h & (int)HorizontalAlignmentOptions.Left) != 0 ? 0 : 1;
            var row = (v & (int)VerticalAlignmentOptions.Top) != 0 ? 0 : (v & (int)VerticalAlignmentOptions.Bottom) != 0 ? 2 : 1;
            return (TextAnchor)(row * 3 + col);
        }
    }
}
