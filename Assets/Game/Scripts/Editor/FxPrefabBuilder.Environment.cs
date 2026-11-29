using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Эффекты окружения и врагов по концептам: костёр (слоистое пламя из гранёных «лепестков» от тёпло-белого ядра
    /// к красным кончикам, угольки, тонкий столбик дыма, тёплое пятно свечения на полу вместо настоящего света) и
    /// удар по области сильного врага (вспышка, ударная волна, светящиеся трещины, приподнятые плиты, обломки, оседающая
    /// пыль; без круга-предупреждения — решение пользователя).
    /// </summary>
    public static partial class FxPrefabBuilder
    {
        [MenuItem("ColorsAction/Build FX Prefabs (Environment only)")]
        public static void BuildEnvironmentOnly()
        {
            BuildEnvironment();
            AssetDatabase.SaveAssets();
        }

        private static void BuildEnvironment()
        {
            EnsureFolder(Root + "/Art", "Fx");
            EnsureFolder(Root + "/Resources", "Fx");
            MovementMaterials(out var puff, out var chip, out var smoke, out var ember, out var soft, out _);
            CombatMaterials(out var star, out _, out var mote, out _, out _, out _, out _);

            var flameTex = EnsureTextureRgba("FlameFacet", (u, v) => FacetedDiamond(u, v, 0.72f, 0.3f, 0.45f));
            var flame = EnsureMaterial("FxFlame", flameTex, new Color(1.5f, 1.5f, 1.5f, 1f));
            var dot = AssetDatabase.LoadAssetAtPath<Texture2D>($"{FxArt}/SoftDot.png");
            var floorGlow = EnsureMaterial("FxFloorGlow", dot, new Color(1.5f, 0.6f, 0.2f, 0.5f));
            var ringTex = EnsureTexture("Ring", (u, v) =>
            {
                var r = Mathf.Sqrt(u * u + v * v);
                var outer = Mathf.Clamp01((0.98f - r) / 0.05f);
                var inner = Mathf.Clamp01((r - 0.45f) / 0.4f);
                return outer * Mathf.Sqrt(inner);
            });
            var ring = EnsureMaterial("FxRingSoft", ringTex, new Color(1.5f, 1.5f, 1.5f, 1f));
            var crackTex = EnsureTextureRgba("GroundCracks", CrackPattern, 128);
            var cracks = EnsureMaterial("FxCracks", crackTex, new Color(1.4f, 1.4f, 1.4f, 1f));
            var plate = EnsurePlateMaterial();
            var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");

            Save(BuildCampfire(flame, soft, ember, smoke, floorGlow), "Campfire");
            Save(BuildEliteSlam(star, mote, ring, cracks, plate, chip, puff, cube), "EliteSlam");
        }

        // ------------------------------------------------------------------ костёр

        /// <summary>
        /// Костёр (цикл, частицы в локальном пространстве — костёр стоит на месте): «Flames» — гранёные лепестки
        /// пламени поднимаются и сужаются кверху, цвет по жизни тёпло-белый → жёлтый → оранжевый → красный;
        /// «CoreWhite» — мягкое ядро у основания; «Embers» — угольки по дуге вверх; «SmokeWhite» — тонкий столбик
        /// полупрозрачных квадратов, растворяется на высоте 2–3 клеток с лёгким сносом вбок; «FloorGlow» — тёплое
        /// пятно на полу (квад, дешевле настоящего света). Дыхание и вспышку отдыха делает <see cref="Bonfire"/>.
        /// Суффикс «White» — систему не перекрашивает <see cref="ParticleFx"/> (в игре костёр не красится).
        /// </summary>
        /// <summary>Скорость симуляции частиц костра: меньше 1 — огонь течёт медленнее и плавнее.</summary>
        private const float CampfireSimulationSpeed = 0.5f;

        private static GameObject BuildCampfire(Material flame, Material soft, Material ember, Material smoke, Material floorGlow)
        {
            var go = new GameObject("Campfire");
            var flames = go.AddComponent<ParticleSystem>();
            Setup(flames, flame, loop: true, unscaled: false, maxParticles: 32);
            Local(flames);
            var main = flames.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.7f, 1f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.4f, 0.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 0.75f);
            main.gravityModifier = -0.28f;
            main.startRotation = new ParticleSystem.MinMaxCurve(-0.35f, 0.35f);
            main.prewarm = true;
            Emission(flames, 30f);
            Cone(flames, 6f, 0.16f, new Vector3(-90f, 0f, 0f));
            Spin(flames, 1.2f);
            SizeOverLifetime(flames, new AnimationCurve(new Keyframe(0f, 0.7f), new Keyframe(0.15f, 1f), new Keyframe(1f, 0.15f)));
            var fire = new Gradient();
            fire.SetKeys(new[]
                {
                    new GradientColorKey(new Color(1f, 0.95f, 0.75f), 0f), new GradientColorKey(new Color(1f, 0.78f, 0.25f), 0.2f),
                    new GradientColorKey(new Color(1f, 0.5f, 0.14f), 0.5f), new GradientColorKey(new Color(0.9f, 0.2f, 0.08f), 0.85f),
                },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.95f, 0.6f), new GradientAlphaKey(0f, 1f) });
            ColorOverLifetime(flames, fire);
            flames.transform.localPosition = Vector3.up * 0.14f;

            var core = Child(go, "CoreWhite");
            Setup(core, soft, loop: true, unscaled: false, maxParticles: 4);
            Local(core);
            main = core.main;
            main.startLifetime = 0.6f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 0.62f);
            main.startSpeed = 0f;
            main.startColor = new Color(1f, 0.82f, 0.5f, 0.55f);
            main.prewarm = true;
            Emission(core, 5f);
            SizeOverLifetime(core, new AnimationCurve(new Keyframe(0f, 0.85f), new Keyframe(0.5f, 1f), new Keyframe(1f, 0.85f)));
            ColorOverLifetime(core, FadeInOut(0.3f, 0.7f, 1f));
            core.transform.localPosition = Vector3.up * 0.24f;

            var embers = Child(go, "EmbersWhite");
            Setup(embers, ember, loop: true, unscaled: false, maxParticles: 8);
            Local(embers);
            main = embers.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1f, 1.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.07f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.7f, 1.2f);
            main.startColor = new Color(1f, 0.58f, 0.22f, 1f);
            main.gravityModifier = -0.02f;
            main.prewarm = true;
            RandomRoll(main);
            Emission(embers, 3f);
            Cone(embers, 22f, 0.12f, new Vector3(-90f, 0f, 0f));
            var ev = embers.velocityOverLifetime;
            ev.enabled = true;
            ev.space = ParticleSystemSimulationSpace.Local;
            ev.x = new ParticleSystem.MinMaxCurve(-0.25f, 0.25f);
            ev.y = new ParticleSystem.MinMaxCurve(0f, 0f);
            ev.z = new ParticleSystem.MinMaxCurve(-0.25f, 0.25f);
            Drag(embers, 0.6f);
            Spin(embers, 4f);
            var eg = new Gradient();
            eg.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.85f, 0.45f), 0f), new GradientColorKey(new Color(1f, 0.3f, 0.12f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
            ColorOverLifetime(embers, eg);
            embers.transform.localPosition = Vector3.up * 0.4f;

            var smokeCol = Child(go, "SmokeWhite");
            Setup(smokeCol, smoke, loop: true, unscaled: false, maxParticles: 8);
            Local(smokeCol);
            main = smokeCol.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 2.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.26f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.75f, 0.95f);
            main.startColor = new Color(0.74f, 0.68f, 0.64f, 0.6f);
            main.prewarm = true;
            RandomRoll(main);
            Emission(smokeCol, 2f);
            Cone(smokeCol, 6f, 0.06f, new Vector3(-90f, 0f, 0f));
            var sv = smokeCol.velocityOverLifetime;
            sv.enabled = true;
            sv.space = ParticleSystemSimulationSpace.Local;
            // Лёгкий ветер: столбик сносит вбок тем сильнее, чем выше.
            sv.x = new ParticleSystem.MinMaxCurve(0.35f, new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 1f)));
            sv.y = new ParticleSystem.MinMaxCurve(0f, new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 0f)));
            sv.z = new ParticleSystem.MinMaxCurve(0.05f, new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 1f)));
            Drag(smokeCol, 0.25f);
            Spin(smokeCol, 0.6f);
            SizeOverLifetime(smokeCol, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.3f, 1.3f), new Keyframe(1f, 2.5f)));
            var smokeFade = new Gradient();
            smokeFade.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.92f, 0.82f), 0f), new GradientColorKey(new Color(0.8f, 0.78f, 0.86f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.6f, 0.55f), new GradientAlphaKey(0f, 1f) });
            ColorOverLifetime(smokeCol, smokeFade);
            smokeCol.transform.localPosition = Vector3.up * 0.65f;

            // Медленный, «ленивый» огонь (атмосфера главного меню): вся симуляция костра идёт медленнее — форма и высота
            // пламени те же, но лепестки, угольки и дым плывут плавно.
            foreach (var system in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                var m = system.main;
                m.simulationSpeed = CampfireSimulationSpeed;
            }

            // Тёплое пятно на полу: квад плашмя, мерцание и вспышку отдыха задаёт Bonfire (цвет материала через блок свойств).
            var glow = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glow.name = "FloorGlow";
            Object.DestroyImmediate(glow.GetComponent<Collider>());
            glow.transform.SetParent(go.transform, false);
            glow.transform.localPosition = Vector3.up * 0.02f;
            glow.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            glow.transform.localScale = Vector3.one * 3.4f;
            var gr = glow.GetComponent<MeshRenderer>();
            gr.sharedMaterial = floorGlow;
            gr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            gr.receiveShadows = false;
            return go;
        }

        // ------------------------------------------------------------------ удар по области врага

        /// <summary>
        /// Удар по области сильного врага (концепт «AOE Attack»), рассчитан на радиус 1 (в игре масштаб — радиус удара):
        /// удар — вспышка-звезда с белым ядром, ударная волна-кольцо по земле до края зоны, светящиеся трещины,
        /// приподнятые и падающие плиты пола, гранёные обломки в цвет врага; затухание — оседающая пыль (~1 с),
        /// трещины гаснут. Цвет — цвет врага (tint); плиты, ядро и пыль не красятся (суффикс «White»). Время реальное.
        /// </summary>
        private static GameObject BuildEliteSlam(Material star, Material mote, Material ring, Material cracks, Material plate, Material chip,
            Material puff, Mesh cube)
        {
            var go = new GameObject("EliteSlam");
            var flash = go.AddComponent<ParticleSystem>();
            Setup(flash, star, loop: false, unscaled: true, maxParticles: 1);
            var main = flash.main;
            main.duration = 1.4f;
            main.startLifetime = 0.24f;
            main.startSize = 2f;
            main.startSpeed = 0f;
            Burst(flash, 1);
            SizeOverLifetime(flash, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.6f)));
            ColorOverLifetime(flash, Fade(1f, 0.8f, 0f));
            flash.transform.localPosition = Vector3.up * 0.35f;

            var core = Child(go, "CoreWhite");
            Setup(core, star, loop: false, unscaled: true, maxParticles: 1);
            main = core.main;
            main.startLifetime = 0.12f;
            main.startSize = 1.1f;
            main.startSpeed = 0f;
            main.startColor = new Color(1f, 0.97f, 0.9f, 0.85f);
            Burst(core, 1);
            SizeOverLifetime(core, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.4f)));
            ColorOverLifetime(core, Fade(1f, 0.7f, 0f));
            core.transform.localPosition = Vector3.up * 0.3f;

            var wave = Child(go, "Wave");
            Setup(wave, ring, loop: false, unscaled: true, maxParticles: 1);
            main = wave.main;
            main.startLifetime = 0.38f;
            main.startSize = 2.2f;
            main.startSpeed = 0f;
            Burst(wave, 1);
            SizeOverLifetime(wave, new AnimationCurve(new Keyframe(0f, 0.15f, 0f, 3f), new Keyframe(0.6f, 0.95f), new Keyframe(1f, 1f)));
            ColorOverLifetime(wave, Fade(1f, 0.75f, 0f));
            Flat(wave);
            wave.transform.localPosition = Vector3.up * 0.05f;

            var crack = Child(go, "Cracks");
            Setup(crack, cracks, loop: false, unscaled: true, maxParticles: 1);
            main = crack.main;
            main.startLifetime = 1.3f;
            main.startSize = 2f;
            main.startSpeed = 0f;
            Burst(crack, 1);
            SizeOverLifetime(crack, new AnimationCurve(new Keyframe(0f, 0.7f, 0f, 4f), new Keyframe(0.12f, 1f), new Keyframe(1f, 1f)));
            var cg = new Gradient();
            cg.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.75f, 0.7f, 0.72f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.3f), new GradientAlphaKey(0f, 1f) });
            ColorOverLifetime(crack, cg);
            Flat(crack);
            crack.transform.localPosition = Vector3.up * 0.03f;

            // Плиты пола: плоские кубы на освещённом материале — подлетают кольцом у центра, кувыркаются и падают.
            var plates = Child(go, "PlatesWhite");
            Setup(plates, plate, loop: false, unscaled: true, maxParticles: 12);
            main = plates.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.55f, 0.75f);
            main.startSize3D = true;
            main.startSizeX = new ParticleSystem.MinMaxCurve(0.24f, 0.34f);
            main.startSizeY = new ParticleSystem.MinMaxCurve(0.06f, 0.08f);
            main.startSizeZ = new ParticleSystem.MinMaxCurve(0.24f, 0.34f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 2.6f);
            main.gravityModifier = 2.6f;
            main.startRotation3D = true;
            main.startRotationX = main.startRotationZ = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            Burst(plates, 9);
            Cone(plates, 35f, 0.5f, new Vector3(-90f, 0f, 0f));
            var ps = plates.shape;
            ps.arcMode = ParticleSystemShapeMultiModeValue.BurstSpread;
            ps.radiusThickness = 0.25f;
            var rot = plates.rotationOverLifetime;
            rot.enabled = true;
            rot.separateAxes = true;
            rot.x = rot.z = new ParticleSystem.MinMaxCurve(-5f, 5f);
            rot.y = new ParticleSystem.MinMaxCurve(-2f, 2f);
            SizeOverLifetime(plates, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0f)));
            MeshRender(plates, cube);
            plates.transform.localPosition = Vector3.up * 0.05f;

            var debris = Child(go, "Debris");
            Setup(debris, chip, loop: false, unscaled: true, maxParticles: 14);
            main = debris.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.18f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 5f);
            main.startColor = new Color(0.95f, 0.9f, 0.9f, 1f);
            main.gravityModifier = 2.4f;
            RandomRoll(main);
            BurstRange(debris, 10, 12);
            Cone(debris, 50f, 0.25f, new Vector3(-90f, 0f, 0f));
            Spin(debris, 8f);
            SizeOverLifetime(debris, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.75f, 1f), new Keyframe(1f, 0f)));
            debris.transform.localPosition = Vector3.up * 0.1f;

            // Затухание: пыль оседает кольцом у пола и медленно тает.
            var dust = Child(go, "DustWhite");
            Setup(dust, puff, loop: false, unscaled: true, maxParticles: 18);
            main = dust.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.3f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.6f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.8f, 2.6f);
            main.startColor = new Color(0.82f, 0.78f, 0.74f, 0.6f);
            RandomRoll(main);
            Burst(dust, 16);
            GroundArc(dust, 0.4f, 360f);
            var ds = dust.shape;
            ds.arcMode = ParticleSystemShapeMultiModeValue.BurstSpread;
            Drag(dust, 3.5f);
            Rise(dust, 0.1f, 0.3f);
            Spin(dust, 0.8f);
            dust.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            SizeOverLifetime(dust, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.3f, 1f), new Keyframe(1f, 1.5f)));
            ColorOverLifetime(dust, FadeInOut(0.06f, 0.35f, 0.8f));
            dust.transform.localPosition = Vector3.up * 0.06f;

            var haze = Child(go, "HazeWhite");
            Setup(haze, puff, loop: false, unscaled: true, maxParticles: 8);
            main = haze.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.55f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 2.2f);
            main.startColor = new Color(0.84f, 0.8f, 0.76f, 0.75f);
            RandomRoll(main);
            Burst(haze, 7);
            GroundArc(haze, 0.45f, 360f);
            var hs = haze.shape;
            hs.arcMode = ParticleSystemShapeMultiModeValue.BurstSpread;
            Drag(haze, 3f);
            Rise(haze, 0.25f, 0.5f);
            Spin(haze, 0.8f);
            SizeOverLifetime(haze, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.35f, 1f), new Keyframe(1f, 1.4f)));
            ColorOverLifetime(haze, FadeInOut(0.08f, 0.4f, 0.75f));
            haze.transform.localPosition = Vector3.up * 0.15f;
            return go;
        }

        /// <summary>Материал плит пола: освещённый шейдер мира с изгибом (частицы-меши кувыркаются с тенями на гранях).</summary>
        private static Material EnsurePlateMaterial()
        {
            var path = $"{FxArt}/FxPlate.mat";
            var shader = Shader.Find("ColorsAction/Lit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader) { name = "FxPlate" };
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.shader = shader;
            mat.SetColor("_BaseColor", new Color(0.8f, 0.79f, 0.82f, 1f));
            mat.SetFloat("_Smoothness", 0.15f);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>
        /// Трещины от удара: 9 ломаных лучей из центра с ответвлениями; плотные и светлые у центра, к краю тоньше
        /// и прозрачнее. Белые (цвет — от частицы), альфа — сама трещина с мягким свечением вокруг.
        /// </summary>
        private static Color CrackPattern(float u, float v)
        {
            if (crackSegments == null)
                crackSegments = BuildCracks();
            var p = new Vector2(u, v);
            var best = 10f;
            foreach (var s in crackSegments)
            {
                var ab = s.b - s.a;
                var t = Mathf.Clamp01(Vector2.Dot(p - s.a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                var d = Vector2.Distance(p, s.a + ab * t) / s.width;
                if (d < best)
                    best = d;
            }

            var r = p.magnitude;
            var line = Mathf.Clamp01(1f - best);
            var glow = 0.35f * Mathf.Clamp01(1f - best / 3f);
            var a = Mathf.Max(line, glow) * Mathf.Clamp01((1f - r) / 0.25f);
            return new Color(1f, 1f, 1f, a);
        }

        private struct CrackSegment
        {
            public Vector2 a, b;
            public float width;
        }

        private static CrackSegment[] crackSegments;

        private static CrackSegment[] BuildCracks()
        {
            var list = new System.Collections.Generic.List<CrackSegment>();
            var random = new System.Random(7);
            float Rnd(float min, float max) => min + (float)random.NextDouble() * (max - min);
            const int rays = 9;
            for (int i = 0; i < rays; i++)
            {
                var angle = i * Mathf.PI * 2f / rays + Rnd(-0.25f, 0.25f);
                var p = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * 0.08f;
                var length = Rnd(0.6f, 0.9f);
                var steps = 6;
                for (int k = 0; k < steps; k++)
                {
                    angle += Rnd(-0.45f, 0.45f);
                    var next = p + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (length / steps);
                    var w = Mathf.Lerp(0.035f, 0.012f, k / (float)steps);
                    list.Add(new CrackSegment { a = p, b = next, width = w });
                    if (k == 2 || (k == 4 && i % 2 == 0))
                    {
                        // Ответвление.
                        var ba = angle + (random.NextDouble() < 0.5 ? 0.8f : -0.8f);
                        list.Add(new CrackSegment { a = next, b = next + new Vector2(Mathf.Cos(ba), Mathf.Sin(ba)) * Rnd(0.1f, 0.2f), width = w * 0.7f });
                    }

                    p = next;
                }
            }

            return list.ToArray();
        }
    }
}
