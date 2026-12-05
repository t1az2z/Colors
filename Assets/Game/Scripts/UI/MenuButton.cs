using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Кнопка главного меню или строка настроек: плашка из атласа (обычная/выбранная), подпись, у строки настроек —
    /// значение со стрелками ‹ › и полоса громкости. Мышь: наведение выбирает, щелчок нажимает, стрелки листают значение,
    /// по полосе — щелчок ставит громкость, перетаскивание двигает (<see cref="MenuSlider"/>).
    /// Раскладку строит <see cref="MainMenuView.Build"/>.
    /// </summary>
    public sealed class MenuButton : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
    {
        [SerializeField] private Image background;
        [SerializeField] private TMP_Text label;
        [SerializeField] private TMP_Text value;
        [SerializeField] private GameObject valuePlate;
        [SerializeField] private GameObject bar;
        [SerializeField] private Image fill;
        [SerializeField] private GameObject selectionMarks;
        [SerializeField] private MenuArrow left;
        [SerializeField] private MenuArrow right;

        [Header("Вид (пусто — плашка просто красится цветом)")]
        [SerializeField] private Sprite normalSprite;
        [SerializeField] private Sprite selectedSprite;
        [SerializeField] private Color normalColor = new Color(0.78f, 0.74f, 0.84f, 0.92f);
        [SerializeField] private Color selectedColor = Color.white;
        [SerializeField] private Color labelColor = new Color(0.9f, 0.84f, 0.88f, 1f);
        [SerializeField] private Color selectedLabelColor = new Color(1f, 0.72f, 0.38f, 1f);
        [Tooltip("Масштаб выбранной кнопки.")]
        [SerializeField] private float selectedScale = 1.05f;

        private MainMenuView owner;
        private int index;
        private float scale = 1f;
        private bool selected;
        private Color valueColor;
        private bool valueColorSet;

        /// <summary>Цвет неактивной строки: серее и прозрачнее.</summary>
        private static Color Dimmed(Color c)
        {
            var grey = (c.r + c.g + c.b) / 3f;
            return new Color(Mathf.Lerp(c.r, grey, 0.7f), Mathf.Lerp(c.g, grey, 0.7f), Mathf.Lerp(c.b, grey, 0.7f), c.a * 0.4f);
        }

        public void Setup(Image bg, TMP_Text labelText, TMP_Text valueText, GameObject plate, GameObject barRoot, Image barFill,
            GameObject marks, MenuArrow leftArrow, MenuArrow rightArrow, Sprite normal, Sprite chosen, float chosenScale)
        {
            background = bg;
            label = labelText;
            value = valueText;
            valuePlate = plate;
            bar = barRoot;
            fill = barFill;
            selectionMarks = marks;
            left = leftArrow;
            right = rightArrow;
            normalSprite = normal;
            selectedSprite = chosen;
            selectedScale = chosenScale;
        }

        /// <summary>Цвета плашки и подписи: обычные и у выбранной кнопки.</summary>
        public void SetColors(Color normal, Color chosen, Color text, Color chosenText)
        {
            normalColor = normal;
            selectedColor = chosen;
            labelColor = text;
            selectedLabelColor = chosenText;
        }

        public void Init(MainMenuView view, int itemIndex)
        {
            owner = view;
            index = itemIndex;
            left?.Init(view, itemIndex, -1);
            right?.Init(view, itemIndex, 1);
            // Правая часть строки настроек — по раскладке MainMenuView (и у префаба, собранного раньше);
            // полоса громкости кликается и тащится мышью.
            if (valuePlate != null)
                MainMenuView.LayoutValue(bar != null ? (RectTransform)bar.transform : null, fill != null ? fill.rectTransform : null,
                    (RectTransform)valuePlate.transform, left != null ? (RectTransform)left.transform : null,
                    right != null ? (RectTransform)right.transform : null);
            if (bar != null)
                MenuSlider.Attach(bar, fill != null ? fill.rectTransform : null, view, itemIndex);
        }

        /// <param name="valueText">null — у строки нет значения (кнопка, «Назад»).</param>
        /// <param name="fillAmount">Меньше 0 — без полосы.</param>
        /// <param name="disabled">Строка неактивна: подпись и значение приглушены, стрелок нет.</param>
        public void Show(string title, string valueText, float fillAmount, bool isSelected, bool disabled = false)
        {
            selected = isSelected;
            if (background != null)
            {
                if (normalSprite != null)
                    background.sprite = isSelected && selectedSprite != null ? selectedSprite : normalSprite;
                background.color = isSelected ? selectedColor : normalColor;
            }

            label.text = title;
            var labelTint = isSelected ? selectedLabelColor : labelColor;
            label.color = disabled ? Dimmed(labelTint) : labelTint;
            if (value != null)
            {
                value.text = valueText ?? string.Empty;
                if (!valueColorSet)
                {
                    valueColor = value.color;
                    valueColorSet = true;
                }

                value.color = disabled ? Dimmed(valueColor) : valueColor;
            }

            if (left != null && left.gameObject.activeSelf == disabled)
                left.gameObject.SetActive(!disabled);
            if (right != null && right.gameObject.activeSelf == disabled)
                right.gameObject.SetActive(!disabled);
            if (valuePlate != null)
                valuePlate.SetActive(valueText != null);
            if (bar != null)
                bar.SetActive(fillAmount >= 0f);
            if (fill != null)
                fill.fillAmount = Mathf.Clamp01(fillAmount);
            if (selectionMarks != null)
                selectionMarks.SetActive(isSelected);
        }

        private void Update()
        {
            var target = selected ? selectedScale : 1f;
            scale = Mathf.Lerp(scale, target, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
            transform.localScale = Vector3.one * scale;
        }

        public void OnPointerEnter(PointerEventData eventData) => owner?.OnHover(index);

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
                owner?.OnClick(index);
        }
    }
}
