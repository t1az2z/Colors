using System.Collections.Generic;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Усиленное свечение оружия в руке (заряд атаки): пока его поддерживают <see cref="Hold"/> каждый кадр,
    /// свечение тянется к заданному накалу, без поддержки — гаснет до обычного свечения оружия в руках.
    /// Накал светится оболочкой поверх части модели (unlit-копия её подмешей): у стрелкового оружия (<see cref="For"/>
    /// с длиной дула) — весь ствол, от металла через красный и оранжевый до белого; у клинка (<see cref="ForBlade"/>) —
    /// всё лезвие (цветные материалы <see cref="ItemVisual"/>), от цвета оружия через светлый оттенок до почти белого.
    /// Накал 1 — добела (пик заряда), на спаде кривой урона вызывающий опускает уровень — оружие «остывает».
    /// Без оболочки (модель без Read/Write) светится цветная часть через эмиссию.
    /// </summary>
    public sealed class WeaponGlow : MonoBehaviour
    {
        /// <summary>Добавка к эмиссии при уровне 1.</summary>
        private const float Boost = 3f;

        /// <summary>Накал дула: металл → красный → оранжевый → белый.</summary>
        private static readonly Color[] HeatColors =
        {
            new Color(0.36f, 0.37f, 0.42f),
            new Color(0.85f, 0.14f, 0.06f),
            new Color(1f, 0.55f, 0.18f),
            new Color(1f, 0.97f, 0.9f)
        };

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static Material shellMaterial;

        private ItemVisual visual;
        private Color color;
        private float baseGlow;
        private float target;
        private float current;
        private float heldUntil;
        private bool dirty;
        private Renderer muzzle;
        private Color[] ramp = HeatColors;
        private MaterialPropertyBlock block;

        /// <summary>Текущий накал 0..1 (для автотестов).</summary>
        public float Level => current;

        /// <summary>Цвет оболочки сейчас (для автотестов); прозрачный — оболочки нет или она погашена.</summary>
        public Color ShellColor => muzzle != null && muzzle.enabled ? Heat(Mathf.Clamp01(current)) : Color.clear;

        /// <summary>
        /// Светлый, почти белый оттенок цвета оружия: накал клинка и след заряженного удара (синий меч → светло-голубой).
        /// </summary>
        public static Color Charged(Color color, float amount = 0.72f)
        {
            var c = Color.Lerp(color, Color.white, amount);
            c.a = 1f;
            return c;
        }

        /// <param name="muzzleLength">Длина дула от переднего края модели (ствол вдоль +Z), м: больше 0 —
        /// раскаляется дуло, а не цветная часть.</param>
        public static WeaponGlow For(GameObject weapon, Color color, float baseGlow, float muzzleLength = 0f)
        {
            if (weapon == null || !weapon.TryGetComponent<ItemVisual>(out var visual))
                return null;
            if (!weapon.TryGetComponent<WeaponGlow>(out var glow))
                glow = weapon.AddComponent<WeaponGlow>();
            glow.visual = visual;
            glow.color = color;
            glow.baseGlow = baseGlow;
            if (muzzleLength > 0f && glow.muzzle == null)
                glow.muzzle = CreateShell(weapon, "MuzzleHeat", MuzzleSubmeshes(weapon, muzzleLength));
            return glow;
        }

        /// <summary>
        /// Свечение клинка: накаляется всё лезвие — цветные материалы <see cref="ItemVisual"/> (у меча — клинок),
        /// от цвета оружия к почти белому <see cref="Charged"/>.
        /// </summary>
        public static WeaponGlow ForBlade(GameObject weapon, Color color, float baseGlow)
        {
            var glow = For(weapon, color, baseGlow);
            if (glow == null)
                return null;
            if (glow.muzzle == null)
                glow.muzzle = CreateShell(weapon, "BladeGlow", glow.visual.ColoredMaterialIndices);
            if (glow.ramp == HeatColors || glow.ramp[0] != color)
            {
                var pale = Charged(color);
                glow.ramp = new[] { color, Color.Lerp(color, pale, 0.55f), pale, Charged(color, 0.92f) };
            }
            return glow;
        }

        /// <summary>Держать накал <paramref name="level"/> (0..1, 1 — добела) в этом кадре.</summary>
        public void Hold(float level)
        {
            target = Mathf.Clamp01(level);
            heldUntil = Time.time + 0.05f;
        }

        /// <summary>Мгновенная вспышка до уровня 1, дальше гаснет сама.</summary>
        public void Flash()
        {
            current = 1f;
            dirty = true;
        }

        private void LateUpdate()
        {
            if (Time.time > heldUntil)
                target = 0f;
            var next = Mathf.MoveTowards(current, target, (target > current ? 6f : 5f) * Time.deltaTime);
            if (!dirty && Mathf.Approximately(next, current))
                return;
            current = next;
            dirty = false;
            if (muzzle != null)
                UpdateMuzzle();
            else if (visual != null)
                visual.SetColor(color, baseGlow + current * Boost);
        }

        private void UpdateMuzzle()
        {
            var on = current > 0.01f;
            if (muzzle.enabled != on)
                muzzle.enabled = on;
            if (!on)
                return;
            block ??= new MaterialPropertyBlock();
            block.SetColor(BaseColorId, Heat(Mathf.Clamp01(current)));
            muzzle.SetPropertyBlock(block);
        }

        private Color Heat(float t)
        {
            var x = t * (ramp.Length - 1);
            var i = Mathf.Min((int)x, ramp.Length - 2);
            return Color.Lerp(ramp[i], ramp[i + 1], x - i);
        }

        /// <summary>
        /// Подмеши (материалы), которые доходят до зоны <paramref name="length"/> от переднего края модели (ствол вдоль +Z):
        /// весь металлический ствол, а не только его конец.
        /// </summary>
        private static int[] MuzzleSubmeshes(GameObject weapon, float length)
        {
            var filter = weapon.GetComponentInChildren<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || !mesh.isReadable)
                return null;
            var vertices = mesh.vertices;
            var front = float.MinValue;
            foreach (var v in vertices)
                front = Mathf.Max(front, v.z);
            var from = front - length;
            var result = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
                foreach (var index in mesh.GetTriangles(s))
                    if (vertices[index].z >= from)
                    {
                        result.Add(s);
                        break;
                    }

            return result.ToArray();
        }

        /// <summary>
        /// Светящаяся оболочка поверх модели: копия подмешей <paramref name="submeshes"/>, чуть раздутая по нормалям,
        /// чтобы не мерцать с оригиналом. Неотображаемая модель (меш без Read/Write) — null, тогда светится цветная
        /// часть, как у остального оружия.
        /// </summary>
        private static Renderer CreateShell(GameObject weapon, string name, int[] submeshes)
        {
            var filter = weapon.GetComponentInChildren<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null || !mesh.isReadable || submeshes == null || submeshes.Length == 0)
                return null;
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var triangles = new List<int>();
            foreach (var s in submeshes)
                if (s >= 0 && s < mesh.subMeshCount)
                    triangles.AddRange(mesh.GetTriangles(s));

            var heatVertices = new List<Vector3>();
            var heatTriangles = new List<int>();
            var map = new Dictionary<int, int>();
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                for (int k = 0; k < 3; k++)
                {
                    var index = triangles[i + k];
                    if (!map.TryGetValue(index, out var n))
                    {
                        n = heatVertices.Count;
                        map[index] = n;
                        var push = index < normals.Length ? normals[index] * 0.008f : Vector3.zero;
                        heatVertices.Add(vertices[index] + push);
                    }

                    heatTriangles.Add(n);
                }
            }

            if (heatTriangles.Count == 0)
                return null;
            var heat = new Mesh { name = name };
            heat.SetVertices(heatVertices);
            heat.SetTriangles(heatTriangles, 0);
            heat.RecalculateNormals();
            heat.RecalculateBounds();

            var go = new GameObject(name);
            go.layer = filter.gameObject.layer;
            go.transform.SetParent(filter.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = heat;
            var renderer = go.AddComponent<MeshRenderer>();
            if (shellMaterial == null)
                shellMaterial = new Material(CurvedWorld.FindUnlit()) { name = "WeaponGlowShell (runtime)" };
            renderer.sharedMaterial = shellMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            return renderer;
        }
    }
}
