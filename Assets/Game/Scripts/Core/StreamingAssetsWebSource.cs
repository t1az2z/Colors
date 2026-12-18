using System.IO;
using GameCore.Config;
using UnityEngine;
using UnityEngine.Networking;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Конфиги StreamingAssets/{folder}/{key}.json через UnityWebRequest: на Android StreamingAssets лежат внутри APK,
    /// и System.IO их не видит. Чтение синхронное (файл локальный, ждём готовности запроса), прочитанное кэшируется.
    /// </summary>
    public sealed class StreamingAssetsWebSource : IConfigSource
    {
        private readonly string root;
        private readonly System.Collections.Generic.Dictionary<string, string> cache = new();

        public StreamingAssetsWebSource(string folder = "Configs")
        {
            root = Path.Combine(Application.streamingAssetsPath, folder).Replace('\\', '/');
        }

        public bool TryRead(string key, out string text)
        {
            if (cache.TryGetValue(key, out text))
                return text != null;
            using (var request = UnityWebRequest.Get(root + "/" + key + ".json"))
            {
                var op = request.SendWebRequest();
                while (!op.isDone)
                {
                }

                text = request.result == UnityWebRequest.Result.Success ? request.downloadHandler.text : null;
            }

            cache[key] = text;
            return text != null;
        }
    }
}
