using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Модель оружия-заглушки (<see cref="ColorsAction.Configs.ItemConfig.Placeholder"/>): брусок цвета оружия с перекладиной,
    /// вдоль локальной +Z (как клинок префабов оружия). Без коллайдеров.
    /// </summary>
    public static class PlaceholderWeaponModel
    {
        public static GameObject Build(Transform parent, Color color)
        {
            var root = new GameObject("PlaceholderWeapon");
            root.transform.SetParent(parent, false);
            Part(root.transform, new Vector3(0f, 0f, 0.45f), new Vector3(0.12f, 0.12f, 0.9f), color);
            Part(root.transform, new Vector3(0f, 0f, 0.2f), new Vector3(0.36f, 0.1f, 0.1f), color * 0.7f);
            return root;
        }

        private static void Part(Transform parent, Vector3 position, Vector3 size, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = size;
            var shader = CurvedWorld.FindLit();
            var material = new Material(shader);
            color.a = 1f;
            material.SetColor("_BaseColor", color);
            material.SetColor("_Color", color);
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
        }
    }
}
