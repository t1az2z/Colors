using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using ColorsAction.Unity.Voxel;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Частицы локаций (<see cref="MoodFx"/>: огоньки, клочья тумана). Одна система на вид, частицы рождаются вокруг
    /// точки взгляда над раскрытыми столбцами своего региона, не дальше пары метров по высоте от неё — на стенах и в пропасти их нет.
    /// Чем меньше доля региона, тем реже. На телефоне — половина частиц.
    /// </summary>
    public sealed class AmbientFx
    {
        private const float HeightWindow = 5f;

        private sealed class Emitter
        {
            public string Region;
            public MoodFx Config;
            public ParticleSystem System;
            public Color Color;
            public int Count;
            public float Debt;
        }

        private readonly List<Emitter> emitters = new List<Emitter>();
        private readonly WorldMap map;
        private readonly WorldReveal reveal;
        private readonly Dictionary<Column, int> zones;

        /// <summary>Живых частиц сейчас (для автотестов).</summary>
        public int Alive
        {
            get
            {
                var n = 0;
                foreach (var e in emitters)
                    n += e.System.particleCount;
                return n;
            }
        }

        public AmbientFx(RegionMoodsConfig config, WorldBuild world, WorldReveal reveal, Transform parent)
        {
            map = world.Map;
            this.reveal = reveal;
            zones = RevealTriggers.IndexByColumn(world.Level);
            foreach (var region in config.Regions)
            foreach (var fx in region.Value.Fx)
            {
                var material = ArtAssets.Load<Material>(fx.Material);
                if (material == null)
                {
                    Debug.LogWarning($"Частицы «{region.Key}»: нет материала Resources/{fx.Material}");
                    continue;
                }

                ColorUtility.TryParseHtmlString(fx.Color, out var color);
                color.a = fx.Alpha;
                var count = Application.isMobilePlatform ? (fx.Count + 1) / 2 : fx.Count;
                emitters.Add(new Emitter
                {
                    Region = region.Key, Config = fx, Color = color, Count = count,
                    System = Create($"Ambient_{region.Key}_{material.name}", fx, material, count, parent)
                });
            }
        }

        private static ParticleSystem Create(string name, MoodFx fx, Material material, int count, Transform parent)
        {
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

            // проявляется и гаснет плавно
            var fade = ps.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(0.85f, 0.7f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
            if (fx.Wander > 0f)
            {
                var noise = ps.noise;
                noise.enabled = true;
                noise.strength = fx.Wander;
                noise.frequency = 0.35f;
                noise.scrollSpeed = 0.2f;
                noise.quality = ParticleSystemNoiseQuality.Low;
            }

            if (fx.Spin > 0f)
            {
                var spin = ps.rotationOverLifetime;
                spin.enabled = true;
                spin.z = new ParticleSystem.MinMaxCurve(-fx.Spin * Mathf.Deg2Rad, fx.Spin * Mathf.Deg2Rad);
            }

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = material;
            // клочья тумана лежат плашмя: вертикальный квад резался бы о пол видимой линией
            r.renderMode = fx.Flat ? ParticleSystemRenderMode.HorizontalBillboard : ParticleSystemRenderMode.Billboard;
            r.maxParticleSize = 4f;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        /// <param name="snap">Перенос в другое место: старые частицы убрать, новые — сразу полным числом.</param>
        public void Tick(Vector3 point, IReadOnlyDictionary<string, float> weights, bool snap)
        {
            foreach (var e in emitters)
            {
                weights.TryGetValue(e.Region, out var weight);
                if (snap)
                {
                    e.System.Clear();
                    e.Debt = e.Count * weight;
                }
                else
                    e.Debt += e.Count * weight * Time.deltaTime / ((e.Config.MinLife + e.Config.MaxLife) * 0.5f);

                // неудачная точка (серая зона, стена) долг не копит: в закрытом мире частиц просто меньше
                for (; e.Debt >= 1f; e.Debt -= 1f)
                    TryEmit(e, point);
            }
        }

        private void TryEmit(Emitter e, Vector3 point)
        {
            var fx = e.Config;
            var offset = Random.insideUnitCircle * fx.Radius;
            float x = point.x + offset.x, z = point.z + offset.y;
            int cx = Mathf.FloorToInt(x), cz = Mathf.FloorToInt(z);
            if (map.RegionAt(cx, cz) != e.Region)
                return;
            var top = map.TopAt(cx, cz);
            if (Mathf.Abs(top - point.y) > HeightWindow)
                return;
            if (reveal != null && !reveal.IsRevealed(zones.TryGetValue(new Column(cx, cz), out var zone) ? zone : 0))
                return;
            var angle = Random.Range(-0.5f, 0.5f);
            e.System.Emit(new ParticleSystem.EmitParams
            {
                position = new Vector3(x, top + Random.Range(fx.MinHeight, fx.MaxHeight), z),
                velocity = new Vector3(Mathf.Cos(angle) * fx.Drift, fx.Rise, Mathf.Sin(angle) * fx.Drift),
                startLifetime = Random.Range(fx.MinLife, fx.MaxLife),
                startSize = Random.Range(fx.MinSize, fx.MaxSize),
                rotation = Random.Range(0f, 360f),
                startColor = e.Color
            }, 1);
        }
    }
}
