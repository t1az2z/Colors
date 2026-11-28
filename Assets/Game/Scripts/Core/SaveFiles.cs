using System;
using System.IO;
using System.Runtime.InteropServices;
using ColorsAction.Save;
using GameCore.Newtonsoft;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Файлы сохранения в <see cref="Application.persistentDataPath"/> (<see cref="ISaveFileSystem"/>). В веб-билде эта
    /// папка — IndexedDB браузера через файловую систему Emscripten: после записи <see cref="Flush"/> зовёт
    /// <c>FS.syncfs</c> (Plugins/WebGL/SaveSync.jslib), иначе на телефоне закрытая вкладка теряет последнюю запись.
    /// </summary>
    public sealed class SaveFiles : ISaveFileSystem
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void ColorsAction_SyncFs();
#endif

        /// <summary>Обычная папка сохранения.</summary>
        public static string Folder => Application.persistentDataPath;

        public static string PathOf(string name) => Path.Combine(Folder, name);

        private readonly string folder;

        /// <param name="folder">Своя папка (автопрогон, <see cref="LaunchOptions.SaveFolder"/>); пусто — <see cref="Folder"/>.</param>
        public SaveFiles(string folder = null)
        {
            this.folder = string.IsNullOrEmpty(folder) ? Folder : folder;
        }

        private string At(string name) => Path.Combine(folder, name);

        /// <summary>Есть ли сохранение на диске (меню, окно параметров запуска).</summary>
        public static bool AnyExists() =>
            File.Exists(PathOf(SaveFile.FileName)) || File.Exists(PathOf(SaveFile.BackupName)) || File.Exists(PathOf(SaveFile.TempName));

        /// <summary>Стереть сохранение (кнопка «Сбросить сохранение» в окне параметров запуска).</summary>
        public static void DeleteAll() => new SaveFile(new SaveFiles(), new SaveJson()).Delete();

        public bool Exists(string name) => File.Exists(At(name));

        public string Read(string name)
        {
            var path = At(name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        public void Write(string name, string text)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(At(name), text);
        }

        public void Copy(string from, string to) => File.Copy(At(from), At(to), true);

        public void Delete(string name)
        {
            var path = At(name);
            if (File.Exists(path))
                File.Delete(path);
        }

        public void Flush()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            ColorsAction_SyncFs();
#endif
        }
    }

    /// <summary>Сохранение в JSON (Newtonsoft, как настройки и конфиги).</summary>
    public sealed class SaveJson : ISaveSerializer
    {
        private readonly NewtonsoftConfigSerializer serializer = new NewtonsoftConfigSerializer();

        public string Serialize(object value) => serializer.Serialize(value);

        public object Deserialize(string text, Type type) => serializer.Deserialize(text, type);
    }
}
