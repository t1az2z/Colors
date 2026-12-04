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
    /// По кольцу у противоположного цвета, за колесом, медленно плывут мелкие искры его цвета. Кольцо рисует шейдер
    /// ColorsAction/UI/WheelRing (материал Resources/UI/WheelRing — толщина, разрыв, спад альфы, ореол), остальное строит код.
    /// </summary>
    public sealed partial class WeaponWheel
    {
        public const string RingMaterialPath = "UI/WheelRing";

        /// <summary>Скорость поворота кольца к новому выбору (1/с, экспоненциально).</summary>
        private const float RingTurnSpeed = 14f;

        /// <summary>Искр в секунду на кольце у противоположного цвета.</summary>
        private const float SparkRate = 28f;

        private const int SparkPool = 48;

        /// <summary>Общая непрозрачность кольца: пик у противоположного цвета — полный, фейд к концам — в материале.</summary>
        private const float RingOpacity = 1f;

        private RectTransform ringPivot;
        private RectTransform ringFront;
        private Image ring;
        private RectTransform sparkLayer;
        private float ringAngle;
        private float ringAlpha;
        private Color ringColor = Color.white;
        private int ringSelected = -1;
        private float sparkDebt;
        private float ringRadius = 414f;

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

        /// <summary>
        /// Живых искр и средний угол положения недавно появившихся (моложе 0.4 с — старые ещё догорают у прежнего
        /// выбора), градусы по часовой от верха (для автотестов).
        /// </summary>
        public int SparkCount(out float meanAngle)
        {
            var sum = Vector2.zero;
            var n = 0;
            foreach (var s in sparks)
            {
                if (!s.Image.enabled)
                    continue;
                n++;
                if (s.Age < 0.4f)
                    sum += s.Pos.normalized;
            }

            meanAngle = sum != Vector2.zero ? Mathf.Repeat(Mathf.Atan2(sum.x, sum.y) * Mathf.Rad2Deg, 360f) : -1f;
            return n;
        }

        private void BuildRing()
        {
            var material = Resources.Load<Material>(RingMaterialPath);
            if (ringPivot != null || wheel == null || material == null)
            {
                if (material == null)
                    Debug.LogWarning($"WeaponWheel: нет материала Resources/{RingMaterialPath}");
                return;
            }

            // Кольцо — под всем колесом (ореол уходит под рамку), ромбы — там же, где были, поверх секторов.
            ringPivot = UiFactory.Rect(wheel, "Ring", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            ringPivot.SetAsFirstSibling();
            var size = material.HasProperty("_Size") ? material.GetFloat("_Size") : 960f;
            ring = UiFactory.Image(ringPivot, "Glow", Color.white, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.one * size);
            ring.material = material;
            ring.raycastTarget = false;
            ringRadius = material.HasProperty("_Radius") ? material.GetFloat("_Radius") : 414f;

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

            // Искры — на кольце, за самим колесом (сразу над сиянием, под подложкой колеса).
            sparkLayer = UiFactory.Rect(wheel, "Sparks", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            sparkLayer.SetSiblingIndex(ringPivot.GetSiblingIndex() + 1);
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

        /// <summary>
        /// Искры цвета сектора <paramref name="from"/> (противоположного выбранному) на кольце напротив него — гуще у
        /// середины, медленно уплывают наружу и вдоль кольца; -1 — новые не появляются.
        /// </summary>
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
                    // Сумма двух случайных — гуще у середины противоположного сектора, реже к краям (±60°).
                    var spread = (Random.Range(-1f, 1f) + Random.Range(-1f, 1f)) * 0.5f * step;
                    var a = (from * step + spread) * Mathf.Deg2Rad;
                    var dir = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                    var side = new Vector2(dir.y, -dir.x);
                    s.Pos = dir * (ringRadius + Random.Range(-5f, 5f));
                    s.Vel = dir * Random.Range(12f, 38f) + side * Random.Range(-18f, 18f);
                    s.Age = 0f;
                    s.Life = Random.Range(0.9f, 1.7f);
                    s.Size = Random.Range(3f, 6.5f);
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
                s.Vel *= 1f - 0.6f * dt;
                var t = s.Age / s.Life;
                var rt = s.Image.rectTransform;
                rt.anchoredPosition = s.Pos;
                rt.sizeDelta = Vector2.one * (s.Size * (1f - 0.6f * t));
                var c = s.Image.color;
                c.a = Mathf.Min(1f, t * 5f) * (1f - t);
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
