using System.IO;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Эффекты движения игрока по концептам (мягкие «нарисованные» клубы пыли и гранёные квадратики-сколы):
    /// пыль переката (два касания — большое и меньшее облачко), приземления, бега и дым после выстрела дробовика.
    /// Пыль не светится (материалы без HDR), тёплая серая, чуть темнее белого пола — чтобы читалась на нём.
    /// </summary>
    public static partial class FxPrefabBuilder
    {
        /// <summary>Пыль: тёплый светло-серый (концепт «Dust Mid/Gray»).</summary>
        private static readonly Color DustColor = new Color(0.88f, 0.84f, 0.8f, 0.9f);

        /// <summary>Нижний слой пыли плашмя на полу: темнее и теплее, чтобы облако читалось на светлом полу.</summary>
        private static readonly Color DustGroundColor = new Color(0.76f, 0.71f, 0.67f, 1f);

        /// <summary>Сколы-квадратики пыли («Chip Gray»).</summary>
        private static readonly Color ChipColor = new Color(0.5f, 0.46f, 0.44f, 1f);

        [MenuItem("ColorsAction/Build FX Prefabs (Movement only)")]
        public static void BuildMovementOnly()
        {
            BuildMovement();
            AssetDatabase.SaveAssets();
        }

        private static void BuildMovement()
        {
            MovementMaterials(out var puff, out var chip, out var smoke, out var ember, out var soft, out var dustRing);
            Save(BuildRollDust(puff, chip, false), "RollDust");
            Save(BuildRollDust(puff, chip, true), "RollDustSmall");
            Save(BuildLandDust(puff, chip, dustRing), "LandDust");
            Save(BuildRunDust(puff, chip), "RunDust");
            Save(BuildShotgunSmoke(smoke, ember, soft), "ShotgunSmoke");
            Save(BuildPoisonCloud(smoke, soft), "PoisonCloud");
            Save(BuildPoisonBubbles(soft), "PoisonBubbles");
        }

        private static void MovementMaterials(out Material puff, out Material chip, out Material smoke, out Material ember,
            out Material soft, out Material dustRing)
        {
            EnsureFolder(Root + "/Art", "Fx");
            EnsureFolder(Root + "/Resources", "Fx");

            // Клуб пыли: скруглённый квадрат с мягким краем и «мазками» шума — не круглое облако, а мягкая плашка.
            // Для toon-шейдера альфа — поле расстояния без «дыр»: шум только гнёт контур, внутри альфа растёт к центру,
            // поэтому при затухании клуб сжимается целиком, а не протирается насквозь.
            var puffTex = EnsureTexture("DustPuff", (u, v) =>
            {
                var r = SuperEllipse(u, v, 2.6f) * (0.88f + 0.24f * Mathf.PerlinNoise(u * 1.7f + 4.2f, v * 1.7f + 1.3f));
                return DistanceAlpha(0.8f - r, 0.8f);
            });
            // Скол: ромбик с гранями разной яркости (свет сверху-слева), светлая площадка в центре, чёткий край.
            var chipTex = EnsureTextureRgba("FacetChip", (u, v) => FacetedDiamond(u, v, 0.86f, 0f, 0f));
            // Дым: мягкий скруглённый квадрат, плотнее у одной грани — «гранёная» дымка; края растворяются.
            var smokeTex = EnsureTextureRgba("SmokePuff", (u, v) =>
            {
                var r = SuperEllipse(u, v, 4f) * (0.92f + 0.16f * Mathf.PerlinNoise(u * 2f + 11f, v * 2f + 5f));
                var facet = u + v > 0.1f ? 1f : 0.82f; // светлая и теневая половины по диагонали — «гранёный» клуб
                return new Color(facet, facet, facet, DistanceAlpha(0.82f - r, 0.82f));
            });
            var dot = EnsureTexture("SoftDot", (u, v) =>
            {
                var d = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v));
                return Mathf.Sqrt(d * d * (3f - 2f * d));
            });
            var ring = EnsureTexture("SoftRing", (u, v) =>
            {
                // Мягкое кольцо пыли: плотнее у внешнего края, внутрь растворяется.
                var r = Mathf.Sqrt(u * u + v * v);
                return SmoothStep(1f, 0.82f, r) * SmoothStep(0.35f, 0.85f, r);
            });

            puff = EnsureMaterial("FxDust", puffTex, Color.white);
            chip = EnsureMaterial("FxChip", chipTex, Color.white);
            smoke = EnsureMaterial("FxSmoke", smokeTex, Color.white);
            ember = EnsureMaterial("FxEmber", chipTex, new Color(2.6f, 2.6f, 2.6f, 1f));
            soft = EnsureMaterial("FxSoft", dot, new Color(1.6f, 1.6f, 1.6f, 1f));
            dustRing = EnsureMaterial("FxDustRing", ring, Color.white);
        }

        // ------------------------------------------------------------------ перекат

        /// <summary>
        /// Пыль касания земли при перекате. Ось эффекта (+Z) — направление переката: клубы расходятся полукругом
        /// назад и в стороны низко над полом, сколы подлетают вверх-назад. <paramref name="small"/> — второе касание
        /// («ноги»): облачко ~65% от первого, меньше сколов.
        /// </summary>
        private static GameObject BuildRollDust(Material puff, Material chip, bool small)
        {
            var k = small ? 0.65f : 1f;
            var go = new GameObject(small ? "RollDustSmall" : "RollDust");
            var puffs = go.AddComponent<ParticleSystem>();
            Setup(puffs, puff, loop: false, unscaled: false, maxParticles: 8);
            var main = puffs.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.65f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.5f * k, 0.8f * k);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f * k, 2.4f * k);
            main.startColor = DustColor;
            RandomRoll(main);
            BurstRange(puffs, small ? 3 : 4, small ? 4 : 6);
            GroundArc(puffs, 0.42f, 200f); // от кромки куба (0.8), иначе пыль прячется под ним
            Drag(puffs, 4f);
            Rise(puffs, 0.25f, 0.55f);
            Spin(puffs, 1.2f);
            SizeOverLifetime(puffs, new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.35f, 1f), new Keyframe(1f, 1.3f)));
            ColorOverLifetime(puffs, FadeInOut(0.1f, 0.45f, 0.7f));
            puffs.transform.localPosition = Vector3.up * 0.1f;
            GroundPuffs(go, puff, DustGroundColor, small ? 3 : 4, small ? 4 : 5, 0.75f * k, 1.05f * k, 1.2f * k, 2f * k, 0.42f, 200f);

            var chips = Child(go, "Chips");
            Setup(chips, chip, loop: false, unscaled: false, maxParticles: 10);
            main = chips.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.55f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f * Mathf.Sqrt(k), 0.16f * Mathf.Sqrt(k));
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f * k, 3.2f * k);
            main.startColor = ChipColor;
            main.gravityModifier = 1.6f;
            RandomRoll(main);
            BurstRange(chips, small ? 4 : 5, small ? 6 : 8);
            Cone(chips, 55f, 0.4f, new Vector3(-40f, 180f, 0f)); // вверх-назад, от кромки куба
            Spin(chips, 7f);
            SizeOverLifetime(chips, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.7f, 1f), new Keyframe(1f, 0.2f)));
            ColorOverLifetime(chips, Fade(1f, 1f, 0f));
            chips.transform.localPosition = Vector3.up * 0.06f;
            return go;
        }

        // ------------------------------------------------------------------ приземление

        /// <summary>
        /// Приземление (одно на любую высоту — «тяжёлое» по просьбе пользователя такое же): мягкое кольцо пыли по полу
        /// радиусом около клетки, клубы расходятся низко во все стороны, 4 скола подскакивают и падают обратно.
        /// </summary>
        private static GameObject BuildLandDust(Material puff, Material chip, Material dustRing)
        {
            var warm = new Color(0.9f, 0.85f, 0.78f, 0.95f);
            var go = new GameObject("LandDust");
            var ring = go.AddComponent<ParticleSystem>();
            Setup(ring, dustRing, loop: false, unscaled: false, maxParticles: 2);
            var main = ring.main;
            main.startLifetime = 0.42f;
            main.startSize = 2.5f;
            main.startSpeed = 0f;
            main.startColor = new Color(0.8f, 0.74f, 0.68f, 0.6f);
            Burst(ring, 1);
            SizeOverLifetime(ring, new AnimationCurve(new Keyframe(0f, 0.35f, 0f, 2.5f), new Keyframe(0.6f, 0.95f), new Keyframe(1f, 1f)));
            ColorOverLifetime(ring, Fade(1f, 0.7f, 0f));
            Flat(ring);
            ring.transform.localPosition = Vector3.up * 0.04f;

            var puffs = Child(go, "Puffs");
            Setup(puffs, puff, loop: false, unscaled: false, maxParticles: 12);
            main = puffs.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.42f, 0.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 0.75f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.4f, 3.2f);
            main.startColor = new Color(warm.r, warm.g, warm.b, 0.75f);
            RandomRoll(main);
            Burst(puffs, 6);
            GroundArc(puffs, 0.45f, 360f);
            var shape = puffs.shape;
            shape.arcMode = ParticleSystemShapeMultiModeValue.BurstSpread;
            Drag(puffs, 6f);
            Rise(puffs, 0.15f, 0.4f);
            Spin(puffs, 1f);
            SizeOverLifetime(puffs, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.4f, 1f), new Keyframe(1f, 1.3f)));
            ColorOverLifetime(puffs, FadeInOut(0.08f, 0.45f, 0.75f));
            puffs.transform.localPosition = Vector3.up * 0.1f;
            GroundPuffs(go, puff, new Color(0.8f, 0.74f, 0.68f, 1f), 10, 10, 0.8f, 1.1f, 2f, 2.8f, 0.45f, 360f);

            var chunks = Child(go, "Chunks");
            Setup(chunks, chip, loop: false, unscaled: false, maxParticles: 6);
            main = chunks.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.55f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.15f, 0.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.6f, 3.4f);
            main.startColor = new Color(0.62f, 0.53f, 0.45f, 1f);
            main.gravityModifier = 2.4f;
            RandomRoll(main);
            Burst(chunks, 4);
            Cone(chunks, 38f, 0.45f, new Vector3(-90f, 0f, 0f));
            var cs = chunks.shape;
            cs.arcMode = ParticleSystemShapeMultiModeValue.BurstSpread;
            Spin(chunks, 6f);
            SizeOverLifetime(chunks, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.75f, 1f), new Keyframe(1f, 0.2f)));
            ColorOverLifetime(chunks, Fade(1f, 1f, 0f));
            chunks.transform.localPosition = Vector3.up * 0.08f;
            return go;
        }

        // ------------------------------------------------------------------ бег

        /// <summary>
        /// Пыль бега: на каждый шаг 1–2 крошечных скола и едва заметный клуб из-под задней кромки, чуть вверх-назад,
        /// живут ~0.3 с. Ось эффекта (+Z) — направление бега. Без шлейфа и линий скорости.
        /// </summary>
        private static GameObject BuildRunDust(Material puff, Material chip)
        {
            var go = new GameObject("RunDust");
            var chips = go.AddComponent<ParticleSystem>();
            Setup(chips, chip, loop: false, unscaled: false, maxParticles: 4);
            var main = chips.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.26f, 0.34f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.12f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.7f, 1.1f);
            main.startColor = new Color(0.55f, 0.51f, 0.49f, 1f);
            main.gravityModifier = 0.4f;
            RandomRoll(main);
            BurstRange(chips, 1, 2);
            Cone(chips, 25f, 0.12f, new Vector3(-35f, 180f, 0f));
            Spin(chips, 5f);
            ColorOverLifetime(chips, Fade(1f, 0.9f, 0f));
            chips.transform.localPosition = Vector3.up * 0.05f;

            var haze = Child(go, "Haze");
            Setup(haze, puff, loop: false, unscaled: false, maxParticles: 2);
            main = haze.main;
            main.startLifetime = 0.3f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.3f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 0.5f);
            main.startColor = new Color(DustGroundColor.r, DustGroundColor.g, DustGroundColor.b, 0.45f);
            RandomRoll(main);
            Burst(haze, 1);
            Cone(haze, 20f, 0.05f, new Vector3(-25f, 180f, 0f));
            SizeOverLifetime(haze, Curve(0.7f, 1.3f));
            ColorOverLifetime(haze, FadeInOut(0.15f, 0.4f, 0.8f));
            haze.transform.localPosition = Vector3.up * 0.08f;
            return go;
        }

        // ------------------------------------------------------------------ дым дробовика

        /// <summary>
        /// Дым после выстрела: 4–6 полупрозрачных гранёных клубов вылетают из раструба вперёд-вверх (≈30°), растут
        /// в 1.6–2.4 раза за секунду, медленно вращаются и тают; у дула — тёплый жар, 1–2 оранжевых уголька.
        /// Ось эффекта (+Z) — направление выстрела. Дым нейтрально-серый: не спорит с красным дробовиком.
        /// </summary>
        private static GameObject BuildShotgunSmoke(Material smoke, Material ember, Material soft)
        {
            var go = new GameObject("ShotgunSmoke");
            var puffs = go.AddComponent<ParticleSystem>();
            Setup(puffs, smoke, loop: false, unscaled: false, maxParticles: 8);
            var main = puffs.main;
            main.duration = 1.2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.85f, 1.1f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.46f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.9f, 1.9f);
            main.startColor = new Color(0.8f, 0.78f, 0.8f, 0.9f);
            RandomRoll(main);
            var e = puffs.emission;
            e.enabled = true;
            e.rateOverTime = 0f;
            e.SetBursts(new[]
            {
                new ParticleSystem.Burst(0f, (short)2, (short)2),
                new ParticleSystem.Burst(0.06f, (short)1, (short)2),
                new ParticleSystem.Burst(0.14f, (short)1, (short)2),
            });
            Cone(puffs, 20f, 0.04f, new Vector3(-30f, 0f, 0f)); // вперёд и вверх
            Drag(puffs, 2.2f);
            Rise(puffs, 0.2f, 0.35f);
            Spin(puffs, 0.9f);
            SizeOverLifetime(puffs, new AnimationCurve(new Keyframe(0f, 0.8f), new Keyframe(0.35f, 1.6f), new Keyframe(1f, 2.2f)));
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.72f, 0.72f, 0.7f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.06f), new GradientAlphaKey(0.75f, 0.35f), new GradientAlphaKey(0f, 1f) });
            ColorOverLifetime(puffs, g);

            var heat = Child(go, "Heat");
            Setup(heat, soft, loop: false, unscaled: false, maxParticles: 1);
            main = heat.main;
            main.startLifetime = 0.28f;
            main.startSize = 0.34f;
            main.startSpeed = 0f;
            main.startColor = new Color(1f, 0.62f, 0.3f, 0.55f);
            Burst(heat, 1);
            SizeOverLifetime(heat, Curve(1f, 0.6f));
            ColorOverLifetime(heat, Fade(1f, 0.6f, 0f));

            var embers = Child(go, "Embers");
            Setup(embers, ember, loop: false, unscaled: false, maxParticles: 3);
            main = embers.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 0.9f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.09f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
            main.startColor = new Color(1f, 0.62f, 0.28f, 1f);
            main.gravityModifier = -0.06f;
            RandomRoll(main);
            BurstRange(embers, 1, 2);
            Cone(embers, 30f, 0.03f, new Vector3(-35f, 0f, 0f));
            Drag(embers, 1.5f);
            Spin(embers, 4f);
            ColorOverLifetime(embers, Fade(1f, 1f, 0f));
            return go;
        }

        /// <summary>
        /// Взрыв яда (кинжалы): клубы дыма разлетаются шаром от врага и медленно оседают, в центре — короткая вспышка.
        /// Цвета белые — красит <see cref="ColorsAction.Unity.ParticleFx.Tint"/> (зелёный яда).
        /// </summary>
        private static GameObject BuildPoisonCloud(Material smoke, Material soft)
        {
            var go = new GameObject("PoisonCloud");
            var puffs = go.AddComponent<ParticleSystem>();
            Setup(puffs, smoke, loop: false, unscaled: false, maxParticles: 16);
            var main = puffs.main;
            main.duration = 1.6f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 0.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 2.8f);
            main.startColor = new Color(1f, 1f, 1f, 0.9f);
            RandomRoll(main);
            var e = puffs.emission;
            e.enabled = true;
            e.rateOverTime = 0f;
            e.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)10, (short)12), new ParticleSystem.Burst(0.08f, (short)3, (short)4) });
            var shape = puffs.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.35f;
            Drag(puffs, 3.2f);
            Rise(puffs, 0.15f, 0.35f);
            Spin(puffs, 0.8f);
            SizeOverLifetime(puffs, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.3f, 1.5f), new Keyframe(1f, 2f)));
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.75f, 0.85f, 0.7f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.05f), new GradientAlphaKey(0.8f, 0.45f), new GradientAlphaKey(0f, 1f) });
            ColorOverLifetime(puffs, g);

            var flash = Child(go, "Flash");
            Setup(flash, soft, loop: false, unscaled: false, maxParticles: 1);
            main = flash.main;
            main.startLifetime = 0.25f;
            main.startSize = 1.6f;
            main.startSpeed = 0f;
            main.startColor = new Color(1f, 1f, 1f, 0.7f);
            Burst(flash, 1);
            SizeOverLifetime(flash, Curve(0.6f, 1.3f));
            ColorOverLifetime(flash, Fade(1f, 0.5f, 0f));

            var drops = Child(go, "Drops");
            Setup(drops, soft, loop: false, unscaled: false, maxParticles: 10);
            main = drops.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.14f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.5f, 4f);
            main.startColor = Color.white;
            main.gravityModifier = 1.2f;
            BurstRange(drops, 6, 9);
            Cone(drops, 60f, 0.2f, new Vector3(-90f, 0f, 0f));
            ColorOverLifetime(drops, Fade(1f, 1f, 0f));
            return go;
        }

        /// <summary>Тик яда: пара пузырьков поднимается от врага и лопается. Красится в зелёный при запуске.</summary>
        private static GameObject BuildPoisonBubbles(Material soft)
        {
            var go = new GameObject("PoisonBubbles");
            var ps = go.AddComponent<ParticleSystem>();
            Setup(ps, soft, loop: false, unscaled: false, maxParticles: 8);
            var main = ps.main;
            main.duration = 0.8f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.34f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.1f);
            main.startColor = Color.white;
            BurstRange(ps, 4, 6);
            Cone(ps, 25f, 0.35f, new Vector3(-90f, 0f, 0f));
            SizeOverLifetime(ps, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.8f, 1.2f), new Keyframe(1f, 1.5f)));
            ColorOverLifetime(ps, Fade(1f, 0.9f, 0f));
            return go;
        }

        // ------------------------------------------------------------------ помощники

        /// <summary>
        /// Слой клубов плашмя на земле (горизонтальные billboard): с изометрической камеры они дают сплошное низкое
        /// облако у пола, а не отдельные «кружки» стоя. Расходятся по дуге <see cref="GroundArc"/>.
        /// </summary>
        private static void GroundPuffs(GameObject parent, Material puff, Color color, int min, int max, float sizeMin, float sizeMax,
            float speedMin, float speedMax, float radius, float arc)
        {
            var ps = Child(parent, "GroundPuffs");
            Setup(ps, puff, loop: false, unscaled: false, maxParticles: max + 2);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.75f);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
            main.startColor = new Color(color.r, color.g, color.b, 0.8f);
            RandomRoll(main);
            BurstRange(ps, min, max);
            GroundArc(ps, radius, arc);
            if (arc >= 360f)
            {
                var shape = ps.shape;
                shape.arcMode = ParticleSystemShapeMultiModeValue.BurstSpread;
            }

            Drag(ps, 5f);
            Spin(ps, 1f);
            SizeOverLifetime(ps, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.4f, 1f), new Keyframe(1f, 1.35f)));
            ColorOverLifetime(ps, FadeInOut(0.06f, 0.45f, 0.85f));
            ps.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            ps.transform.localPosition = Vector3.up * 0.04f;
        }

        /// <summary>Случайный поворот billboard-частицы в плоскости экрана.</summary>
        private static void RandomRoll(ParticleSystem.MainModule main)
        {
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        }

        private static void BurstRange(ParticleSystem ps, int min, int max)
        {
            var e = ps.emission;
            e.enabled = true;
            e.rateOverTime = 0f;
            e.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)min, (short)max) });
        }

        /// <summary>
        /// Дуга по земле: частицы вылетают из окружности радиуса <paramref name="radius"/> в плоскости XZ наружу.
        /// Дуга меньше 360° идёт назад (через −Z) симметрично: полукруг за спиной у направления эффекта.
        /// </summary>
        private static void GroundArc(ParticleSystem ps, float radius, float arcDegrees)
        {
            var s = ps.shape;
            s.enabled = true;
            s.shapeType = ParticleSystemShapeType.Circle;
            s.radius = radius;
            s.radiusThickness = 0f;
            s.arc = arcDegrees;
            // Круг лежит в XY; поворот −90° по X кладёт его на землю, +Y дуги уходит в −Z (назад).
            // Дуга начинается от +X: доворот по Y на половину «лишнего» сверх 180° центрирует её на −Z.
            s.rotation = new Vector3(-90f, arcDegrees >= 360f ? 0f : -(arcDegrees - 180f) * 0.5f, 0f);
        }

        private static void Cone(ParticleSystem ps, float angle, float radius, Vector3 rotation)
        {
            var s = ps.shape;
            s.enabled = true;
            s.shapeType = ParticleSystemShapeType.Cone;
            s.angle = angle;
            s.radius = radius;
            s.rotation = rotation;
        }

        /// <summary>Подъём частиц со временем (м/с, в мире).</summary>
        private static void Rise(ParticleSystem ps, float min, float max)
        {
            var v = ps.velocityOverLifetime;
            v.enabled = true;
            v.space = ParticleSystemSimulationSpace.World;
            v.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            v.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            v.y = new ParticleSystem.MinMaxCurve(min, max);
        }

        /// <summary>Вращение billboard-частиц: случайная скорость в пределах ±<paramref name="radPerSecond"/>.</summary>
        private static void Spin(ParticleSystem ps, float radPerSecond)
        {
            var r = ps.rotationOverLifetime;
            r.enabled = true;
            r.z = new ParticleSystem.MinMaxCurve(-radPerSecond, radPerSecond);
        }

        /// <summary>Частица плашмя на земле (плоскость XZ мира).</summary>
        private static void Flat(ParticleSystem ps)
        {
            var main = ps.main;
            main.startRotation3D = true;
            main.startRotationX = Mathf.PI * 0.5f;
            main.startRotationY = 0f;
            main.startRotationZ = 0f;
            ps.GetComponent<ParticleSystemRenderer>().alignment = ParticleSystemRenderSpace.World;
        }

        /// <summary>Альфа: появление за <paramref name="inEnd"/>, держится до <paramref name="holdEnd"/> на уровне <paramref name="hold"/>, к концу 0.</summary>
        private static Gradient FadeInOut(float inEnd, float holdEnd, float hold)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, inEnd), new GradientAlphaKey(hold, holdEnd), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        /// <summary>«Квадратный круг»: |u|^p + |v|^p в степени 1/p (p = 2 — круг, больше — квадрат со скруглёнными углами).</summary>
        private static float SuperEllipse(float u, float v, float p) =>
            Mathf.Pow(Mathf.Pow(Mathf.Abs(u), p) + Mathf.Pow(Mathf.Abs(v), p), 1f / p);

        /// <summary>Плавный переход: 0 при x = <paramref name="from"/>, 1 при x = <paramref name="to"/> (from может быть больше to).</summary>
        private static float SmoothStep(float from, float to, float x)
        {
            var t = Mathf.Clamp01((x - from) / (to - from));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Гранёный ромб размером <paramref name="size"/> (−1..1): четыре грани с разной яркостью (свет сверху-слева),
        /// светлая площадка в центре, сглаженный край; <paramref name="glowWidth"/> > 0 — мягкий ореол вокруг
        /// альфой <paramref name="glowAlpha"/>.
        /// </summary>
        private static Color FacetedDiamond(float u, float v, float size, float glowWidth, float glowAlpha)
        {
            var d = Mathf.Abs(u) + Mathf.Abs(v);
            float shade;
            if (d < size * 0.38f)
                shade = 1f; // площадка
            else if (v >= 0f)
                shade = u <= 0f ? 0.97f : 0.86f; // верх: левая грань светлее
            else
                shade = u <= 0f ? 0.78f : 0.68f;
            return new Color(shade, shade, shade, DistanceAlpha(size - d, size * 0.7f));
        }

        /// <summary>
        /// Альфа-поле расстояния для toon-шейдера (ColorsAction/ParticleToon): ровно 0.5 на контуре формы, к центру растёт
        /// до 1 (порог выше 0.5 «съедает» форму к центру при затухании), снаружи за пару пикселей падает до 0.
        /// <paramref name="inside"/> — расстояние внутрь от контура (минус — снаружи).
        /// </summary>
        private static float DistanceAlpha(float inside, float depth) =>
            inside >= 0f ? 0.5f + 0.5f * Mathf.Clamp01(inside / Mathf.Max(0.001f, depth)) : 0.5f * Mathf.Clamp01(1f + inside / 0.05f);

        // ------------------------------------------------------------------ toon-шейдер

        private const string ToonShader = "ColorsAction/ParticleToon";

        /// <summary>
        /// Настройки toon-шейдера по материалу (имя → порог формы, съедание, ступени и тон ядра). Материалы, которых нет
        /// в списке, получают значения по умолчанию: порог 0.5, затухание съеданием, светлое ядро.
        /// </summary>
        private static void ToonParams(Material m)
        {
            float cutoff = 0.5f, dissolve = 1f, opacity = 1f, bands = 0f, coreTint = 1.3f, coreBand = 0.22f, edgeBand = 0f, edgeTone = 0.8f;
            switch (m.name)
            {
                case "FxDust": cutoff = 0.5f; opacity = 0.92f; coreTint = 1.12f; coreBand = 0.25f; edgeBand = 0.07f; edgeTone = 0.82f; break;
                case "FxSmoke": cutoff = 0.5f; opacity = 0.85f; coreTint = 1.1f; coreBand = 0.2f; break;
                case "FxDustRing": cutoff = 0.4f; opacity = 0.8f; coreTint = 1f; break;
                case "FxSoft": bands = 3f; break; // мягкие вспышки и ореолы — тремя чёткими ступенями, а не плоским диском
                case "FxStar": cutoff = 0.22f; coreTint = 1.45f; coreBand = 0.4f; break;
                case "FxMote": cutoff = 0.4f; coreTint = 1.4f; coreBand = 0.3f; break;
                case "FxTrailSoft": cutoff = 0.3f; dissolve = 0f; coreTint = 1f; break; // сплошная полоса: не «съедается» точками
                case "FxTrailRim": cutoff = 0.5f; dissolve = 0f; coreTint = 1f; break;
                case "FxTrailGlow": bands = 2f; opacity = 0.8f; break;
                case "FxRing": case "FxRingSoft": cutoff = 0.35f; coreTint = 1.2f; coreBand = 0.3f; break;
                case "FxCracks": cutoff = 0.5f; coreTint = 1.3f; coreBand = 0.25f; break;
                case "FxFloorGlow": bands = 3f; break;
                case "PickupBeam": case "ChestGlow": bands = 3f; break; // свечения предметов — ступенями
                case "FxRibbon": cutoff = 0.3f; dissolve = 0f; coreTint = 1.25f; coreBand = 0.35f; break;
                case "FxChip": case "FxShard": case "FxShardMuted": case "FxEmber": case "FxFlame": coreTint = 1.2f; coreBand = 0.32f; break;
            }

            m.SetFloat("_Cutoff", cutoff);
            m.SetFloat("_Dissolve", dissolve);
            m.SetFloat("_Opacity", opacity);
            m.SetFloat("_Bands", bands);
            m.SetFloat("_CoreTint", coreTint);
            m.SetFloat("_CoreBand", coreBand);
            m.SetFloat("_EdgeBand", edgeBand);
            m.SetFloat("_EdgeTone", edgeTone);
        }

        /// <summary>
        /// Перевести все материалы эффектов (Art/Fx, шейдер частиц) на toon-шейдер без пересборки префабов — старые
        /// эффекты (вспышки, лечение, брызги), поправленные руками, не трогаются.
        /// </summary>
        [MenuItem("ColorsAction/Build FX Prefabs (Toon materials only)")]
        public static void ApplyToonMaterials()
        {
            var particle = Shader.Find("ColorsAction/Particle");
            var toon = Shader.Find(ToonShader);
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { FxArt }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m == null || (m.shader != particle && m.shader != toon))
                    continue;
                m.shader = toon;
                ToonParams(m);
                EditorUtility.SetDirty(m);
            }

            AssetDatabase.SaveAssets();
        }

        /// <summary>Текстура с цветом и альфой по функции от координат (-1..1).</summary>
        private static Texture2D EnsureTextureRgba(string name, System.Func<float, float, Color> color, int size = 64)
        {
            var path = $"{FxArt}/{name}.png";
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var u = (x + 0.5f) / size * 2f - 1f;
                var v = (y + 0.5f) / size * 2f - 1f;
                tex.SetPixel(x, y, color(u, v));
            }

            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.alphaIsTransparency = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
    }
}
