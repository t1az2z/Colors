using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Полоса здоровья босса внизу экрана (GDD, раздел 11): имя, тонкая полоса выносливости (шкала стана) над здоровьем,
    /// «хвост» урона. Появляется, когда босс поднимается, гаснет после боя. Свой Canvas поверх мира, ниже меню;
    /// спрайты — те же, что у полос над врагами (<see cref="UiAtlas"/>), растянуты по 9-slice. Заливки — по ширине,
    /// чтобы скруглённые края не растягивались.
    /// </summary>
    public sealed class BossBar : MonoBehaviour
    {
        private const float Width = 1100f;
        private const float HealthHeight = 46f;
        private const float PoiseHeight = 22f;
        private const float Bottom = 64f;

        // Внутренняя область рамок (замер пикселей атласа, как в EnemyBars): отступы заливки от краёв рамки.
        private static readonly Vector4 HealthInset = new Vector4(16f, 9f, 16f, 9f);
        private static readonly Vector4 PoiseInset = new Vector4(15f, 6f, 15f, 6f);

        private static readonly Color HealthColor = new Color(0.86f, 0.2f, 0.22f, 1f);
        private static readonly Color LagColor = new Color(1f, 0.86f, 0.7f, 1f);
        private static readonly Color PoiseColor = new Color(1f, 0.98f, 0.95f, 1f);
        private static readonly Color StunColor = new Color(1f, 0.9f, 0.55f, 1f);

        private CanvasGroup group;
        private RectTransform healthFill;
        private RectTransform healthLag;
        private RectTransform poiseFill;
        private Image poiseImage;
        private TMPro.TMP_Text title;
        private float healthInner;
        private float poiseInner;

        private bool visible;
        private float health = 1f;
        private float healthShown = 1f;
        private float poise;
        private float poiseShown;
        private bool stunned;

        /// <summary>Полоса видна (для автотестов).</summary>
        public bool Visible => visible;

        /// <summary>Показанная доля здоровья (для автотестов).</summary>
        public float HealthShown => health;

        public static BossBar Create(string name)
        {
            var atlas = UiAtlas.Instance;
            var go = new GameObject("BossBar", typeof(RectTransform));
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            var bar = go.AddComponent<BossBar>();
            bar.group = go.AddComponent<CanvasGroup>();
            bar.group.alpha = 0f;
            bar.group.interactable = false;
            bar.group.blocksRaycasts = false;

            var root = UiFactory.Rect(go.transform, "Root", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, Bottom),
                new Vector2(Width, HealthHeight + PoiseHeight + 40f));

            // Здоровье — внизу, над ним тонкая шкала стана, над ней имя.
            var healthFrame = Frame(root, "Health", atlas != null ? atlas.EnemyHealthFrame : null, new Vector2(0f, 0f), new Vector2(Width, HealthHeight));
            bar.healthInner = Width - HealthInset.x - HealthInset.z;
            bar.healthLag = Fill(healthFrame, "Lag", atlas != null ? atlas.EnemyPoiseFill : null, LagColor, HealthInset, HealthHeight);
            bar.healthFill = Fill(healthFrame, "Fill", atlas != null ? atlas.EnemyHealthFill : null, atlas != null ? Color.white : HealthColor,
                HealthInset, HealthHeight);

            var poiseWidth = Width * 0.8f;
            var poiseFrame = Frame(root, "Poise", atlas != null ? atlas.EnemyPoiseFrame : null, new Vector2((Width - poiseWidth) * 0.5f, HealthHeight - 4f),
                new Vector2(poiseWidth, PoiseHeight));
            bar.poiseInner = poiseWidth - PoiseInset.x - PoiseInset.z;
            bar.poiseFill = Fill(poiseFrame, "Fill", atlas != null ? atlas.EnemyPoiseFill : null, PoiseColor, PoiseInset, PoiseHeight);
            bar.poiseImage = bar.poiseFill.GetComponent<Image>();

            bar.title = UiFactory.Text(root, "Name", name ?? string.Empty, 30, TextAnchor.LowerLeft, UiFactory.TextColor);
            var t = bar.title.rectTransform;
            t.anchorMin = t.anchorMax = new Vector2(0f, 0f);
            t.pivot = new Vector2(0f, 0f);
            t.anchoredPosition = new Vector2(10f, HealthHeight + PoiseHeight + 2f);
            t.sizeDelta = new Vector2(Width * 0.6f, 40f);
            UiFactory.Outline(bar.title);
            go.SetActive(true);
            return bar;
        }

        private static RectTransform Frame(RectTransform parent, string name, Sprite sprite, Vector2 position, Vector2 size)
        {
            var image = UiFactory.Image(parent, name, sprite != null ? Color.white : new Color(0.2f, 0.15f, 0.25f, 0.85f),
                new Vector2(0f, 0f), new Vector2(0f, 0f), position, size);
            image.sprite = sprite;
            image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = false;
            return image.rectTransform;
        }

        private static RectTransform Fill(RectTransform frame, string name, Sprite sprite, Color color, Vector4 inset, float height)
        {
            var image = UiFactory.Image(frame, name, color, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(inset.x, inset.y),
                new Vector2(0f, height - inset.y - inset.w));
            image.sprite = sprite;
            image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            image.raycastTarget = false;
            return image.rectTransform;
        }

        public void SetName(string name)
        {
            if (title != null)
                title.text = name ?? string.Empty;
        }

        /// <summary>Показать или спрятать (плавно).</summary>
        public void Show(bool on)
        {
            if (on && !visible)
            {
                // Новый бой — полоса заполняется с нуля, как в соулслайках.
                healthShown = health;
            }

            visible = on;
        }

        /// <param name="healthFraction">Здоровье на весь бой 0..1.</param>
        /// <param name="poiseFraction">Шкала стана 0..1 (в стане — сколько стана осталось).</param>
        public void Set(float healthFraction, float poiseFraction, bool isStunned)
        {
            health = Mathf.Clamp01(healthFraction);
            poise = Mathf.Clamp01(poiseFraction);
            stunned = isStunned;
        }

        private void LateUpdate()
        {
            var dt = Time.unscaledDeltaTime;
            var fade = HudFade.Alpha;
            group.alpha = Mathf.MoveTowards(group.alpha, visible ? fade : 0f, dt * 2.5f);
            healthShown = health > healthShown ? health : Mathf.MoveTowards(healthShown, health, dt * 0.35f);
            poiseShown = stunned ? poise : Mathf.MoveTowards(poiseShown, poise, dt * (poise > poiseShown ? 4f : 1.5f));
            SetWidth(healthFill, healthInner, health);
            SetWidth(healthLag, healthInner, healthShown);
            SetWidth(poiseFill, poiseInner, poiseShown);
            poiseImage.color = stunned ? StunColor : PoiseColor;
        }

        private static void SetWidth(RectTransform fill, float full, float fraction)
        {
            var w = full * Mathf.Clamp01(fraction);
            fill.sizeDelta = new Vector2(w, fill.sizeDelta.y);
            fill.gameObject.SetActive(w > 0.5f);
        }
    }
}
