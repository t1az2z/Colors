using System.Collections.Generic;
using ColorsAction.Configs;
using UnityEngine;
using UnityEngine.Rendering;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Буквы Z над спящим персонажем в главном меню (<see cref="MainMenuStage"/>, позы сна). Каждая Z — пиксельная, из
    /// квадратов 5×5, повёрнута к камере; появляется над головой, поднимается, покачивается, растёт и тает. Числа —
    /// MainMenu.json → sleep.snore. <see cref="Tick"/> зовёт сцена меню каждый кадр: <c>spawn</c> — можно ли выпускать
    /// новые, <c>alpha</c> — общая прозрачность (уходит к нулю, когда персонаж встаёт).
    /// </summary>
    public sealed class SleepZs : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        /// <summary>Пиксели буквы сверху вниз (5×5).</summary>
        private static readonly string[] Glyph = { "#####", "...#.", "..#..", ".#...", "#####" };

        private static Mesh mesh;
        private static Material material;

        private sealed class Letter
        {
            public GameObject Go;
            public MeshRenderer Renderer;
            public float Age;
            public float Phase;
            public Vector3 Origin;
            public bool Alive;
        }

        private readonly List<Letter> letters = new List<Letter>();
        private MaterialPropertyBlock block;
        private MainMenuSnoreConfig config;
        private float timer;
        private int count;

        public static SleepZs Create(Transform parent, MainMenuSnoreConfig config)
        {
            var go = new GameObject("SleepZs");
            go.transform.SetParent(parent, false);
            var zs = go.AddComponent<SleepZs>();
            zs.config = config ?? new MainMenuSnoreConfig();
            return zs;
        }

        /// <summary>Сколько букв сейчас в воздухе (автотесты).</summary>
        public int Visible
        {
            get
            {
                var n = 0;
                foreach (var l in letters)
                    if (l.Alive)
                        n++;
                return n;
            }
        }

        /// <param name="head">Точка над головой, откуда вылетают буквы.</param>
        /// <param name="headDir">Куда смотрит макушка (вбок: персонаж лежит) — туда сносит буквы.</param>
        public void Tick(bool spawn, float alpha, Vector3 head, Vector3 headDir)
        {
            var dt = Time.unscaledDeltaTime;
            var c = config;
            if (spawn && c.Period > 0f)
            {
                timer -= dt;
                if (timer <= 0f)
                {
                    timer += c.Period;
                    if (timer < 0f)
                        timer = c.Period;
                    Spawn(head);
                }
            }
            else
            {
                // Первая буква — сразу, как только снова можно.
                timer = 0f;
            }

            var cam = Camera.main;
            var camRot = cam != null ? cam.transform.rotation : Quaternion.identity;
            var camRight = camRot * Vector3.right;
            block ??= new MaterialPropertyBlock();
            var life = Mathf.Max(0.1f, c.Life);
            foreach (var l in letters)
            {
                if (!l.Alive)
                    continue;
                l.Age += dt;
                var t = l.Age / life;
                if (t >= 1f)
                {
                    l.Alive = false;
                    l.Go.SetActive(false);
                    continue;
                }

                // Подъём замедляется к концу, снос к голове — плавный.
                var rise = 1f - (1f - t) * (1f - t);
                var wave = Mathf.Sin((l.Age * c.SwayRate + l.Phase) * 2f * Mathf.PI);
                var pos = l.Origin + Vector3.up * (c.Rise * rise) + headDir * (c.Drift * t) + camRight * (c.Sway * wave * Mathf.Min(1f, t * 3f));
                var size = Mathf.Lerp(c.SizeFrom, c.SizeTo, Mathf.SmoothStep(0f, 1f, t));
                var tr = l.Go.transform;
                tr.SetPositionAndRotation(pos, camRot * Quaternion.Euler(0f, 0f, -c.Tilt * wave));
                // Появление — ещё и «выпрыгивает» из точки: масштаб от нуля.
                var pop = c.FadeIn > 0f ? Mathf.Clamp01(t / c.FadeIn) : 1f;
                var popScale = 1f + 0.25f * Mathf.Sin(pop * Mathf.PI);
                tr.localScale = Vector3.one * (size * Mathf.Min(1f, pop * 1.5f) * popScale);

                var fadeIn = c.FadeIn > 0f ? Mathf.Clamp01(t / c.FadeIn) : 1f;
                var fadeOut = c.FadeOut > 0f ? Mathf.Clamp01((1f - t) / c.FadeOut) : 1f;
                var a = c.Alpha * fadeIn * fadeOut * Mathf.Clamp01(alpha);
                block.SetColor(BaseColorId, new Color(1f, 1f, 1f, a));
                l.Renderer.SetPropertyBlock(block);
            }
        }

        private void Spawn(Vector3 head)
        {
            Letter letter = null;
            foreach (var l in letters)
                if (!l.Alive)
                {
                    letter = l;
                    break;
                }

            if (letter == null)
            {
                var go = new GameObject("Z") { layer = Debris.Layer };
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = Mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = Material;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                letter = new Letter { Go = go, Renderer = r };
                letters.Add(letter);
            }

            letter.Alive = true;
            letter.Age = 0f;
            // Покачивание чередуется: соседние буквы клонятся в разные стороны.
            letter.Phase = (count++ % 2) * 0.5f + Random.Range(-0.08f, 0.08f);
            letter.Origin = head;
            letter.Go.transform.localScale = Vector3.zero;
            letter.Go.SetActive(true);
        }

        /// <summary>Убрать все буквы сразу.</summary>
        public void Clear()
        {
            foreach (var l in letters)
            {
                l.Alive = false;
                l.Go.SetActive(false);
            }

            timer = 0f;
        }

        private static Material Material
        {
            get
            {
                if (material != null)
                    return material;
                material = new Material(CurvedWorld.FindUnlit()) { name = "SleepZ (runtime)" };
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
                if (material.HasProperty(BaseColorId))
                    material.SetColor(BaseColorId, Color.white);
                return material;
            }
        }

        /// <summary>Z из квадратиков: высота буквы — 1, центр — в нуле.</summary>
        private static Mesh Mesh
        {
            get
            {
                if (mesh != null)
                    return mesh;
                var verts = new List<Vector3>();
                var tris = new List<int>();
                var rows = Glyph.Length;
                var cols = Glyph[0].Length;
                var px = 1f / rows;
                for (var y = 0; y < rows; y++)
                for (var x = 0; x < cols; x++)
                {
                    if (Glyph[y][x] != '#')
                        continue;
                    var center = new Vector3((x - (cols - 1) * 0.5f) * px, ((rows - 1) * 0.5f - y) * px, 0f);
                    AddPixel(verts, tris, center, px * 0.5f);
                }

                mesh = new Mesh { name = "SleepZ" };
                mesh.SetVertices(verts);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        /// <summary>
        /// Пиксель — квадрат лицом к камере (объект повёрнут как камера, к ней смотрит −Z). Кубик с гранями здесь не нужен:
        /// буква неосвещённая и прозрачная, грани только наложились бы друг на друга пятнами.
        /// </summary>
        private static void AddPixel(List<Vector3> verts, List<int> tris, Vector3 c, float h) =>
            AddFace(verts, tris, c, h, Vector3.back, Vector3.up);

        private static void AddFace(List<Vector3> verts, List<int> tris, Vector3 c, float h, Vector3 n, Vector3 up)
        {
            var right = Vector3.Cross(n, up);
            var o = c;
            var i = verts.Count;
            verts.Add(o + (-right - up) * h);
            verts.Add(o + (-right + up) * h);
            verts.Add(o + (right + up) * h);
            verts.Add(o + (right - up) * h);
            tris.Add(i);
            tris.Add(i + 1);
            tris.Add(i + 2);
            tris.Add(i);
            tris.Add(i + 2);
            tris.Add(i + 3);
        }
    }
}
