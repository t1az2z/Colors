using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Вид точки подсказки на полу (префаб Resources/Level/HintMarker, собирает Editor/HintMarkerPrefabBuilder):
    /// островок травы и над ним белый огонёк — ядро, ореол, искорки и свет. Огонёк покачивается и дышит; когда игрок
    /// рядом (<see cref="SetNear"/>), горит ярче. <see cref="Extinguish"/> — подсказка выполнена: огонёк гаснет, трава остаётся.
    /// </summary>
    public sealed class HintWisp : MonoBehaviour
    {
        public const string Resource = "Level/HintMarker";

        [SerializeField] private Transform wisp;
        [SerializeField] private Transform halo;
        [SerializeField] private ParticleSystem motes;
        [SerializeField] private Light glow;
        [SerializeField] private float bobHeight = 0.06f;
        [SerializeField] private float bobSpeed = 1.6f;
        [SerializeField] private float lightIntensity = 0.9f;
        [Tooltip("Во сколько раз ярче свет и крупнее ореол, когда игрок у подсказки.")]
        [SerializeField] private float nearBoost = 0.6f;

        private Vector3 wispBase;
        private float near;
        private float life = 1f;
        private bool extinguished;
        private float phase;

        /// <summary>Огонёк погас полностью.</summary>
        public bool Out => extinguished && life <= 0f;

        private void Awake()
        {
            if (wisp != null)
                wispBase = wisp.localPosition;
            // Соседние подсказки дышат не в такт.
            phase = Random.value * 10f;
        }

        /// <summary>0 — игрок далеко, 1 — у подсказки.</summary>
        public void SetNear(float value) => near = Mathf.Clamp01(value);

        public void Extinguish()
        {
            if (extinguished)
                return;
            extinguished = true;
            if (motes != null)
                motes.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        private void Update()
        {
            if (extinguished)
                life = Mathf.MoveTowards(life, 0f, Time.deltaTime * 1.5f);
            var t = Time.time + phase;
            var breath = 0.5f + 0.5f * Mathf.Sin(t * 2.4f);
            if (wisp != null)
            {
                wisp.localPosition = wispBase + Vector3.up * (Mathf.Sin(t * bobSpeed) * bobHeight);
                wisp.localScale = Vector3.one * (life * (1f + 0.08f * breath));
            }

            if (halo != null)
                halo.localScale = Vector3.one * (1f + near * nearBoost + 0.12f * breath);
            if (glow != null)
            {
                glow.intensity = life * lightIntensity * (1f + near * nearBoost) * (0.85f + 0.15f * breath);
                glow.enabled = glow.intensity > 0.001f;
            }
        }
    }
}
