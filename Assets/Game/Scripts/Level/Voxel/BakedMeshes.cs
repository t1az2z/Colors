using System.Collections.Generic;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Владелец запечённых мешей (<see cref="RevealMeshBatch"/>): уничтожает их вместе со своим объектом. Меши — DontSave,
    /// Unity сама их не выгружает, поэтому без владельца они переживали выход из Play Mode и копились в памяти редактора.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class BakedMeshes : MonoBehaviour
    {
        // сериализуется, чтобы список пережил перекомпиляцию скриптов
        [SerializeField] private List<Mesh> meshes = new List<Mesh>();

        public static void Own(GameObject owner, Mesh mesh)
        {
            if (!owner.TryGetComponent<BakedMeshes>(out var baked))
                baked = owner.AddComponent<BakedMeshes>();
            baked.meshes.Add(mesh);
        }

        private void OnDestroy()
        {
            // сразу, а не Destroy: отложенное удаление при выходе из Play Mode может не успеть
            foreach (var mesh in meshes)
                if (mesh != null)
                    DestroyImmediate(mesh);
            meshes.Clear();
        }
    }
}
