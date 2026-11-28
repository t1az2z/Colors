using System;

namespace ColorsAction.Save
{
    /// <summary>
    /// Файлы сохранения на платформе: в Unity — папка <c>Application.persistentDataPath</c> (в вебе — IndexedDB, после
    /// записи нужен <see cref="Flush"/>), в тестах — память. Имена — без папок.
    /// </summary>
    public interface ISaveFileSystem
    {
        bool Exists(string name);

        /// <summary>Текст файла; нет файла или не читается — null.</summary>
        string Read(string name);

        void Write(string name, string text);

        /// <summary>Скопировать с заменой.</summary>
        void Copy(string from, string to);

        void Delete(string name);

        /// <summary>Записать изменения на диск по-настоящему (веб: FS.syncfs в IndexedDB). Где не нужно — ничего.</summary>
        void Flush();
    }

    /// <summary>Перевод <see cref="SaveData"/> в текст и обратно (в Unity и тестах — Newtonsoft.Json).</summary>
    public interface ISaveSerializer
    {
        string Serialize(object value);

        object Deserialize(string text, Type type);
    }

    /// <summary>Чем закончилось чтение сохранения.</summary>
    public enum SaveReadResult
    {
        /// <summary>Файла нет — новая игра.</summary>
        None,

        Loaded,

        /// <summary>Основной файл битый, прочитана копия прошлой записи.</summary>
        LoadedBackup,

        /// <summary>Файл записан новой версией игры — не читается и не перезаписывается.</summary>
        TooNew,

        /// <summary>И файл, и копия битые.</summary>
        Corrupt
    }

    /// <summary>
    /// Один слот сохранения: <see cref="FileName"/>, копия прошлой записи <see cref="BackupName"/> и временный файл записи
    /// <see cref="TempName"/>. Запись: сначала временный файл, потом прошлый основной — в копию, временный — в основной,
    /// временный удаляется; оборвалась запись на середине — остаётся целая копия или временный файл, чтение их найдёт.
    /// </summary>
    public sealed class SaveFile
    {
        public const string FileName = "save.json";
        public const string BackupName = "save.bak.json";
        public const string TempName = "save.tmp.json";

        private readonly ISaveFileSystem files;
        private readonly ISaveSerializer serializer;

        public SaveFile(ISaveFileSystem files, ISaveSerializer serializer)
        {
            this.files = files ?? throw new ArgumentNullException(nameof(files));
            this.serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
        }

        /// <summary>Есть ли что читать (основной файл, копия или недописанный временный).</summary>
        public bool Exists => files.Exists(FileName) || files.Exists(BackupName) || files.Exists(TempName);

        /// <summary>Последняя ошибка чтения или записи (для лога).</summary>
        public string LastError { get; private set; }

        public SaveReadResult Read(out SaveData data)
        {
            data = null;
            LastError = null;
            if (!Exists)
                return SaveReadResult.None;
            var main = TryParse(FileName, out data);
            if (main == SaveReadResult.Loaded || main == SaveReadResult.TooNew)
                return main;
            // Основной битый или его нет: запись оборвалась после копии — свежее временный файл, иначе копия.
            if (TryParse(TempName, out data) == SaveReadResult.Loaded)
                return SaveReadResult.LoadedBackup;
            var backup = TryParse(BackupName, out data);
            if (backup == SaveReadResult.Loaded)
                return SaveReadResult.LoadedBackup;
            if (backup == SaveReadResult.TooNew)
                return SaveReadResult.TooNew;
            data = null;
            return SaveReadResult.Corrupt;
        }

        public bool Write(SaveData data)
        {
            if (data == null)
                return false;
            try
            {
                var text = serializer.Serialize(data);
                files.Write(TempName, text);
                if (files.Exists(FileName) && TryParse(FileName, out _) == SaveReadResult.Loaded)
                    files.Copy(FileName, BackupName);
                files.Copy(TempName, FileName);
                files.Delete(TempName);
                files.Flush();
                LastError = null;
                return true;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                return false;
            }
        }

        /// <summary>Стереть сохранение целиком (новая игра).</summary>
        public void Delete()
        {
            try
            {
                files.Delete(FileName);
                files.Delete(BackupName);
                files.Delete(TempName);
                files.Flush();
            }
            catch (Exception e)
            {
                LastError = e.Message;
            }
        }

        private SaveReadResult TryParse(string name, out SaveData data)
        {
            data = null;
            try
            {
                var text = files.Exists(name) ? files.Read(name) : null;
                if (string.IsNullOrWhiteSpace(text))
                    return SaveReadResult.Corrupt;
                data = serializer.Deserialize(text, typeof(SaveData)) as SaveData;
                if (data == null)
                    return SaveReadResult.Corrupt;
                if (data.Version > SaveData.CurrentVersion)
                {
                    data = null;
                    return SaveReadResult.TooNew;
                }

                return SaveReadResult.Loaded;
            }
            catch (Exception e)
            {
                LastError = $"{name}: {e.Message}";
                data = null;
                return SaveReadResult.Corrupt;
            }
        }
    }
}
