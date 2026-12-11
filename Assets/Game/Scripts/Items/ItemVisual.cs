using ColorsAction.Configs;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Модель предмета (меч, щит). Цвет берётся из палитры по id цвета предмета и красит
    /// "цветные" материалы (по индексам), остальные (рукоять, обод) не трогает.
    /// </summary>
    public sealed class ItemVisual : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [SerializeField] private Renderer[] renderers;
        [SerializeField] private int[] coloredMaterialIndices = { 0 };

        private MaterialPropertyBlock block;

        /// <summary>Индексы «цветных» материалов (у меча — клинок): их подмеши светятся при заряде (<see cref="WeaponGlow.ForBlade"/>).</summary>
        public int[] ColoredMaterialIndices => coloredMaterialIndices;
        private Color color = Color.white;
        private float emission;
        private float blink;
        private float blinkGlow;
        private bool colored;

        /// <summary>Свой свет клинка (<see cref="SetGlow"/>), иначе свет = цвет × emission.</summary>
        private Color? glowColor;

        private float pulse;
        private float pulseFall;

        /// <summary>Вспышка свечения сейчас: доля добавки к свету (для автотестов).</summary>
        public float Pulse => pulse;

        /// <summary>Свет цветной части без вспышки (HDR; для автотестов).</summary>
        public Color GlowColor => glowColor ?? color * emission;

        /// <summary>У цветных материалов включён _EMISSION — свет действительно виден (для автотестов).</summary>
        public bool EmissionVisible
        {
            get
            {
                foreach (var r in Renderers())
                {
                    if (r == null)
                        continue;
                    var materials = r.sharedMaterials;
                    foreach (var index in coloredMaterialIndices)
                        if (index >= 0 && index < materials.Length && (materials[index] == null || !materials[index].IsKeywordEnabled("_EMISSION")))
                            return false;
                }

                return true;
            }
        }

        public void SetColor(Color color, float emission = 0f)
        {
            this.color = color;
            this.emission = emission;
            glowColor = null;
            colored = true;
            Apply();
        }

        /// <summary>
        /// Светящийся клинок как у снарядов босса (<see cref="ItemGlowConfig"/>): основа — <paramref name="tint"/> ×
        /// Base, свет — чистый тон tint × Emission.
        /// </summary>
        public void SetGlow(Color tint, ItemGlowConfig glow)
        {
            var dim = tint * glow.Base;
            dim.a = 1f;
            Color.RGBToHSV(tint, out var h, out _, out _);
            color = dim;
            glowColor = Color.HSVToRGB(h, 1f, 1f) * glow.Emission;
            colored = true;
            // Свет блоком свойств виден, только если у материала включён _EMISSION: у общего WeaponColored он выключен,
            // и новая модель (после смены оружия) иначе не светилась.
            foreach (var r in Renderers())
                GlowMaterials.EnsureEmission(r);
            Apply();
        }

        /// <summary>Вспышка свечения: свет × (1 + <paramref name="amount"/>), гаснет за <paramref name="fade"/> с.</summary>
        public void Flash(float amount, float fade)
        {
            if (amount <= 0f)
                return;
            pulse = Mathf.Max(pulse, amount);
            pulseFall = pulse / Mathf.Max(0.02f, fade);
            Apply();
        }

        private void Update()
        {
            if (pulse <= 0f)
                return;
            pulse = Mathf.Max(0f, pulse - pulseFall * Time.deltaTime);
            Apply();
        }

        /// <summary>
        /// Белая вспышка поверх цвета (неуязвимость игрока): все материалы тянутся к белому на <paramref name="amount"/>
        /// и светятся белым с яркостью amount × <paramref name="glow"/>. 0 — обычный вид.
        /// </summary>
        public void SetBlink(float amount, float glow)
        {
            if (Mathf.Approximately(amount, blink) && Mathf.Approximately(glow, blinkGlow))
                return;
            if (amount > 0f && blink <= 0f)
                foreach (var r in Renderers())
                    GlowMaterials.EnsureEmission(r);
            blink = amount;
            blinkGlow = glow;
            Apply();
        }

        private static Color OwnEmission(Material material) =>
            material != null && material.IsKeywordEnabled("_EMISSION") && material.HasProperty(EmissionColorId)
                ? material.GetColor(EmissionColorId)
                : Color.black;

        private Renderer[] Renderers()
        {
            if (renderers == null || renderers.Length == 0)
                renderers = GetComponentsInChildren<Renderer>();
            return renderers;
        }

        private void Apply()
        {
            block ??= new MaterialPropertyBlock();
            var flash = Color.white * (blink * blinkGlow);
            foreach (var r in Renderers())
            {
                if (r == null)
                    continue;
                var materials = r.sharedMaterials;
                for (int index = 0; index < materials.Length; index++)
                {
                    var tinted = colored && System.Array.IndexOf(coloredMaterialIndices, index) >= 0;
                    if (!tinted && blink <= 0f && !r.HasPropertyBlock())
                        continue;
                    var material = materials[index];
                    var baseColor = tinted ? color
                        : material != null && material.HasProperty(BaseColorId) ? material.GetColor(BaseColorId) : Color.white;
                    // Нетонированные материалы сохраняют своё свечение (если оно включено в материале).
                    var glow = !tinted ? OwnEmission(material)
                        : glowColor.HasValue ? glowColor.Value * (1f + pulse)
                        : color * (emission * (1f + pulse));
                    r.GetPropertyBlock(block, index);
                    block.SetColor(BaseColorId, Color.Lerp(baseColor, Color.white, blink));
                    block.SetColor(EmissionColorId, glow + flash);
                    r.SetPropertyBlock(block, index);
                }
            }
        }

        /// <summary>Для предмета в руках колайдеры не нужны.</summary>
        public void StripColliders()
        {
            foreach (var c in GetComponentsInChildren<Collider>())
                Destroy(c);
        }
    }
}
