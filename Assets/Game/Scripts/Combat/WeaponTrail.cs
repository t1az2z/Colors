using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// След за клинком на Particle System (префаб Resources/Fx/SwordTrail): вдоль клинка между рукоятью и остриём
    /// испускаются пятна с чётким краем (текстура TrailDot), которые живут доли секунды и тают; по траектории острия
    /// идёт яркая узкая кромка — она и даёт чёткий контур дуги; с острия срываются кубики-искры.
    /// Между кадрами точки досэмплируются по дуге вокруг центра персонажа, поэтому быстрый взмах даёт гладкий полукруг.
    /// Время игровое: во время фриз-кадров след замирает вместе с ударом.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public sealed class WeaponTrail : MonoBehaviour
    {
        /// <summary>Частиц поперёк клинка на один шаг дуги.</summary>
        private const int PointsAlongBlade = 6;
        /// <summary>Доля шагов дуги, на которых с острия срывается искра.</summary>
        private const float SparkChance = 0.3f;
        /// <summary>Перекрытие пятен полосы: диаметр пятна в долях шага между ними.</summary>
        private const float BandOverlap = 2.6f;
        /// <summary>Толщина яркой кромки по острию в долях длины клинка.</summary>
        private const float RimWidth = 0.09f;
        /// <summary>Точек кромки на один шаг дуги.</summary>
        private const int RimPerStep = 3;

        private Transform blade;
        private Transform pivot;
        private Vector3 baseLocal;
        private Vector3 tipLocal;
        private Color color;
        private GameObject view;
        private ParticleSystem band;
        private ParticleSystem sparks;
        private ParticleSystem glow;
        private ParticleSystem rim;
        private bool hasLast;
        private Vector3 lastBase;
        private Vector3 lastTip;

        /// <summary>Время жизни частиц следа, секунды.</summary>
        public float Lifetime { get; set; } = 0.2f;

        /// <summary>След не дальше этого расстояния от центра куба (дальность эффекта), метры. 0 — без ограничения.</summary>
        public float MaxRadius { get; set; }
        public bool Emitting { get; set; }

        /// <summary>
        /// Усиление заряженного удара 0..1 (концепт «Charged Attack — Release»): кромка шире и ярче, вторая кромка
        /// внутри дуги, сияние сильнее, моты срываются чаще — широкая дуга со шлейфом.
        /// </summary>
        public float Boost { get; set; }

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
            trail.color.a = 0.95f;
            return trail;
        }

        private void Awake()
        {
            view = ParticleFx.Instantiate(ParticleFx.SwordTrail);
            if (view == null)
                return;
            view.name = "WeaponTrail";
            view.layer = Debris.Layer;
            band = view.GetComponent<ParticleSystem>();
            var child = view.transform.Find("Sparks");
            sparks = child != null ? child.GetComponent<ParticleSystem>() : null;
            var rimChild = view.transform.Find("Rim");
            rim = rimChild != null ? rimChild.GetComponent<ParticleSystem>() : null;
            var glowChild = view.transform.Find("Glow");
            glow = glowChild != null ? glowChild.GetComponent<ParticleSystem>() : null;
            if (band != null)
                band.Play(true);
        }

        private void OnDestroy()
        {
            if (view != null)
                Destroy(view);
        }

        private void LateUpdate()
        {
            if (Emitting && blade != null && band != null)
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
                    EmitArc(lastBase, lastTip, b, t);
                lastBase = b;
                lastTip = t;
                hasLast = true;
            }
            else
            {
                hasLast = false;
            }
        }

        /// <summary>Испустить частицы по дуге от прошлого кадра до текущего вокруг центра персонажа.</summary>
        private void EmitArc(Vector3 b0, Vector3 t0, Vector3 b1, Vector3 t1)
        {
            var center = pivot != null ? pivot.position : (b0 + b1) * 0.5f;
            var angle = Vector3.Angle(t0 - center, t1 - center);
            // Почти неподвижный клинок (фиксация позы) не оставляет следа.
            if (angle < 0.5f && (t1 - t0).sqrMagnitude < 0.0004f)
                return;
            var steps = Mathf.Clamp(Mathf.CeilToInt(angle / 4f), 1, 16);
            var emit = new ParticleSystem.EmitParams { startColor = color, startLifetime = Lifetime, applyShapeToPosition = false };
            for (int i = 1; i <= steps; i++)
            {
                var k = i / (float)steps;
                var b = SlerpAround(center, b0, b1, k);
                var t = SlerpAround(center, t0, t1, k);
                var length = Vector3.Distance(b, t);
                var dir = length > 0.0001f ? (t - b) / length : Vector3.up;

                // Полоса: одинаковые пятна с чётким краем, внешний край последнего ровно на острие — след не выходит за клинок.
                var size = length / PointsAlongBlade * BandOverlap;
                var end = t - dir * (size * 0.5f);
                for (int j = 0; j < PointsAlongBlade; j++)
                {
                    var along = j / (float)(PointsAlongBlade - 1);
                    emit.position = Vector3.Lerp(b, end, along);
                    // Сплошная непрозрачная полоса (toon): к рукояти не прозрачнее, а тоньше — край дуги ровный,
                    // без «полутона» из точек.
                    emit.startSize = size * Mathf.Lerp(0.6f, 1f, along);
                    emit.startColor = color;
                    band.Emit(emit, 1);
                }

                // Кромка: яркая узкая линия по траектории острия, частые точки — контур дуги ровный.
                var rimSize = Mathf.Max(0.05f, length * RimWidth) * (1f + 0.7f * Boost);
                var rimColor = Color.Lerp(color, Color.white, 0.55f + 0.2f * Boost);
                rimColor.a = 1f;
                for (int r = 0; r < RimPerStep; r++)
                {
                    var kr = (i - 1 + (r + 1f) / RimPerStep) / steps;
                    var rb = SlerpAround(center, b0, b1, kr);
                    var rt = SlerpAround(center, t0, t1, kr);
                    emit.position = rt - (rt - rb).normalized * (rimSize * 0.5f);
                    emit.startSize = rimSize;
                    emit.startColor = rimColor;
                    (rim != null ? rim : band).Emit(emit, 1);
                    if (Boost > 0f)
                    {
                        // Вторая, тоньше и бледнее, кромка внутри дуги — «двойной край» заряженного удара.
                        emit.position = Vector3.Lerp(rb, rt, 0.72f);
                        emit.startSize = rimSize * 0.6f;
                        var inner = rimColor;
                        inner.a = 0.75f * Boost;
                        emit.startColor = inner;
                        (rim != null ? rim : band).Emit(emit, 1);
                    }
                }

                // Сияние: широкое слабое пятно у внешней половины клинка — мягкий ореол дуги.
                if (glow != null)
                {
                    var g = color;
                    g.a = 0.22f + 0.2f * Boost;
                    var glowParams = new ParticleSystem.EmitParams
                    {
                        position = Vector3.Lerp(b, t, 0.72f),
                        startSize = length * (0.75f + 0.35f * Boost),
                        startColor = g,
                        startLifetime = Lifetime * 1.2f,
                        applyShapeToPosition = false
                    };
                    glow.Emit(glowParams, 1);
                }

                if (sparks != null && Random.value < SparkChance * (1f + 2f * Boost))
                {
                    // Гранёные моты: срываются с острия наружу и парят, медленно тая.
                    var spark = new ParticleSystem.EmitParams
                    {
                        position = Vector3.Lerp(b, t, Random.Range(0.75f, 1f)),
                        velocity = (t - center).normalized * Random.Range(0.6f, 1.6f) + Random.insideUnitSphere * 0.6f,
                        startColor = Color.Lerp(color, Color.white, 0.35f),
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
    }
}
