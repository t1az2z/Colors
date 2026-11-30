using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace ColorsAction.Unity.Editor
{
    /// <summary>
    /// Импорт звукового пака Assets/Game/Sounds (цель — веб-билд на телефоне, 60 fps):
    /// <list type="bullet">
    /// <item>разовые эффекты — моно, Decompress On Load (без декодирования на лету), Vorbis; для WebGL задуманы 32 кГц,
/// но редактор не принимает переопределение для Web (см. <see cref="OnPreprocessAudio"/>);</item>
    /// <item>лупы и музыка (папки Music/Ambience, имя *_loop) — стерео, на ПК Streaming, в WebGL Compressed In Memory
    /// (стриминга там нет), загрузка в фоне.</item>
    /// </list>
    /// После импорта звуков пересобирается <see cref="SoundLibrary"/> (Resources/Audio/SoundLibrary): ключ — путь без P0/P1
    /// и расширения ("Player/jump"), как в банке Configs/Audio.json.
    /// Меню: ColorsAction/Audio/Rebuild Sound Library, ColorsAction/Audio/Reimport Sounds.
    /// </summary>
    public sealed class SoundImportPostprocessor : AssetPostprocessor
    {
        public const string SoundsRoot = "Assets/Game/Sounds";
        private const string LibraryPath = "Assets/Game/Resources/Audio/SoundLibrary.asset";

        /// <summary>Версия правил импорта: поменялись — Unity переимпортирует звуки сама.</summary>
        public override uint GetVersion() => 2;

        private static bool InPack(string path) => path.Replace('\\', '/').StartsWith(SoundsRoot + "/");

        /// <summary>Длинные лупы (больше этого размера файла) стримятся; короткие (удержание заряда) — как разовые.</summary>
        private const long StreamFromBytes = 1024 * 1024;

        /// <summary>
        /// Музыка или длинный луп: папки Music/Ambience, «ambient» в имени, или «_loop» в имени (боевой слой и темы босса — в корне пака и в BossBattle)
        /// и файл больше <see cref="StreamFromBytes"/>.
        /// </summary>
        public static bool IsLoop(string path)
        {
            path = path.Replace('\\', '/');
            if (path.Contains("/Music/") || path.Contains("/Ambience/"))
                return true;
            // Эмбиент в корне пака (WavesAmbient — волны главного меню): стерео-луп, как папка Ambience.
            if (Path.GetFileNameWithoutExtension(path).IndexOf("ambient", System.StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            // Регистр не важен: темы босса — «01_Stone_Golem_Loop».
            if (Path.GetFileNameWithoutExtension(path).IndexOf("_loop", System.StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            var info = new FileInfo(path);
            return !info.Exists || info.Length > StreamFromBytes;
        }

        private void OnPreprocessAudio()
        {
            if (!InPack(assetPath))
                return;
            var importer = (AudioImporter)assetImporter;
            var loop = IsLoop(assetPath);
            importer.forceToMono = !loop;
            importer.loadInBackground = loop;
            importer.ambisonic = false;

            var standalone = importer.defaultSampleSettings;
            standalone.compressionFormat = AudioCompressionFormat.Vorbis;
            standalone.quality = loop ? 0.6f : 0.7f;
            standalone.loadType = loop ? AudioClipLoadType.Streaming : AudioClipLoadType.DecompressOnLoad;
            standalone.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            standalone.preloadAudioData = !loop;
            importer.defaultSampleSettings = standalone;

            var web = standalone;
            web.loadType = loop ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            web.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
            web.sampleRateOverride = 32000;
            web.preloadAudioData = true;
            // Unity 6.6 не даёт переопределять звук для Web (SetOverrideSampleSettings → false): веб-билд берёт настройки
            // по умолчанию, а звук декодирует сам браузер (Web Audio). Если версия начнёт принимать — сработает и это.
            importer.SetOverrideSampleSettings("WebGL", web);
        }

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (Touches(imported) || Touches(deleted) || Touches(moved) || Touches(movedFrom))
                EditorApplication.delayCall += RebuildLibrary;
        }

        private static bool Touches(string[] paths)
        {
            foreach (var p in paths)
                if (InPack(p) && IsAudioFile(p))
                    return true;
            return false;
        }

        private static bool IsAudioFile(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".wav" || ext == ".ogg" || ext == ".mp3" || ext == ".aiff" || ext == ".aif";
        }

        /// <summary>Ключ клипа: "P0/Player/jump.wav" → "Player/jump".</summary>
        public static string KeyOf(string path)
        {
            path = path.Replace('\\', '/');
            var rel = path.StartsWith(SoundsRoot + "/") ? path.Substring(SoundsRoot.Length + 1) : path;
            var slash = rel.IndexOf('/');
            if (slash > 0 && (rel.StartsWith("P0/") || rel.StartsWith("P1/")))
                rel = rel.Substring(slash + 1);
            var ext = Path.GetExtension(rel);
            return string.IsNullOrEmpty(ext) ? rel : rel.Substring(0, rel.Length - ext.Length);
        }

        [MenuItem("ColorsAction/Audio/Rebuild Sound Library")]
        public static void RebuildLibrary()
        {
            var entries = new List<SoundLibrary.Entry>();
            foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { SoundsRoot }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip != null)
                    entries.Add(new SoundLibrary.Entry { Key = KeyOf(path), Clip = clip });
            }

            entries.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            var library = AssetDatabase.LoadAssetAtPath<SoundLibrary>(LibraryPath);
            if (library == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LibraryPath));
                library = ScriptableObject.CreateInstance<SoundLibrary>();
                library.SetEntries(entries);
                AssetDatabase.CreateAsset(library, LibraryPath);
            }
            else
            {
                if (Same(library.Entries, entries))
                    return;
                library.SetEntries(entries);
                EditorUtility.SetDirty(library);
            }

            AssetDatabase.SaveAssetIfDirty(library);
            Debug.Log($"SoundLibrary: {entries.Count} клипов → {LibraryPath}");
        }

        private static bool Same(IReadOnlyList<SoundLibrary.Entry> a, List<SoundLibrary.Entry> b)
        {
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].Key != b[i].Key || a[i].Clip != b[i].Clip)
                    return false;
            return true;
        }

        [MenuItem("ColorsAction/Audio/Reimport Sounds")]
        public static void ReimportSounds()
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { SoundsRoot }))
                    AssetDatabase.ImportAsset(AssetDatabase.GUIDToAssetPath(guid), ImportAssetOptions.ForceUpdate);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            RebuildLibrary();
        }
    }
}
