using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Боевые эффекты по концептам: удар по врагу подходящего цвета (мягкая звезда-вспышка, веер гранёных осколков
    /// по направлению удара, моты), обычный удар (маленькая белая вспышка и 2–3 серых осколка), след меча
    /// («нарисованная» дуга со светящейся кромкой, мягким сиянием и гранёными мотами) и сбор энергии на заряде.
    /// Квадрата/кольца под ногами у удара нет (поправка пользователя к концепту).
    /// </summary>
    public static partial class FxPrefabBuilder
    {
        [MenuItem("ColorsAction/Build FX Prefabs (Combat only)")]
        public static void BuildCombatOnly()
        {
            BuildCombat();
            AssetDatabase.SaveAssets();
        }

        private static void BuildCombat()
        {
            CombatMaterials(out var star, out var shard, out var mote, out var trail, out var glow, out var shardMuted, out var trailRim);
            Save(BuildColorHit(star, shard, mote), "ColorHit");
            Save(BuildHitSpark(star, shardMuted), "HitSpark");
            Save(BuildSwordTrailPainted(trail, trailRim, glow, shard), "SwordTrail");
            Save(BuildChargeMotes(shard, mote), "ChargeMotes");
            // Вспышки заряда и парирования — с ядром-звездой под toon-шейдер.
            var soft = AssetDatabase.LoadAssetAtPath<Material>($"{FxArt}/FxSoft.mat");
            var solid = AssetDatabase.LoadAssetAtPath<Material>($"{FxArt}/FxSolid.mat");
            var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            if (soft != null && solid != null)
            {
                Save(BuildHitFlash(soft, solid, cube, star), "HitFlash");
                Save(BuildChargeFlash(soft, solid, cube, star), "ChargeFlash");
            }
        }

        private static void CombatMaterials(out Material star, out Material shard, out Material mote, out Material trail, out Material glow,
            out Material shardMuted, out Material trailRim)
        {
            EnsureFolder(Root + "/Art", "Fx");
            EnsureFolder(Root + "/Resources", "Fx");

            // Мягкая четырёхлучевая звезда: длинные горизонтальный и вертикальный лучи, короткие диагональные, ореол.
            var starTex = EnsureTexture("SoftStar", (u, v) =>
            {
                var r = Mathf.Sqrt(u * u + v * v);
                float Ray(float along, float across, float width) =>
                    Mathf.Clamp01(1f - Mathf.Abs(along)) * Mathf.Clamp01(1f - Mathf.Abs(across) / (width * (1f - Mathf.Abs(along)) + 0.002f));
                var main = Mathf.Max(Ray(u, v, 0.13f), Ray(v, u, 0.13f));
                var d1 = (u + v) * 0.7071f * 1.7f;
                var d2 = (u - v) * 0.7071f * 1.7f;
                var diag = 0.55f * Mathf.Max(Ray(d1, d2 / 1.7f, 0.06f), Ray(d2, d1 / 1.7f, 0.06f));
                var core = Mathf.Pow(Mathf.Clamp01(1f - r / 0.42f), 1.6f);
                var halo = 0.35f * Mathf.Pow(Mathf.Clamp01(1f - r), 2.5f);
                return Mathf.Clamp01(Mathf.Max(Mathf.Max(main, diag), Mathf.Max(core, halo)));
            });
            // Гранёный осколок-кристалл: вытянутый ромб, светлая и теневая грани, светлая середина, мягкий ореол.
            var shardTex = EnsureTextureRgba("FacetShard", (u, v) =>
            {
                var d = Mathf.Abs(u) / 0.42f + Mathf.Abs(v) / 0.92f;
                var shade = d < 0.35f ? 1f : u < 0f ? (v > 0f ? 0.95f : 0.82f) : (v > 0f ? 0.78f : 0.66f);
                // Поле расстояния (в долях полуширины ~0.42): контур на 0.5, к середине — до 1.
                return new Color(shade, shade, shade, DistanceAlpha((1f - d) * 0.42f, 0.3f));
            });
            // Мягкая точка для мотов и сияния.
            var dot = EnsureTexture("SoftDot", (u, v) =>
            {
                var d = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v));
                return Mathf.Sqrt(d * d * (3f - 2f * d));
            });
            // Пятно тела следа: мягкое, без края — перекрываясь, пятна сливаются в ровный «мазок» без чешуи.
            var trailTex = EnsureTexture("TrailSoft", (u, v) =>
            {
                var r = Mathf.Clamp01(Mathf.Sqrt(u * u + v * v));
                return Mathf.Sqrt(1f - r * r) * SmoothStep(1f, 0.85f, r);
            });
            // Пятно кромки: сплошной круг с узким сглаженным краем — ровный чёткий контур дуги.
            var rimTex = EnsureTexture("TrailRim", (u, v) =>
            {
                var r = Mathf.Sqrt(u * u + v * v);
                return Mathf.Clamp01((0.96f - r) / 0.1f);
            });

            star = EnsureMaterial("FxStar", starTex, new Color(2.6f, 2.6f, 2.6f, 1f));
            shard = EnsureMaterial("FxShard", shardTex, new Color(2.1f, 2.1f, 2.1f, 1f));
            shardMuted = EnsureMaterial("FxShardMuted", shardTex, Color.white);
            mote = EnsureMaterial("FxMote", dot, new Color(2.2f, 2.2f, 2.2f, 1f));
            trail = EnsureMaterial("FxTrailSoft", trailTex, new Color(1.7f, 1.7f, 1.7f, 1f));
            trailRim = EnsureMaterial("FxTrailRim", rimTex, new Color(1.9f, 1.9f, 1.9f, 1f));
            glow = EnsureMaterial("FxTrailGlow", dot, new Color(1.5f, 1.5f, 1.5f, 1f));
        }

        // ------------------------------------------------------------------ удар в цвет

        /// <summary>
        /// Удар по врагу подходящего цвета (концепт «Color-Matched Hit», ~0.4 с): пик — яркая мягкая звезда с белым
        /// ядром (0–0.08 с), разлёт — 8–12 гранёных осколков веером по направлению удара (+Z эффекта), затухание —
        /// мягкие моты. Цвет — цвет оружия (tint). Время реальное: виден во время фриз-кадров. Без кольца на земле.
        /// </summary>
        private static GameObject BuildColorHit(Material star, Material shard, Material mote)
        {
            var go = new GameObject("ColorHit");
            var flash = go.AddComponent<ParticleSystem>();
            Setup(flash, star, loop: false, unscaled: true, maxParticles: 2);
            var main = flash.main;
            main.startLifetime = 0.22f;
            main.startSize = 2.4f;
            main.startSpeed = 0f;
            main.startColor = new Color(0.85f, 0.9f, 1f, 1f);
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
            Burst(flash, 1);
            SizeOverLifetime(flash, new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.55f)));
            ColorOverLifetime(flash, Fade(1f, 0.85f, 0f));

            // Белое ядро поверх: держит середину вспышки белой при любом цвете оружия.
            var core = Child(go, "CoreWhite"); // «White» — не красится в цвет оружия (ParticleFx.KeepColorSuffix)
            Setup(core, mote, loop: false, unscaled: true, maxParticles: 1);
            main = core.main;
            main.startLifetime = 0.09f;
            main.startSize = 0.2f;
            main.startSpeed = 0f;
            main.startColor = new Color(1f, 1f, 1f, 0.75f);
            Burst(core, 1);
            SizeOverLifetime(core, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.3f)));
            ColorOverLifetime(core, Fade(1f, 0.8f, 0f));

            var shards = Child(go, "Shards");
            Setup(shards, shard, loop: false, unscaled: true, maxParticles: 14);
            main = shards.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.42f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.22f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 7.5f);
            main.startColor = new Color(0.8f, 0.88f, 1f, 1f);
            RandomRoll(main);
            BurstRange(shards, 8, 12);
            Cone(shards, 50f, 0.08f, Vector3.zero); // веер вперёд по удару
            Drag(shards, 7f);
            Spin(shards, 9f);
            SizeOverLifetime(shards, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.6f, 0.85f), new Keyframe(1f, 0.1f)));
            ColorOverLifetime(shards, Fade(1f, 1f, 0f));

            var motes = Child(go, "Motes");
            Setup(motes, mote, loop: false, unscaled: true, maxParticles: 10);
            main = motes.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.55f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.08f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1f, 2.4f);
            main.startColor = new Color(0.85f, 0.92f, 1f, 1f);
            BurstRange(motes, 6, 8);
            Cone(motes, 75f, 0.15f, Vector3.zero);
            Drag(motes, 4f);
            Rise(motes, 0.2f, 0.5f);
            SizeOverLifetime(motes, Curve(1f, 0.3f));
            ColorOverLifetime(motes, FadeInOut(0.1f, 0.5f, 0.9f));
            return go;
        }

        /// <summary>Обычный удар (не в цвет): маленькая мягкая белая вспышка и 2–3 приглушённых серых осколка, без кольца.</summary>
        private static GameObject BuildHitSpark(Material star, Material shardMuted)
        {
            var go = new GameObject("HitSpark");
            var flash = go.AddComponent<ParticleSystem>();
            Setup(flash, star, loop: false, unscaled: true, maxParticles: 1);
            var main = flash.main;
            main.startLifetime = 0.13f;
            main.startSize = 0.7f;
            main.startSpeed = 0f;
            main.startColor = new Color(1f, 0.97f, 0.92f, 0.85f);
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            Burst(flash, 1);
            SizeOverLifetime(flash, new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.4f)));
            ColorOverLifetime(flash, Fade(1f, 0.7f, 0f));

            var shards = Child(go, "Shards");
            Setup(shards, shardMuted, loop: false, unscaled: true, maxParticles: 4);
            main = shards.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.45f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.09f, 0.13f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 4f);
            main.startColor = new Color(0.78f, 0.77f, 0.8f, 1f);
            main.gravityModifier = 1.2f;
            RandomRoll(main);
            BurstRange(shards, 2, 3);
            Cone(shards, 45f, 0.05f, new Vector3(-20f, 0f, 0f));
            Drag(shards, 3f);
            Spin(shards, 8f);
            ColorOverLifetime(shards, Fade(1f, 1f, 0f));
            return go;
        }

        // ------------------------------------------------------------------ след меча

        /// <summary>
        /// След меча (испускает <see cref="WeaponTrail"/> вручную, Emission выключен): «Band» — мягкие пятна вдоль
        /// клинка, от рукояти прозрачные, у острия плотные; «Rim» — яркая чёткая кромка по траектории острия; «Glow» — широкое
        /// слабое сияние у внешней половины дуги; «Sparks» — гранёные моты-кристаллы, срываются с острия и парят.
        /// </summary>
        private static GameObject BuildSwordTrailPainted(Material trail, Material rimMat, Material glow, Material shard)
        {
            var go = new GameObject("SwordTrail");
            var band = go.AddComponent<ParticleSystem>();
            Setup(band, trail, loop: true, unscaled: false, maxParticles: 3000);
            var main = band.main;
            main.startLifetime = 0.22f;
            main.startSize = 0.22f;
            main.startSpeed = 0f;
            Emission(band, 0f);
            SizeOverLifetime(band, Curve(1f, 0.65f));
            // Хвост держится непрозрачным и сужается, гаснет только в самом конце — сплошная дуга без точек.
            var bandFade = new Gradient();
            bandFade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
            ColorOverLifetime(band, bandFade);

            var rim = Child(go, "Rim");
            Setup(rim, rimMat, loop: true, unscaled: false, maxParticles: 1500);
            main = rim.main;
            main.startLifetime = 0.22f;
            main.startSize = 0.1f;
            main.startSpeed = 0f;
            Emission(rim, 0f);
            SizeOverLifetime(rim, Curve(1f, 0.75f));
            ColorOverLifetime(rim, Fade(1f, 0.8f, 0f));

            var halo = Child(go, "Glow");
            Setup(halo, glow, loop: true, unscaled: false, maxParticles: 400);
            main = halo.main;
            main.startLifetime = 0.26f;
            main.startSize = 0.5f;
            main.startSpeed = 0f;
            Emission(halo, 0f);
            SizeOverLifetime(halo, Curve(1f, 1.2f));
            ColorOverLifetime(halo, Fade(1f, 0.6f, 0f));

            var sparks = Child(go, "Sparks");
            Setup(sparks, shard, loop: true, unscaled: false, maxParticles: 200);
            main = sparks.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.12f);
            main.startSpeed = 0f;
            main.gravityModifier = -0.05f;
            RandomRoll(main);
            Emission(sparks, 0f);
            Drag(sparks, 3f);
            Spin(sparks, 6f);
            SizeOverLifetime(sparks, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.6f, 0.9f), new Keyframe(1f, 0f)));
            ColorOverLifetime(sparks, Fade(1f, 1f, 0f));
            return go;
        }

        // ------------------------------------------------------------------ заряд

        /// <summary>
        /// Сбор энергии на заряде (концепт «Charged Attack — Windup»): гранёные моты и мягкие точки появляются вокруг
        /// клинка и стягиваются к нему по спирали. Цикл; эффект ставят у острия каждый кадр и гасят отпусканием.
        /// Частицы в локальном пространстве — идут за клинком. Цвет — цвет оружия (tint).
        /// </summary>
        private static GameObject BuildChargeMotes(Material shard, Material mote)
        {
            var go = new GameObject("ChargeMotes");
            var shards = go.AddComponent<ParticleSystem>();
            Setup(shards, shard, loop: true, unscaled: false, maxParticles: 24);
            Local(shards);
            var main = shards.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.09f, 0.15f);
            main.startSpeed = 0f;
            main.startColor = new Color(0.8f, 0.88f, 1f, 1f);
            RandomRoll(main);
            Emission(shards, 24f);
            Shape(shards, ParticleSystemShapeType.Sphere, 0.9f);
            var shape = shards.shape;
            shape.radiusThickness = 0.1f;
            var v = shards.velocityOverLifetime;
            v.enabled = true;
            v.space = ParticleSystemSimulationSpace.Local;
            v.x = v.y = v.z = new ParticleSystem.MinMaxCurve(0f);
            v.radial = new ParticleSystem.MinMaxCurve(-1.4f);
            v.orbitalY = new ParticleSystem.MinMaxCurve(3f);
            Spin(shards, 5f);
            SizeOverLifetime(shards, new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.2f)));
            ColorOverLifetime(shards, FadeInOut(0.2f, 0.7f, 1f));

            var dots = Child(go, "Motes");
            Setup(dots, mote, loop: true, unscaled: false, maxParticles: 28);
            Local(dots);
            main = dots.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.1f);
            main.startSpeed = 0f;
            main.startColor = new Color(0.85f, 0.92f, 1f, 1f);
            Emission(dots, 34f);
            Shape(dots, ParticleSystemShapeType.Sphere, 0.6f);
            var dv = dots.velocityOverLifetime;
            dv.enabled = true;
            dv.space = ParticleSystemSimulationSpace.Local;
            dv.x = dv.y = dv.z = new ParticleSystem.MinMaxCurve(0f);
            dv.radial = new ParticleSystem.MinMaxCurve(-1.3f);
            dv.orbitalY = new ParticleSystem.MinMaxCurve(-2.5f);
            ColorOverLifetime(dots, FadeInOut(0.2f, 0.6f, 1f));
            return go;
        }
    }
}
