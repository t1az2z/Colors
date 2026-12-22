using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Unity.Voxel;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Дождь локации (<see cref="MoodRain"/>): редкие вытянутые капли падают на столбцы своего региона вокруг точки
    /// взгляда и пропадают на их верхе (над рекой — на воде), рядом всплывают круги брызг. Идёт и над серым миром; в прямоугольниках
    /// <c>except</c> сухо. У границы капли редеют на паре метров.
    /// </summary>
    public sealed class RainFx
    {
        private const float SoftEdge = 3f;
        private const int WaterSearch = 8;

        private readonly string region;
        private readonly MoodRain config;
        private readonly WorldMap map;
        private readonly ParticleSystem drops, splashes;
        private readonly Color dropColor, splashColor;
        private float debt;

        /// <summary>Доля дождливой земли вокруг точки взгляда, 0..1 (сглажена): от неё громкость дождя.</summary>
        public float Share { get; private set; }

        /// <summary>Живых капель сейчас (для автотестов).</summary>
        public int Alive => drops != null ? drops.particleCount : 0;

        public string Region => region;

        public RainFx(string region, MoodRain config, WorldMap map, Transform parent)
        {
            this.region = region;
            this.config = config;
            this.map = map;
            ColorUtility.TryParseHtmlString(config.Color, out dropColor);
            splashColor = dropColor;
            dropColor.a = config.Alpha;
            splashColor.a = config.Alpha * 0.8f;
            var rate = Application.isMobilePlatform ? config.Rate * 0.5f : config.Rate;
            this.config.Rate = rate;
            drops = Create("Rain_" + region, "Fx/RainDrop", Mathf.CeilToInt(rate * 2f), parent);
            splashes = Create("RainSplash_" + region, "Fx/RainSplash", Mathf.CeilToInt(rate), parent);
            if (drops == null || splashes == null)
                return;
            var r = drops.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0f;
            r.lengthScale = config.Length / config.Width;
            splashes.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            var size = splashes.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.25f, 1f, 1f));
            var fade = splashes.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f) }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
        }

        private static ParticleSystem Create(string name, string materialKey, int count, Transform parent)
        {
            var material = ArtAssets.Load<Material>(materialKey);
            if (material == null)
            {
                Debug.LogWarning($"Дождь: нет материала Resources/{materialKey}");
                return null;
            }

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.Max(1, count);
            main.startSpeed = 0f;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        /// <param name="near">Доля региона в точке взгляда больше нуля — дождь может быть в кадре.</param>
        /// <param name="snap">Перенос: старые капли убрать.</param>
        public void Tick(Vector3 point, bool near, bool snap)
        {
            if (drops == null || splashes == null)
                return;
            if (snap)
            {
                drops.Clear();
                splashes.Clear();
                Share = 0f;
            }

            if (!near)
            {
                Share = 0f;
                debt = 0f;
                return;
            }

            int tries = 0, wet = 0;
            // после долгого кадра дождь не вываливается разом
            for (debt += config.Rate * Mathf.Min(Time.deltaTime, 0.1f); debt >= 1f; debt -= 1f)
            {
                tries++;
                if (Ground(point, out var hit))
                {
                    wet++;
                    Drop(hit, point.y);
                }

                if (Ground(point, out var other))
                    Splash(other);
            }

            if (tries > 0)
                Share = Mathf.Lerp(Share, wet / (float)tries, 1f - Mathf.Exp(-tries / (config.Rate * 0.5f)));
        }

        /// <summary>Случайная точка земли под дождём вокруг взгляда; false — здесь сухо.</summary>
        private bool Ground(Vector3 point, out Vector3 hit)
        {
            var offset = Random.insideUnitCircle * config.Radius;
            hit = new Vector3(point.x + offset.x, 0f, point.z + offset.y);
            // граница сверяется в чуть сдвинутой точке — край дождя рваный, а не по линейке
            var jitter = Random.insideUnitCircle * SoftEdge;
            float bx = hit.x + jitter.x, bz = hit.z + jitter.y;
            if (config.IsExcluded(bx, bz) || config.IsExcluded(hit.x, hit.z) || map.RegionNear(bx, bz, WaterSearch) != region)
                return false;
            var top = map.TopAt(Mathf.FloorToInt(hit.x), Mathf.FloorToInt(hit.z));
            var water = Water.Active != null ? Water.Active.Layout.Surface : (float?)null;
            if (top == WorldMap.Empty)
            {
                if (water == null)
                    return false;
                hit.y = water.Value;
            }
            else
                hit.y = water != null ? Mathf.Max(top, water.Value) : top;

            return true;
        }

        private void Drop(Vector3 hit, float level)
        {
            var from = Mathf.Max(hit.y, level) + config.Height * Random.Range(0.7f, 1f);
            var time = (from - hit.y) / config.Speed;
            var wind = config.Wind;
            drops.Emit(new ParticleSystem.EmitParams
            {
                position = new Vector3(hit.x - wind * time, from, hit.z - wind * 0.4f * time),
                velocity = new Vector3(wind, -config.Speed, wind * 0.4f),
                startLifetime = time,
                startSize = config.Width,
                startColor = dropColor
            }, 1);
        }

        private void Splash(Vector3 hit)
        {
            splashes.Emit(new ParticleSystem.EmitParams
            {
                position = hit + new Vector3(0f, 0.03f, 0f),
                startLifetime = Random.Range(0.25f, 0.4f),
                startSize = Random.Range(0.12f, 0.24f),
                startColor = splashColor
            }, 1);
        }
    }
}
