using System;
using System.Collections.Generic;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Все клипы звукового пака Assets/Game/Sounds по ключу "Папка/имя" (без P0/P1 и расширения), как их называет банк
    /// Configs/Audio.json. Ассет — Resources/Audio/SoundLibrary; список собирает редактор при импорте звуков
    /// (меню ColorsAction/Audio/Rebuild Sound Library), руками не править.
    /// </summary>
    [CreateAssetMenu(menuName = "ColorsAction/Sound Library", fileName = "SoundLibrary")]
    public sealed class SoundLibrary : ScriptableObject
    {
        public const string Resource = "Audio/SoundLibrary";

        [Serializable]
        public struct Entry
        {
            public string Key;
            public AudioClip Clip;
        }

        [SerializeField] private List<Entry> entries = new List<Entry>();

        private Dictionary<string, AudioClip> map;

        public IReadOnlyList<Entry> Entries => entries;

        public AudioClip Get(string key)
        {
            if (string.IsNullOrEmpty(key))
                return null;
            if (map == null)
            {
                map = new Dictionary<string, AudioClip>(entries.Count);
                foreach (var e in entries)
                    if (!string.IsNullOrEmpty(e.Key) && e.Clip != null)
                        map[e.Key] = e.Clip;
            }

            return map.TryGetValue(key, out var clip) ? clip : null;
        }

#if UNITY_EDITOR
        public void SetEntries(List<Entry> list)
        {
            entries = list;
            map = null;
        }
#endif
    }
}
