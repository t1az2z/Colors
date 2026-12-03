using System.Collections.Generic;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// След за клинком: лента-меш между рукоятью и остриём (одна динамическая сетка, до <see cref="MaxSamples"/> точек —
    /// дешевле частиц и TrailRenderer, который ведёт только одну точку, а не полосу клинка). Рисует toon-шейдер
    /// ColorsAction/WeaponTrailToon (материал — в префабе Resources/Fx/SwordTrail, объект «Ribbon»): сплошная заливка,
    /// чёткий внутренний край, яркая кромка у острия; возраст точки — в альфе вершины, хвост сужается клином.
    /// С острия срываются гранёные моты (частицы «Sparks» того же префаба).
    /// Между кадрами точки досэмплируются по дуге вокруг центра персонажа, поэтому быстрый взмах даёт гладкий полукруг.
    /// Время игровое: во время фриз-кадров след замирает вместе с ударом.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public sealed class WeaponTrail : MonoBehaviour
    {
        private const int MaxSamples = 120;
        /// <summary>Шаг досэмплирования дуги, градусы.</summary>
        private const float ArcStep = 3f;
        /// <summary>Доля шагов дуги, на которых с острия срывается мот.</summary>
        private const float SparkChance = 0.12f;

        private static readonly int BoostId = Shader.PropertyToID("_Boost");

        private struct Sample
        {
            public Vector3 Base;
            public Vector3 Tip;
            public float Time;
            public Color Color;
        }

        private readonly List<Sample> samples = new List<Sample>();
        private readonly List<Vector3> verts = new List<Vector3>();
        private readonly List<Color> colors = new List<Color>();
        private readonly List<Vector2> uvs = new List<Vector2>();
        private readonly List<int> tris = new List<int>();

        private Transform blade;
        private Transform pivot;
        private Vector3 baseLocal;
        private Vector3 tipLocal;
        private Color color;
        private GameObject view;
        private Mesh mesh;
        private MeshRenderer ribbon;
        private MaterialPropertyBlock block;
        private ParticleSystem sparks;
        private bool hasLast;
        private Vector3 lastBase;
        private Vector3 lastTip;
        private float lastBoost = -1f;

        /// <summary>Время жизни точки следа, секунды.</summary>
        public float Lifetime { get; set; } = 0.2f;

        /// <summary>След не дальше этого расстояния от центра куба (дальность эффекта), метры. 0 — без ограничения.</summary>
        public float MaxRadius { get; set; }
        public bool Emitting { get; set; }

        /// <summary>
        /// Усиление заряженного удара 0..1 (концепт «Charged Attack — Release»): кромка шире, вторая кромка внутри
        /// дуги, моты срываются чаще, а сама лента светлеет почти до белого оттенка цвета оружия
        /// (<see cref="WeaponGlow.Charged"/>: у синего меча — светло-голубая), чтобы усиленный удар читался сразу.
        /// </summary>
        public float Boost { get; set; }

        /// <summary>Цвет последней точки следа (для автотестов).</summary>
        public Color LastColor => samples.Count > 0 ? samples[samples.Count - 1].Color : color;

        /// <summary>Цвет новых точек: обычный — цвет оружия, заряженный удар — светлый оттенок.</summary>
        private Color SampleColor => Boost > 0f ? WeaponGlow.Charged(color, 0.4f + 0.15f * Mathf.Clamp01(Boost)) : color;

        /// <summary>Точек в ленте сейчас (для автотестов).</summary>
        public int SampleCount => samples.Count;

        /// <summary>Добавить след к модели оружия. Клинок — вдоль локальной +Y модели.</summary>
        public static WeaponTrail Attach(GameObject weapon, Transform pivot, Color color)
        {
            var filter = weapon.GetComponentInChildren<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                return null;
            var bounds = filter.sharedMesh.bounds;
            var trail = weapon.AddComponent<WeaponTrail>();
            trail.blade = filter.transform;
            trail.pivot = pivot;
            trail.tipLocal = new Vector3(0f, bounds.max.y, 0f);
            trail.baseLocal = new Vector3(0f, bounds.max.y * 0.22f, 0f);
            trail.color = color;
            trail.color.a = 1f;
            return trail;
        }

        private void Awake()
        {
            view = ParticleFx.Instantiate(ParticleFx.SwordTrail);
            if (view == null)
                return;
            view.name = "WeaponTrail";
            view.layer = Debris.Layer;
            var sparksChild = view.transform.Find("Sparks");
            sparks = sparksChild != null ? sparksChild.GetComponent<ParticleSystem>() : null;
            if (sparks != null)
                sparks.Play(false);

            var ribbonChild = view.transform.Find("Ribbon");
            if (ribbonChild != null)
            {
                mesh = new Mesh { name = "WeaponTrail" };
                mesh.MarkDynamic();
                ribbonChild.GetComponent<MeshFilter>().sharedMesh = mesh;
                ribbon = ribbonChild.GetComponent<MeshRenderer>();
                block = new MaterialPropertyBlock();
                // Вершины — в мировых координатах: объект ленты стоит в нуле без поворота и масштаба.
                ribbonChild.SetParent(null, false);
                ribbonChild.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                ribbonChild.localScale = Vector3.one;
                ribbonChild.SetParent(view.transform, true);
            }
        }

        private void OnDestroy()
        {
            if (view != null)
                Destroy(view);
            if (mesh != null)
                Destroy(mesh);
        }

        private void LateUpdate()
        {
            var now = Time.time;
            if (Emitting && blade != null)
            {
                var b = blade.TransformPoint(baseLocal);
                var t = blade.TransformPoint(tipLocal);
                if (MaxRadius > 0f && pivot != null)
                {
                    // Обрезаем след по дальности эффекта: остриё дальше радиуса подтягивается к нему.
                    var c = pivot.position;
                    var reach = Vector3.Distance(c, t);
                    if (reach > MaxRadius)
                    {
                        var along = (t - b).magnitude;
                        var cut = Mathf.Clamp01((reach - MaxRadius) / Mathf.Max(0.001f, along));
                        t = Vector3.Lerp(t, b, cut);
                    }
                }

                if (hasLast)
                    AddArc(lastBase, lastTip, b, t, now);
                else
                    Add(b, t, now);
                lastBase = b;
                lastTip = t;
                hasLast = true;
            }
            else
            {
                hasLast = false;
            }

            var drop = 0;
            while (drop < samples.Count && now - samples[drop].Time > Lifetime)
                drop++;
            if (samples.Count - drop > MaxSamples)
                drop = samples.Count - MaxSamples;
            if (drop > 0)
                samples.RemoveRange(0, drop);
            Rebuild(now);
        }

        /// <summary>Досэмплировать путь от прошлого кадра до текущего по дуге вокруг центра персонажа.</summary>
        private void AddArc(Vector3 b0, Vector3 t0, Vector3 b1, Vector3 t1, float now)
        {
            var center = pivot != null ? pivot.position : (b0 + b1) * 0.5f;
            var angle = Vector3.Angle(t0 - center, t1 - center);
            // Почти неподвижный клинок (фиксация позы) не удлиняет след.
            if (angle < 0.5f && (t1 - t0).sqrMagnitude < 0.0004f)
                return;
            var steps = Mathf.Clamp(Mathf.CeilToInt(angle / ArcStep), 1, 24);
            var prevTime = samples.Count > 0 ? samples[samples.Count - 1].Time : now;
            for (int i = 1; i <= steps; i++)
            {
                var k = i / (float)steps;
                var b = SlerpAround(center, b0, b1, k);
                var t = SlerpAround(center, t0, t1, k);
                Add(b, t, Mathf.Lerp(prevTime, now, k));

                if (sparks != null && Random.value < SparkChance * (1f + 2f * Boost))
                {
                    // Гранёные моты: срываются с острия наружу и парят, медленно тая.
                    var spark = new ParticleSystem.EmitParams
                    {
                        position = Vector3.Lerp(b, t, Random.Range(0.8f, 1f)),
                        velocity = (t - center).normalized * Random.Range(0.6f, 1.6f) + Random.insideUnitSphere * 0.6f,
                        startColor = Color.Lerp(SampleColor, Color.white, 0.35f),
                        applyShapeToPosition = false
                    };
                    sparks.Emit(spark, 1);
                }
            }
        }

        private static Vector3 SlerpAround(Vector3 center, Vector3 a, Vector3 b, float k)
        {
            var da = a - center;
            var db = b - center;
            var dir = Vector3.Slerp(da.normalized, db.normalized, k);
            return center + dir * Mathf.Lerp(da.magnitude, db.magnitude, k);
        }

        private void Add(Vector3 b, Vector3 t, float time) => samples.Add(new Sample { Base = b, Tip = t, Time = time, Color = SampleColor });

        private void Rebuild(float now)
        {
            if (mesh == null)
                return;
            if (ribbon != null && !Mathf.Approximately(lastBoost, Boost))
            {
                lastBoost = Boost;
                ribbon.GetPropertyBlock(block);
                block.SetFloat(BoostId, Boost);
                ribbon.SetPropertyBlock(block);
            }

            mesh.Clear();
            if (samples.Count < 2)
                return;
            verts.Clear();
            colors.Clear();
            uvs.Clear();
            tris.Clear();
            for (int i = 0; i < samples.Count; i++)
            {
                var s = samples[i];
                // Альфа вершины — «жизнь» точки: шейдер по ней сужает хвост клином (заливка остаётся непрозрачной).
                var c = s.Color;
                c.a = 1f - Mathf.Clamp01((now - s.Time) / Lifetime);
                verts.Add(s.Base);
                verts.Add(s.Tip);
                colors.Add(c);
                colors.Add(c);
                var u = i / (float)(samples.Count - 1);
                uvs.Add(new Vector2(u, 0f));
                uvs.Add(new Vector2(u, 1f));
                if (i == 0)
                    continue;
                var v = i * 2;
                tris.Add(v - 2); tris.Add(v - 1); tris.Add(v + 1);
                tris.Add(v - 2); tris.Add(v + 1); tris.Add(v);
            }

            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
        }
    }
}
