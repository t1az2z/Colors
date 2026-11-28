using ColorsAction.UI;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Ячейка апгрейда в меню костра: фон по состоянию, название, цена значками (строка подсказки), рамка курсора.
    /// Доступная к покупке — пульсирует золотой рамкой и цена зелёная; скрытая (дальше следующей ступени) не видна.
    /// </summary>
    public sealed class BonfireCell : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
    {
        [SerializeField] private int tier = 1;
        [SerializeField] private UnityEngine.UI.Image background;
        [SerializeField] private UnityEngine.UI.Text label;
        [SerializeField] private UnityEngine.UI.Text state;
        [SerializeField] private UnityEngine.UI.Outline cursor;

        [Header("Карточка из атласа (пусто — фон просто красится цветом)")]
        [SerializeField] private Sprite cardSprite;
        [SerializeField] private Sprite selectedSprite;
        [SerializeField] private Sprite lockedSprite;
        [Tooltip("Плашка цены/состояния (прячется, когда текста нет).")]
        [SerializeField] private GameObject statePlate;

        [Header("Подсветка доступного апгрейда")]
        [SerializeField] private Color glowColor = new Color(1f, 0.78f, 0.32f, 1f);
        [SerializeField] private float glowPeriod = 1.1f;
        [SerializeField] private Color affordableText = new Color(0.62f, 1f, 0.6f, 1f);
        [SerializeField] private Color shortText = new Color(1f, 0.6f, 0.55f, 1f);

        private BonfireView owner;
        private PromptLine stateLine;
        private UnityEngine.UI.Image glow;
        private bool available;
        private bool selectedNow;

        public int Tier => tier;
        public UpgradeCell Cell { get; private set; }

        public void Setup(int tierNumber, UnityEngine.UI.Image bg, UnityEngine.UI.Text labelText, UnityEngine.UI.Text stateText, UnityEngine.UI.Outline frame)
        {
            tier = tierNumber;
            background = bg;
            label = labelText;
            state = stateText;
            cursor = frame;
        }

        public void Init(BonfireView view, UpgradeCell cell, InputGlyphs glyphs = null)
        {
            owner = view;
            Cell = cell;
            // Цена — со значками опыта и ресурса ({icon:xp}), поэтому строка подсказки вместо обычного Text.
            if (state != null && glyphs != null)
                stateLine = PromptLine.Replace(state, glyphs);
        }

        /// <summary>
        /// Состояние карточки. <paramref name="revealed"/> = false — ступень ещё не открыта (не изучена предыдущая): карточки нет.
        /// <paramref name="canBuy"/> — хватает опыта и ресурса: карточка пульсирует, цена зелёная;
        /// <paramref name="tooExpensive"/> — цена красноватая.
        /// </summary>
        public void Show(string title, string stateText, Color color, bool bright, bool selected, bool locked = false,
            bool revealed = true, bool canBuy = false, bool tooExpensive = false)
        {
            gameObject.SetActive(revealed);
            available = canBuy;
            selectedNow = selected;
            if (cardSprite != null)
            {
                // Выбранная — карточка в золотой рамке, закрытая — тёмная; цвет только слегка тонирует.
                background.sprite = selected && selectedSprite != null ? selectedSprite : locked && lockedSprite != null ? lockedSprite : cardSprite;
            }

            background.color = color;
            label.text = title;
            label.color = bright ? UiFactory.TextColor : UiFactory.MutedText;
            if (stateLine != null)
            {
                stateLine.SetText(stateText);
                stateLine.SetTextColor(canBuy ? affordableText : tooExpensive ? shortText : state.color);
            }
            else
            {
                state.text = stateText;
            }

            if (statePlate != null)
                statePlate.SetActive(!string.IsNullOrEmpty(stateText));
            if (cursor != null)
                cursor.enabled = selected;
        }

        private void Update()
        {
            if (!available)
            {
                if (glow != null)
                    glow.enabled = false;
                return;
            }

            if (glow == null)
                glow = CreateGlow();
            // Золотая рамка мерцает; на выбранной карточке рамка уже есть — мерцание слабее.
            var wave = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f / Mathf.Max(0.1f, glowPeriod));
            var c = glowColor;
            c.a = selectedNow ? 0.15f + 0.25f * wave : 0.35f + 0.6f * wave;
            glow.enabled = true;
            glow.color = c;
        }

        /// <summary>Свечение — копия карточки в золотой рамке поверх фона (под текстом).</summary>
        private UnityEngine.UI.Image CreateGlow()
        {
            var go = new GameObject("Glow", typeof(RectTransform));
            go.transform.SetParent(background.transform, false);
            go.transform.SetSiblingIndex(0);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            var image = go.AddComponent<UnityEngine.UI.Image>();
            image.raycastTarget = false;
            var sprite = selectedSprite != null ? selectedSprite : background.sprite;
            if (sprite != null)
            {
                image.sprite = sprite;
                image.type = background.type;
                image.pixelsPerUnitMultiplier = background.pixelsPerUnitMultiplier;
            }
            else
            {
                // Карточка без атласа — просто светлая подложка.
                rect.offsetMin = new Vector2(-6, -6);
                rect.offsetMax = new Vector2(6, 6);
            }

            return image;
        }

        public void OnPointerEnter(PointerEventData eventData) => owner?.OnHover(Cell);

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
                owner?.OnClick(Cell);
        }
    }
}
