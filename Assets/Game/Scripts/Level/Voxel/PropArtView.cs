using System.Collections.Generic;
using ColorsAction.Configs;
using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Модели реквизита карты (деревья, камни, кусты): префаб варианта <see cref="PropConfig.AssetFor"/> из Resources
    /// (кит природы — Resources/Props/Nature, делает NatureKitBuilder), вписанный в коробку реквизита (<see cref="PropBox"/>:
    /// низ, центр, поворот) по <see cref="PropConfig.Fit"/>. Запекаются, как россыпь, в меши кусков
    /// (<see cref="RevealMeshBatch"/>) на шейдере ColorsAction/Foliage: точка штуки — низ коробки, зона — по её столбцу.
    /// Что видно до раскрытия, решает материал (_RevealMode): ствол и камни — серые, листва и кусты — растут с кольцом.
    /// Проходимость — не здесь: коллайдер даёт серый блок <c>LevelBuilder.BuildPropBlocks</c> (у кого есть модель,
    /// рендерер блока выключен). Возвращает id реквизита, для которых модель нашлась.
    /// </summary>
    public static class PropArtView
    {
        public const string RootName = "PropArt";

        private struct Source
        {
            public Mesh Mesh;
            public Material[] Materials;
        }

        public static HashSet<string> Build(VoxelLevel level, IReadOnlyDictionary<string, PropConfig> catalog,
            IReadOnlyList<PropBox> boxes, Transform parent, Dictionary<Column, int> zones = null, RevealMeshBatch.Stats stats = null)
        {
            var built = new HashSet<string>();
            var batch = Prepare(level, catalog, boxes, zones, built);
            if (batch == null || batch.Empty)
                return built;
            var root = new GameObject(RootName);
            root.transform.SetParent(parent, false);
            root.isStatic = true;
            root.hideFlags = parent != null ? parent.gameObject.hideFlags : HideFlags.None;
            batch.Build(root.transform, "Props", stats);
            return built;
        }

        /// <summary>
        /// Пакет моделей реквизита без постройки рендереров (мир по кускам строит его по шагам:
        /// <see cref="RevealMeshBatch.BuildSteps"/>). null — нечего. <paramref name="built"/> — куда сложить id с моделью.
        /// </summary>
        public static RevealMeshBatch Prepare(VoxelLevel level, IReadOnlyDictionary<string, PropConfig> catalog,
            IReadOnlyList<PropBox> boxes, Dictionary<Column, int> zones, HashSet<string> built = null)
        {
            if (catalog == null || boxes == null || boxes.Count == 0)
                return null;
            var variants = new Dictionary<string, int>();
            foreach (var p in level.Props)
                variants[p.Id] = p.Variant;

            var sources = new Dictionary<string, Source>();
            var batch = new RevealMeshBatch(level);
            foreach (var box in boxes)
            {
                if (Add(batch, catalog, box, variants.TryGetValue(box.Id, out var v) ? v : SpotVariant(box, catalog), sources, zones))
                    built?.Add(box.Id);
            }

            return batch;
        }

        /// <summary>
        /// id реквизита, у которых есть модель, без постройки мешей (мир по кускам: серый блок такого реквизита невидим,
        /// хотя сама модель строится только в кольце стримера).
        /// </summary>
        public static HashSet<string> WithModels(VoxelLevel level, IReadOnlyDictionary<string, PropConfig> catalog, IReadOnlyList<PropBox> boxes)
        {
            var result = new HashSet<string>();
            if (catalog == null || boxes == null)
                return result;
            var variants = new Dictionary<string, int>();
            foreach (var p in level.Props)
                variants[p.Id] = p.Variant;
            var sources = new Dictionary<string, bool>();
            foreach (var box in boxes)
            {
                if (box.Type == null || !catalog.TryGetValue(box.Type, out var type) || string.IsNullOrEmpty(type.Asset))
                    continue;
                var key = type.AssetFor(variants.TryGetValue(box.Id, out var v) ? v : SpotVariant(box, catalog));
                if (!sources.TryGetValue(key, out var has))
                    sources[key] = has = Resolve(key).Mesh != null;
                if (has)
                    result.Add(box.Id);
            }

            return result;
        }

        /// <summary>
        /// Модель одного реквизита отдельным объектом под <paramref name="parent"/> (разрушаемый: его модель пропадает,
        /// а общий запечённый кусок трогать нельзя). null — модели нет. Меши — <see cref="HideFlags.DontSave"/>,
        /// уничтожать вместе с объектом.
        /// </summary>
        public static GameObject BuildOne(VoxelLevel level, IReadOnlyDictionary<string, PropConfig> catalog, PropBox box,
            int variant, Transform parent, Dictionary<Column, int> zones = null)
        {
            if (catalog == null)
                return null;
            var batch = new RevealMeshBatch(level);
            if (!Add(batch, catalog, box, variant, new Dictionary<string, Source>(), zones) || batch.Empty)
                return null;
            var root = new GameObject("Art");
            root.transform.SetParent(parent, false);
            root.hideFlags = parent != null ? parent.gameObject.hideFlags : HideFlags.None;
            batch.Build(root.transform, $"Prop_{box.Id}");
            foreach (Transform child in root.transform)
                child.gameObject.isStatic = false;
            return root;
        }

        /// <summary>Вариант для коробки, которой нет на карте (столб ограды): по месту, всегда один и тот же.</summary>
        private static int SpotVariant(PropBox box, IReadOnlyDictionary<string, PropConfig> catalog)
        {
            if (box.Type == null || !catalog.TryGetValue(box.Type, out var type))
                return 0;
            unchecked
            {
                var h = Mathf.RoundToInt(box.CenterX * 8f) * 73856093 ^ Mathf.RoundToInt(box.CenterZ * 8f) * 19349663;
                return ((h ^ (h >> 13)) & 0xFFFF) % type.Variants;
            }
        }

        /// <summary>Добавить модель реквизита в пакет: префаб варианта, вписанный в коробку по <see cref="PropConfig.Fit"/>.</summary>
        private static bool Add(RevealMeshBatch batch, IReadOnlyDictionary<string, PropConfig> catalog, PropBox box, int variant,
            Dictionary<string, Source> sources, Dictionary<Column, int> zones)
        {
            if (!catalog.TryGetValue(box.Type, out var type) || string.IsNullOrEmpty(type.Asset))
                return false;
            var key = type.AssetFor(variant);
            if (!sources.TryGetValue(key, out var src))
                sources[key] = src = Resolve(key);
            if (src.Mesh == null)
                return false;

            var b = src.Mesh.bounds;
            var size = b.size;
            Vector3 scale;
            if (type.Fit == PropFit.Origin)
                scale = new Vector3(box.Size.W / type.SizeValue.W, box.Size.H / type.SizeValue.H, box.Size.D / type.SizeValue.D);
            else if (type.Fit == PropFit.Box)
                scale = new Vector3(box.Size.W / Mathf.Max(size.x, 1e-3f), box.Size.H / Mathf.Max(size.y, 1e-3f), box.Size.D / Mathf.Max(size.z, 1e-3f));
            else if (type.Fit == PropFit.Contain)
                scale = Vector3.one * Mathf.Min(box.Size.H / Mathf.Max(b.max.y, 1e-3f),
                    Mathf.Min(box.Size.W / Mathf.Max(size.x, 1e-3f), box.Size.D / Mathf.Max(size.z, 1e-3f)));
            else
                scale = Vector3.one * (box.Size.H / Mathf.Max(b.max.y, 1e-3f)); // корни ниже нуля в землю
            var rot = Quaternion.Euler(0f, box.Yaw, 0f);
            var bottom = new Vector3(box.CenterX, box.Base, box.CenterZ);
            // по горизонтали — центр модели в центре коробки, по высоте — ноль модели (у камня — низ) на опоре
            // у модели по коробке (Origin) её ноль и есть центр низа коробки
            var anchor = type.Fit == PropFit.Origin ? Vector3.zero : new Vector3(b.center.x, type.Fit == PropFit.Box ? b.min.y : 0f, b.center.z);
            var matrix = Matrix4x4.TRS(bottom, rot, Vector3.one) * Matrix4x4.Scale(scale) * Matrix4x4.Translate(-anchor);
            var cell = new Int3(Mathf.FloorToInt(box.CenterX), Mathf.FloorToInt(box.Base + 0.01f), Mathf.FloorToInt(box.CenterZ));
            var zone = zones != null && zones.TryGetValue(Column.Of(cell), out var z) ? z : 0;
            batch.Add(src.Mesh, src.Materials, matrix, cell, bottom, zone, type.Shadows);
            return true;
        }

        private static Source Resolve(string key)
        {
            var prefab = ArtAssets.Load<GameObject>(key);
            if (prefab == null)
                return default;
            var mf = prefab.GetComponentInChildren<MeshFilter>();
            var mr = prefab.GetComponentInChildren<MeshRenderer>();
            if (mf == null || mf.sharedMesh == null || mr == null)
                return default;
            if (!mf.sharedMesh.isReadable)
            {
                Debug.LogWarning($"Реквизит: меш префаба {key} без Read/Write (импорт модели) — остаётся серый блок");
                return default;
            }

            return new Source { Mesh = mf.sharedMesh, Materials = ScatterView.Convert(mr.sharedMaterials) };
        }
    }
}
