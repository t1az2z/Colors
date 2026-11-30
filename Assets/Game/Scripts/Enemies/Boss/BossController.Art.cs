using System.Collections.Generic;
using ColorsAction.Combat;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Вид босса из <see cref="BossArt"/> (этап 2): каменное тело и кулаки с трещинами по здоровью (зелёный свет в трещинах,
    /// GDD: «из них проглядывает зелёный свет»), сколы — оболочка вдавливается, под ней проступает зелёное ядро; глаза —
    /// спираль в стане (референс 2); груда камней на спящем боссе разлетается, когда он встаёт; ромб с огранкой,
    /// трещинами и отваливающимися уголками; кольцо янтарных осколков и зелёные шлейфы на раскрутке (референс 3);
    /// взрыв ромба. Без ассета вида всё это пропускается — босс из серых кубов.
    /// </summary>
    public sealed partial class BossController
    {
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        /// <summary>Здоровье на весь бой, ниже которого на теле появляется очередной скол (углы — <see cref="BodyChipCorners"/>).</summary>
        private static readonly float[] BodyChipAt = { 0.85f, 0.7f, 0.58f };

        private static readonly Vector3[] BodyChipCorners =
        {
            new Vector3(0.5f, 1f, -0.5f), new Vector3(-0.5f, 1f, 0.5f), new Vector3(-0.5f, 0f, -0.5f)
        };

        private static readonly Vector3[] FistChipCorners = { new Vector3(-0.5f, 0.82f, 0.5f), new Vector3(0.42f, 0f, 0.5f) };

        /// <summary>Уголки ромба отваливаются по очереди: сначала по экватору, потом низ; верхний держится до взрыва.</summary>
        private static readonly int[] TipOrder = { 2, 4, 3, 5, 1 };

        private static readonly float[] TipBreakAt = { 0.85f, 0.7f, 0.55f, 0.4f, 0.25f };

        private BossArt art;
        private int bodyStage = -1;
        private int bodyChips;
        private bool eyesStunned;
        private MaterialPropertyBlock eyeBlock;

        private Renderer[] crystalTips;
        private GameObject[] crystalCracks;
        private int crystalStage;
        private int tipsBroken;
        private float crystalStartHealth = 1f;

        private readonly List<Rock> rocks = new List<Rock>();
        private Transform pile;
        private readonly List<Transform> swooshes = new List<Transform>();

        private sealed class Rock
        {
            public Transform T;
            public Rigidbody Body;
            public Collider Box;
            public Vector3 Home;
            public Quaternion HomeRotation;
            public float Scale;

            /// <summary>Время с разлёта; меньше нуля — лежит на спящем боссе.</summary>
            public float Life;
        }

        private bool HasArt => art != null;

        /// <summary>
        /// Цвет камня поверх текстуры: тело — сама текстура (серо-сиреневый камень), кулаки — цвет рук палитры, усиленный,
        /// чтобы оранжевый не тонул в тёмной текстуре.
        /// </summary>
        private Color StoneTint(bool fist) => fist ? handColor * 1.5f : Color.white;

        // ------------------------------------------------------------------ сборка

        /// <summary>Ассет вида; без него (или неполный) — серые кубы этапа 1.</summary>
        private void LoadArt()
        {
            art = BossArt.Instance;
            if (art != null && !art.HasBody)
            {
                Debug.LogWarning("[Boss] BossArt has no body meshes/materials — greybox. Run ColorsAction/Art/Build Boss Art.");
                art = null;
            }

            if (art == null)
                return;
            stoneMaterial = Glowing(art.Stone);
            coreMaterial = Glowing(art.Core);
            // Вторая стадия светится ярко (Bosses.json crystal.glow/edgeGlow/shardGlow): копии материалов, ассеты не меняются.
            var c = config.Crystal;
            // Свет — чистый тон цвета (насыщенность и яркость 100 %): с белым светом сцены bloom иначе выбеливает в пастель.
            crystalMaterial = art.Crystal != null ? GlowCopy(art.Crystal, art.Crystal.color, Pure(art.Crystal.color) * c.Glow, " (Bright)") : null;
            crystalEdgeMaterial = art.CrystalGlow != null ? BrightCopy(art.CrystalGlow, c.EdgeGlow) : null;
            shardMaterial = art.Shard != null ? GlowCopy(art.Shard, art.Shard.color * 0.6f, Pure(art.Shard.color) * c.ShardGlow, " (Bright)") : null;
            bodyMesh = art.Body;
            bodyMaterials = new[] { stoneMaterial, art.Eyes, coreMaterial, art.Brow };
            eyeBlock = new MaterialPropertyBlock();
        }

        private static readonly Dictionary<Material, Material> GlowCopies = new Dictionary<Material, Material>();

        private Material stoneMaterial;
        private Material coreMaterial;
        private Material crystalMaterial;
        private Material crystalEdgeMaterial;
        private Material shardMaterial;
        private readonly List<Material> ownMaterials = new List<Material>();

        /// <summary>Янтарный осколок кольца и залпа: светящаяся копия материала из ассета (или null — вида нет).</summary>
        public Material ShardMaterial => shardMaterial;

        /// <summary>Чистый тон цвета: та же краска, насыщенность и яркость 100 %.</summary>
        public static Color Pure(Color color)
        {
            Color.RGBToHSV(color, out var h, out _, out _);
            return Color.HSVToRGB(h, 1f, 1f);
        }

        /// <summary>Копия материала с цветом <paramref name="baseColor"/> и своим светом <paramref name="emission"/> (HDR): ассет не меняется.</summary>
        private Material GlowCopy(Material source, Color baseColor, Color emission, string suffix)
        {
            var m = new Material(source) { name = source.name + suffix };
            if (m.HasProperty(BaseColorId))
                m.SetColor(BaseColorId, baseColor);
            m.color = baseColor;
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            m.SetColor(EmissionColorId, emission);
            ownMaterials.Add(m);
            return m;
        }

        /// <summary>Копия неосвещённого светящегося материала с цветом ярче в <paramref name="factor"/> раз (HDR).</summary>
        private Material BrightCopy(Material source, float factor)
        {
            var m = new Material(source) { name = source.name + " (Bright)" };
            var color = m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : m.color;
            color = new Color(color.r * factor, color.g * factor, color.b * factor, color.a);
            if (m.HasProperty(BaseColorId))
                m.SetColor(BaseColorId, color);
            m.color = color;
            ownMaterials.Add(m);
            return m;
        }

        private void DestroyOwnMaterials()
        {
            foreach (var m in ownMaterials)
                if (m != null)
                    Destroy(m);
            ownMaterials.Clear();
        }

        /// <summary>
        /// Материал со светом (трещины, ядро, ромб): без keyword _EMISSION свет из MaterialPropertyBlock не рисуется.
        /// Ассет может потерять keyword при пересохранении — тогда берётся копия с включённым keyword, ассет не меняется.
        /// </summary>
        private static Material Glowing(Material source)
        {
            if (source == null || source.IsKeywordEnabled("_EMISSION"))
                return source;
            if (!GlowCopies.TryGetValue(source, out var copy) || copy == null)
            {
                copy = new Material(source) { name = source.name + " (Glow)" };
                copy.EnableKeyword("_EMISSION");
                copy.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                GlowCopies[source] = copy;
            }

            return copy;
        }

        /// <summary>Меш кулака: из ассета (с деформацией и сколами) или серый куб.</summary>
        private void BuildHandMesh(HandView h)
        {
            var go = new GameObject("Mesh");
            go.layer = gameObject.layer;
            go.transform.SetParent(h.T, false);
            if (HasArt)
            {
                // Начало меша — центр низа; правый кулак — зеркальный (большой палец к телу).
                go.transform.localPosition = new Vector3(0f, -0.5f * H, 0f);
                go.transform.localScale = new Vector3(H * (h.Index == 0 ? 1f : -1f), H, H);
                go.AddComponent<MeshFilter>().sharedMesh = art.Fist;
                h.R = go.AddComponent<MeshRenderer>();
                h.R.sharedMaterials = new[] { stoneMaterial, coreMaterial };
                h.Deformer = go.AddComponent<CubeDeformer>();
                h.Deformer.Configure(220f, 10f);
            }
            else
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.AddComponent<MeshFilter>().sharedMesh = cube.GetComponent<MeshFilter>().sharedMesh;
                Destroy(cube);
                go.transform.localScale = Vector3.one * H;
                h.R = go.AddComponent<MeshRenderer>();
                h.R.sharedMaterial = LitMaterial("BossHand (runtime)", handColor, false);
            }

            h.Mesh = go.transform;
        }

        /// <summary>Ромб из ассета: ядро, шесть уголков, трещины (выключены до своей стадии).</summary>
        private bool BuildArtCrystal(Transform view)
        {
            if (!HasArt || !art.HasCrystal)
                return false;
            view.gameObject.AddComponent<MeshFilter>().sharedMesh = art.CrystalCore;
            crystalRenderer = view.gameObject.AddComponent<MeshRenderer>();
            crystalRenderer.sharedMaterials = new[] { crystalMaterial, crystalEdgeMaterial, art.CrystalCap };
            crystalTips = new Renderer[art.CrystalTips.Length];
            for (int i = 0; i < art.CrystalTips.Length; i++)
            {
                if (art.CrystalTips[i] == null)
                    continue;
                var tip = new GameObject("Tip" + i);
                tip.layer = gameObject.layer;
                tip.transform.SetParent(view, false);
                tip.AddComponent<MeshFilter>().sharedMesh = art.CrystalTips[i];
                crystalTips[i] = tip.AddComponent<MeshRenderer>();
                crystalTips[i].sharedMaterials = new[] { crystalMaterial, crystalEdgeMaterial, art.CrystalCap };
            }

            crystalCracks = new GameObject[art.CrystalCracks.Length];
            for (int i = 0; i < art.CrystalCracks.Length; i++)
            {
                if (art.CrystalCracks[i] == null)
                    continue;
                var crack = new GameObject("Cracks" + (i + 1));
                crack.layer = gameObject.layer;
                crack.transform.SetParent(view, false);
                crack.AddComponent<MeshFilter>().sharedMesh = art.CrystalCracks[i];
                var r = crack.AddComponent<MeshRenderer>();
                r.sharedMaterial = crystalEdgeMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                crack.SetActive(false);
                crystalCracks[i] = crack;
            }

            return true;
        }

        /// <summary>Кольцо янтарных осколков и зелёные шлейфы вокруг ромба (референс 3).</summary>
        private bool BuildArtRing(Transform ring)
        {
            if (!HasArt || art.Shard == null || art.Shards == null || art.Shards.Length == 0 || art.Shards[0] == null)
                return false;
            var rng = new System.Random(17);
            for (int i = 0; i < 9; i++)
            {
                var mesh = art.Shards[i % art.Shards.Length];
                if (mesh == null)
                    continue;
                var s = new GameObject("Shard");
                s.layer = Debris.Layer;
                s.transform.SetParent(ring, false);
                var a = i * Mathf.PI * 2f / 9f + (float)rng.NextDouble() * 0.3f;
                var r = 1.7f + (float)rng.NextDouble() * 0.5f;
                s.transform.localPosition = new Vector3(Mathf.Cos(a) * r, ((float)rng.NextDouble() - 0.5f) * 1.2f, Mathf.Sin(a) * r);
                // Осколок вытянут по касательной к кольцу, острием вперёд по вращению.
                s.transform.localRotation = Quaternion.LookRotation(new Vector3(-Mathf.Sin(a), 0.15f, Mathf.Cos(a))) *
                                            Quaternion.Euler(90f, (float)rng.NextDouble() * 360f, 0f);
                s.transform.localScale = Vector3.one * (0.45f + (float)rng.NextDouble() * 0.35f);
                s.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = s.AddComponent<MeshRenderer>();
                mr.sharedMaterial = shardMaterial;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            if (art.Swoosh != null)
            {
                for (int i = 0; i < 3; i++)
                {
                    var sw = new GameObject("Swoosh" + i);
                    sw.layer = Debris.Layer;
                    sw.transform.SetParent(ring, false);
                    sw.transform.localRotation = Quaternion.Euler(i * 18f - 18f, i * 120f, i * 11f - 10f);
                    sw.AddComponent<MeshFilter>().sharedMesh = SwooshMesh(1.55f + i * 0.25f, 0.22f, 150f);
                    var mr = sw.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = art.Swoosh;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    swooshes.Add(sw.transform);
                }
            }

            return true;
        }

        /// <summary>Лента-дуга (шлейф): u вдоль дуги (0 — хвост, 1 — голова), v поперёк; лежит в плоскости XZ.</summary>
        private static Mesh SwooshMesh(float radius, float width, float degrees)
        {
            const int segments = 24;
            var v = new List<Vector3>();
            var uv = new List<Vector2>();
            var colors = new List<Color>();
            var t = new List<int>();
            for (int i = 0; i <= segments; i++)
            {
                var u = i / (float)segments;
                var a = Mathf.Deg2Rad * degrees * u;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                // Голова ленты шире хвоста.
                var w = width * (0.35f + 0.65f * u);
                v.Add(dir * (radius - w * 0.5f));
                v.Add(dir * (radius + w * 0.5f));
                uv.Add(new Vector2(u, 0f));
                uv.Add(new Vector2(u, 1f));
                colors.Add(Color.white);
                colors.Add(Color.white);
                if (i < segments)
                {
                    var k = i * 2;
                    t.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 });
                }
            }

            var mesh = new Mesh { name = "BossSwoosh" };
            mesh.SetVertices(v);
            mesh.SetUVs(0, uv);
            mesh.SetColors(colors);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Груда камней на спящем боссе: лежат на теле и вокруг. Когда он встаёт, камни разлетаются по-настоящему
        /// (физика), падают на землю и остаются лежать, потом уходят в землю.
        /// </summary>
        private void BuildPile()
        {
            if (!HasArt || art.Rocks == null || art.Rocks.Length == 0 || art.Rocks[0] == null)
                return;
            pile = new GameObject("Pile").transform;
            pile.SetParent(transform, false);
            var rng = new System.Random(5);
            var spots = new[]
            {
                new Vector3(-0.5f, 1.55f, 0.2f), new Vector3(0.45f, 1.5f, -0.3f), new Vector3(0.1f, 1.75f, 0.5f),
                new Vector3(-1.55f, 0.35f, -0.6f), new Vector3(1.6f, 0.3f, 0.7f), new Vector3(0.5f, 0.3f, -1.5f),
                new Vector3(-0.8f, 0.3f, 1.45f), new Vector3(1.3f, 0.35f, -1.1f)
            };
            for (int i = 0; i < spots.Length; i++)
            {
                var mesh = art.Rocks[i % art.Rocks.Length];
                if (mesh == null)
                    continue;
                var go = new GameObject("Rock" + i);
                go.layer = Debris.Layer;
                go.transform.SetParent(pile, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = art.Stone;
                var block = new MaterialPropertyBlock();
                block.SetColor(BaseColorId, Color.white * (0.85f + (float)rng.NextDouble() * 0.2f));
                mr.SetPropertyBlock(block);
                var box = go.AddComponent<BoxCollider>();
                box.center = mesh.bounds.center;
                box.size = mesh.bounds.size * 0.92f;
                var body = go.AddComponent<Rigidbody>();
                body.mass = 20f;
                body.isKinematic = true;
                body.interpolation = RigidbodyInterpolation.Interpolate;
                // Камни не толкают босса и его кулаки: только мир.
                if (motorCollider != null)
                    Physics.IgnoreCollision(box, motorCollider);
                var rock = new Rock
                {
                    T = go.transform, Body = body, Box = box,
                    Home = spots[i] * (B / 2.2f),
                    HomeRotation = Quaternion.Euler((float)rng.NextDouble() * 40f - 20f, (float)rng.NextDouble() * 360f, (float)rng.NextDouble() * 40f - 20f),
                    Scale = (0.45f + (float)rng.NextDouble() * 0.35f) * (B / 2.2f)
                };
                rocks.Add(rock);
            }

            ResetPile();
        }

        private void ResetPile()
        {
            if (pile == null)
                return;
            pile.gameObject.SetActive(true);
            foreach (var r in rocks)
            {
                r.Body.isKinematic = true;
                r.Box.enabled = false;
                r.T.SetParent(pile, false);
                r.T.gameObject.SetActive(true);
                r.T.localPosition = r.Home;
                r.T.localRotation = r.HomeRotation;
                r.T.localScale = Vector3.one * r.Scale;
                r.Life = -1f;
            }
        }

        /// <summary>Босс встаёт: камни груды разлетаются в стороны и падают на землю (физика).</summary>
        private void ScatterPile()
        {
            if (pile == null)
                return;
            var rng = new System.Random(9);
            foreach (var r in rocks)
            {
                var away = r.Home;
                away.y = 0f;
                away = away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward;
                away = Facing * away;
                // Камни живут в мире сами по себе: босс встаёт и уходит, они остаются лежать.
                r.T.SetParent(null, true);
                r.Box.enabled = true;
                r.Body.isKinematic = false;
                r.Body.linearVelocity = away * (2f + (float)rng.NextDouble() * 1.5f) + Vector3.up * (2.5f + (float)rng.NextDouble() * 1.5f);
                r.Body.angularVelocity = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * 6f;
                r.Life = 0f;
            }
        }

        // ------------------------------------------------------------------ кадр

        private void UpdateArt(float dt)
        {
            if (!HasArt)
                return;
            UpdatePile(dt);

            // Трещины тела — по здоровью на весь бой (в стадии 1 его снимают в основном руки), свечение дышит.
            if (brain.Phase == 1)
            {
                var f = brain.HealthFraction;
                var stage = f > 0.8f ? 0 : f > 0.6f ? 1 : 2;
                var pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * 3f);
                ApplyStone(bodyRenderer, block, bodyStage = stage, Color.Lerp(StoneTint(false), Color.white * 1.6f, Mathf.Clamp01(bodyFlash / 0.12f) * 0.8f),
                    stage == 0 ? 0f : (stage == 1 ? 0.6f : 1f) * pulse);
                var chips = 0;
                foreach (var at in BodyChipAt)
                    if (f <= at)
                        chips++;
                if (chips != bodyChips)
                {
                    for (int i = bodyChips; i < chips; i++)
                        ChipFx(deformer, BodyChipCorners[i], bodyColor);
                    bodyChips = chips;
                    deformer.SetChips(chips > 0 ? Take(BodyChipCorners, chips) : null, 0.36f, 0);
                }

                // Глаза: в стане — спираль (референс 2), иначе обычное свечение.
                var stunned = brain.State == BossState.Stunned;
                if (stunned != eyesStunned)
                {
                    eyesStunned = stunned;
                    bodyRenderer.GetPropertyBlock(eyeBlock, 1);
                    eyeBlock.SetTexture(BaseMapId, stunned && art.EyesStun != null ? art.EyesStun : art.EyesNormal);
                    bodyRenderer.SetPropertyBlock(eyeBlock, 1);
                }

                foreach (var h in hands)
                    UpdateFistArt(h);
            }
            else
            {
                UpdateCrystalArt();
            }

            foreach (var sw in swooshes)
                sw.localRotation = Quaternion.AngleAxis(-brain.SpinSpeed * 0.9f * dt, Vector3.up) * sw.localRotation;
        }

        private void UpdateFistArt(HandView h)
        {
            if (h.Broken || h.R == null)
                return;
            var f = brain.HandFraction(h.Index);
            var stage = f > 0.66f ? 0 : f > 0.33f ? 1 : 2;
            var white = Mathf.Clamp01(h.Flash / 0.12f) * 0.8f;
            ApplyStone(h.R, h.Block, stage, Color.Lerp(StoneTint(true), Color.white * 1.6f, white), stage == 0 ? 0f : stage == 1 ? 0.55f : 0.95f);
            var chips = f <= 0.25f ? 2 : f <= 0.5f ? 1 : 0;
            if (chips != h.Chips && h.Deformer != null)
            {
                for (int i = h.Chips; i < chips; i++)
                    ChipFx(h.Deformer, FistChipCorners[i], handColor);
                h.Chips = chips;
                h.Deformer.SetChips(chips > 0 ? Take(FistChipCorners, chips) : null, 0.3f, 0);
            }
        }

        /// <summary>Камень: текстура и свечение трещин стадии, цвет (палитра + вспышка удара).</summary>
        private void ApplyStone(Renderer renderer, MaterialPropertyBlock mpb, int stage, Color tint, float glow)
        {
            stage = Mathf.Clamp(stage, 0, 2);
            renderer.GetPropertyBlock(mpb, 0);
            mpb.SetColor(BaseColorId, tint);
            if (art.StoneStages != null && stage < art.StoneStages.Length && art.StoneStages[stage] != null)
                mpb.SetTexture(BaseMapId, art.StoneStages[stage]);
            if (art.GlowStages != null && stage < art.GlowStages.Length && art.GlowStages[stage] != null)
                mpb.SetTexture(EmissionMapId, art.GlowStages[stage]);
            mpb.SetColor(EmissionColorId, art.GlowColor * glow);
            renderer.SetPropertyBlock(mpb, 0);
        }

        private void UpdateCrystalArt()
        {
            if (crystalTips == null || brain.State == BossState.Transform || brain.State == BossState.Dead)
                return;
            var f = crystalStartHealth > 0f ? brain.BodyHealth / crystalStartHealth : 1f;
            var stage = f > 0.66f ? 0 : f > 0.33f ? 1 : 2;
            if (stage != crystalStage && crystalCracks != null)
            {
                crystalStage = stage;
                for (int i = 0; i < crystalCracks.Length; i++)
                    if (crystalCracks[i] != null)
                        crystalCracks[i].SetActive(i < stage);
            }

            var broken = 0;
            foreach (var at in TipBreakAt)
                if (f <= at)
                    broken++;
            while (tipsBroken < broken && tipsBroken < TipOrder.Length)
            {
                var tip = crystalTips[TipOrder[tipsBroken]];
                tipsBroken++;
                if (tip == null || !tip.gameObject.activeSelf)
                    continue;
                // Уголок откололся: кусок летит, на ромбе остаётся светлый скол.
                var at = tip.bounds.center;
                tip.gameObject.SetActive(false);
                Burst(at, crystalColor, 6, 0.16f, 4f, 1.6f);
                ParticleFx.Play(ParticleFx.ColorHit, at, Quaternion.identity, Color.Lerp(crystalColor, Color.white, 0.4f), 1f);
            }
        }

        /// <summary>Лежат несколько секунд, потом медленно уходят в землю и пропадают.</summary>
        private void UpdatePile(float dt)
        {
            if (pile == null)
                return;
            foreach (var r in rocks)
            {
                if (r.Life < 0f || !r.T.gameObject.activeSelf)
                    continue;
                r.Life += dt;
                if (r.Life < 6f)
                    continue;
                if (!r.Body.isKinematic)
                {
                    r.Body.isKinematic = true;
                    r.Box.enabled = false;
                }

                r.T.position += Vector3.down * (0.35f * dt);
                if (r.Life > 9f)
                    r.T.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Обломки босса (<see cref="Debris.Burst"/>), которые не задевают его тело: иначе они ложились на крышку
        /// куба и зависали в воздухе, когда босс уходил. Живут дольше обычных — успевают упасть на землю.
        /// </summary>
        private List<DebrisChip> Burst(Vector3 at, Color color, int count, float size, float force, float life)
        {
            var list = Debris.Burst(at, color, count, size, force, Mathf.Max(life, 3f));
            if (motorCollider == null)
                return list;
            foreach (var chip in list)
            {
                var c = chip != null ? chip.GetComponent<Collider>() : null;
                if (c != null)
                    Physics.IgnoreCollision(c, motorCollider);
            }

            return list;
        }

        private static Vector3[] Take(Vector3[] list, int count)
        {
            var result = new Vector3[Mathf.Min(count, list.Length)];
            System.Array.Copy(list, result, result.Length);
            return result;
        }

        /// <summary>Скол: каменные крошки и зелёная вспышка у угла.</summary>
        private void ChipFx(CubeDeformer d, Vector3 corner, Color stone)
        {
            if (d == null)
                return;
            var at = d.transform.TransformPoint(corner);
            Burst(at, stone, 6, 0.12f * Mathf.Max(1f, d.transform.lossyScale.y), 4f, 1.6f);
            ParticleFx.Play(ParticleFx.ColorHit, at, Quaternion.identity, Color.Lerp(crystalColor, Color.white, 0.3f), 0.9f);
        }

        // ------------------------------------------------------------------ события

        /// <summary>Сброс вида при новом бое: сколы и трещины убраны, груда на месте, ромб целый.</summary>
        private void ResetArt()
        {
            if (!HasArt)
                return;
            bodyStage = -1;
            bodyChips = 0;
            deformer.SetChips(null, 0f);
            eyesStunned = true; // принудительно вернуть обычные глаза в следующем кадре
            foreach (var h in hands)
            {
                h.Chips = 0;
                h.Deformer?.SetChips(null, 0f);
            }

            crystalStage = -1;
            tipsBroken = 0;
            if (crystalTips != null)
                foreach (var tip in crystalTips)
                    if (tip != null)
                        tip.gameObject.SetActive(true);
            ResetPile();
        }

        /// <summary>Ромб взорвался: вспышка, зелёные и янтарные осколки, кольцо на земле, тряска.</summary>
        private void ExplodeArt(Vector3 center)
        {
            ParticleFx.Play(ParticleFx.ColorHit, center, Quaternion.identity, Color.Lerp(crystalColor, Color.white, 0.25f), 3f);
            ParticleFx.Play(ParticleFx.EliteSlam, GroundAt(center), Quaternion.identity, crystalColor, 4f);
            if (HasArt)
                Burst(center, palette.Get("yellow"), 12, 0.2f, 7f, 2.5f);
            if (playerCombat != null)
                playerCombat.Shake(1.2f);
        }
    }
}
