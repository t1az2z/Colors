using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Внешнее кольцо колеса оружия (концепт Tools/UI/ref_wheel_ring_concept.png): светящаяся подкова цвета оружия
    /// (выбранного сектора, без выбора — оружия в руках) поворачивается вслед за выбором и встаёт самой толстой
    /// непрозрачной частью напротив выбранного сектора — к цвету, по которому оружие бьёт сильнее всего. Ромбы рамки
    /// (верхний и нижний) сидят на кольце друг напротив друга: один у противоположного цвета, другой у выбранного.
    /// От противоположного сектора летят искры его цвета. Спрайт кольца — Art/UI/Wheel/WheelRing
    /// (Tools/UI/make_ui_sprites.py, wheel_ring), остальное строит код.
    /// </summary>
    public sealed partial class WeaponWheel
    {
        [Tooltip("Спрайт внешнего кольца (Art/UI/Wheel/WheelRing), белый — красится в цвет оружия.")]
        [SerializeField] private Sprite ringSprite;

        /// <summary>Скорость поворота кольца к новому выбору (1/с, экспоненциально).</summary>
        private const float RingTurnSpeed = 14f;

        /// <summary>Искр в секунду от противоположного сектора.</summary>
        private const float SparkRate = 45f;

        private const int SparkPool = 48;

        /// <summary>Общая непрозрачность кольца (пользователь: на 30% прозрачнее спрайта).</summary>
        private const float RingOpacity = 0.7f;

        private RectTransform ringPivot;
        private RectTransform ringFront;
        private Image ring;
        private RectTransform sparkLayer;
        private float ringAngle;
        private float ringAlpha;
        private Color ringColor = Color.white;
        private int ringSelected = -1;
        private float sparkDebt;

        private readonly List<Spark> sparks = new List<Spark>();

        private sealed class Spark
        {
            public Image Image;
            public Vector2 Pos;
            public Vector2 Vel;
            public float Age;
            public float Life;
            public float Size;
        }

        /// <summary>Поворот кольца, градусы по часовой от верха (куда смотрит толстая часть) — для автотестов.</summary>
        public float RingFacing => Mathf.Repeat(-ringAngle, 360f);

        /// <summary>Цвет кольца сейчас (для автотестов).</summary>
        public Color RingColor => ring != null ? ring.color : Color.clear;

        /// <summary>Видно ли кольцо (есть оружие или выбор).</summary>
        public bool RingVisible => ring != null && ring.enabled && ringAlpha > 0.5f;

        /// <summary>Живых искр и средний угол их положения, градусы по часовой от верха (для автотестов).</summary>
        public int SparkCount(out float meanAngle)
        {
            var sum = Vector2.zero;
            var n = 0;
            foreach (var s in sparks)
            {
                if (!s.Image.enabled)
                    continue;
                sum += s.Pos.normalized;
                n++;
            }

            meanAngle = n > 0 ? Mathf.Repeat(Mathf.Atan2(sum.x, sum.y) * Mathf.Rad2Deg, 360f) : -1f;
            return n;
        }

        private void BuildRing()
        {
            if (ringPivot != null || wheel == null || ringSprite == null)
                return;

            // Кольцо — под всем колесом (ореол уходит под рамку), ромбы — там же, где были, поверх секторов.
            ringPivot = UiFactory.Rect(wheel, "Ring", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            ringPivot.SetAsFirstSibling();
            ring = UiFactory.Image(ringPivot, "Glow", Color.white, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, ringSprite.rect.size);
            ring.sprite = ringSprite;
            ring.raycastTarget = false;

            var top = wheel.Find("DiamondTop");
            var bottom = wheel.Find("DiamondBottom");
            ringFront = UiFactory.Rect(wheel, "RingDiamonds", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            if (top != null)
            {
                ringFront.SetSiblingIndex(top.GetSiblingIndex());
                top.SetParent(ringFront, false);
            }

            if (bottom != null)
                bottom.SetParent(ringFront, false);

            // Искры — поверх секторов, под серединой колеса.
            sparkLayer = UiFactory.Rect(wheel, "Sparks", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var hubRect = hub != null ? hub.rectTransform : null;
            if (hubRect != null && hubRect.parent == wheel)
                sparkLayer.SetSiblingIndex(hubRect.GetSiblingIndex());
            for (int i = 0; i < SparkPool; i++)
            {
                var img = UiFactory.Image(sparkLayer, "Spark" + i, Color.white, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.one * 8f);
                img.sprite = UiSprites.Diamond;
                img.raycastTarget = false;
                img.enabled = false;
                sparks.Add(new Spark { Image = img });
            }
        }

        /// <summary>Сектор, к которому привязано кольцо: под курсором, без выбора — цвета оружия в руках; -1 — нет.</summary>
        private int RingSector()
        {
            if (hovered >= 0 && hovered < sectors.Count)
                return hovered;
            var active = ActiveWeapon;
            if (active == null)
                return -1;
            for (int i = 0; i < sectors.Count; i++)
                if (string.Equals(sectors[i].Color, active.Config.Color, System.StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        /// <param name="snap">Сразу встать на место (открытие колеса), без поворота.</param>
        private void UpdateRing(bool snap)
        {
            if (ringPivot == null || sectors.Count == 0)
                return;
            var dt = Time.unscaledDeltaTime;
            var sel = RingSector();
            var step = 360f / sectors.Count;
            if (sel >= 0)
            {
                ringSelected = sel;
                // Толстая часть спрайта — сверху; поворот UI против часовой, сектора идут по часовой.
                var target = -(sel * step + 180f);
                var k = snap ? 1f : 1f - Mathf.Exp(-RingTurnSpeed * dt);
                ringAngle = Mathf.LerpAngle(ringAngle, target, k);
                var c = Color.Lerp(palette.Get(sectors[sel].Color), Color.white, 0.2f);
                ringColor = snap ? c : Color.Lerp(ringColor, c, k);
            }

            ringAlpha = snap ? (sel >= 0 ? 1f : 0f) : Mathf.MoveTowards(ringAlpha, sel >= 0 ? 1f : 0f, dt * 6f);
            var rot = Quaternion.Euler(0f, 0f, ringAngle);
            ringPivot.localRotation = rot;
            ringFront.localRotation = rot;
            var col = ringColor;
            col.a = ringAlpha * RingOpacity;
            ring.color = col;
            ring.enabled = ringAlpha > 0.01f;

            UpdateSparks(sel >= 0 ? (sel + sectors.Count / 2) % sectors.Count : -1, dt, snap);
        }

        /// <summary>Искры от сектора <paramref name="from"/> (противоположного выбранному) наружу; -1 — новые не появляются.</summary>
        private void UpdateSparks(int from, float dt, bool reset)
        {
            if (reset)
            {
                foreach (var s in sparks)
                    s.Image.enabled = false;
                sparkDebt = 0f;
            }

            if (from >= 0)
            {
                var step = 360f / sectors.Count;
                var color = Color.Lerp(palette.Get(sectors[from].Color), Color.white, 0.45f);
                sparkDebt += SparkRate * dt;
                while (sparkDebt >= 1f)
                {
                    sparkDebt -= 1f;
                    var s = FreeSpark();
                    if (s == null)
                        break;
                    var a = (from * step + Random.Range(-step * 0.38f, step * 0.38f)) * Mathf.Deg2Rad;
                    var dir = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                    var side = new Vector2(dir.y, -dir.x);
                    s.Pos = dir * Random.Range(SectorInner + 20f, SectorOuter - 10f);
                    s.Vel = dir * Random.Range(110f, 260f) + side * Random.Range(-45f, 45f);
                    s.Age = 0f;
                    s.Life = Random.Range(0.45f, 0.9f);
                    s.Size = Random.Range(6f, 13f);
                    s.Image.color = color;
                    s.Image.enabled = true;
                }
            }

            foreach (var s in sparks)
            {
                if (!s.Image.enabled)
                    continue;
                s.Age += dt;
                if (s.Age >= s.Life)
                {
                    s.Image.enabled = false;
                    continue;
                }

                s.Pos += s.Vel * dt;
                s.Vel *= 1f - 1.2f * dt;
                var t = s.Age / s.Life;
                var rt = s.Image.rectTransform;
                rt.anchoredPosition = s.Pos;
                rt.sizeDelta = Vector2.one * (s.Size * (1f - 0.6f * t));
                var c = s.Image.color;
                c.a = Mathf.Min(1f, t * 8f) * (1f - t);
                s.Image.color = c;
            }
        }

        private Spark FreeSpark()
        {
            foreach (var s in sparks)
                if (!s.Image.enabled)
                    return s;
            return null;
        }
    }
}
