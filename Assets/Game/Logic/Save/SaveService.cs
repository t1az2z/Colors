using System;
using System.Collections.Generic;
using ColorsAction.Inventory;
using ColorsAction.WorldTime;
using GameCore;
using GameCore.Ticking;

namespace ColorsAction.Save
{
    /// <summary>
    /// Сохранение игры (один слот, <see cref="SaveFile"/>). <see cref="Load"/> при запуске (BootState) переносит файл в
    /// сессию — главное меню уже показывает мир из сохранения. Дальше автосейв: любое постоянное изменение мира
    /// (подбор, двери, мосты, ящики, сундуки, ключи, инвентарь, апгрейды, опыт, костёр) — запись через
    /// <see cref="Delay"/> секунд после последнего изменения (пока <c>canAutosave</c>: в игре, инвентаре, у костра).
    /// <see cref="SaveNow"/> — сразу (костёр, пауза, выход, вкладка ушла в фон). Время суток пишется с каждой записью.
    /// Регистрируется, только когда платформа даёт файлы и игра идёт через главное меню: автопрогоны и «Без главного
    /// меню» сохранение игрока не читают и не пишут.
    /// </summary>
    public sealed class SaveService : ITickable
    {
        private const string Tag = "Save";

        /// <summary>Задержка автосейва после изменения по умолчанию, с.</summary>
        public const float DefaultDelay = 1f;

        private readonly SaveFile file;
        private readonly GameSession session;
        private readonly WorldClock clock;
        private readonly ItemDatabase items;
        private readonly ILogger logger;
        private readonly Func<bool> canAutosave;

        private SaveData data;
        private int changes;
        private long fingerprint;
        private float pending = -1f;
        private bool readOnly;

        /// <param name="file">null — сохранения выключены (автопрогоны, тесты без файлов).</param>
        public SaveService(SaveFile file, GameSession session, WorldClock clock, ItemDatabase items, string level,
            Func<bool> canAutosave = null, ILogger logger = null)
        {
            this.file = file;
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            this.clock = clock;
            this.items = items;
            this.canAutosave = canAutosave;
            this.logger = logger ?? NullLogger.Instance;
            Level = level;
            session.Inventory.Changed += Touch;
            session.Upgrades.Changed += (_, __) => Touch();
            session.Experience.Subscribe(_ => Touch(), false);
        }

        /// <summary>Сохранения включены: есть файлы платформы и игра идёт через главное меню. Выключенный сервис ничего не читает и не пишет.</summary>
        public bool Enabled => file != null;

        /// <summary>Файл сохранения есть (даже битый или от новой версии): «Новая игра» спросит подтверждение.</summary>
        public bool FileExists => file != null && file.Exists;

        /// <summary>Ключ карты, под которым пишется её состояние.</summary>
        public string Level { get; }

        /// <summary>
        /// Регионы мира (<see cref="ColorsAction.Level.WorldManifest"/>), если <see cref="Level"/> — мир: состояние карты пишется
        /// по регионам (<see cref="WorldSave"/>). null — обычная карта, всё под ключом <see cref="Level"/>.
        /// </summary>
        public IReadOnlyList<ColorsAction.Level.WorldRegionData> Regions { get; set; }

        /// <summary>Секунд от последнего изменения до записи.</summary>
        public float Delay { get; set; } = DefaultDelay;

        /// <summary>Сохранение прочитано и применено к сессии (меню: «Продолжить»).</summary>
        public bool Loaded { get; private set; }

        /// <summary>Есть ли сохранение, с которого можно продолжить.</summary>
        public bool HasSave => Loaded || (!readOnly && data != null);

        /// <summary>Чем кончилось последнее чтение.</summary>
        public SaveReadResult LastRead { get; private set; }

        /// <summary>Сколько раз файл записан (тесты, отладка).</summary>
        public int Writes { get; private set; }

        /// <summary>Ждёт ли изменение записи.</summary>
        public bool Pending => pending >= 0f;

        /// <summary>Сохранение (последнее прочитанное или записанное), null — нет.</summary>
        public SaveData Data => data;

        /// <summary>
        /// Прочитать файл и применить к сессии и часам. false — сохранения нет (новая игра), оно битое или от новой
        /// версии игры (тогда и писать его не будем, чтобы не затереть).
        /// </summary>
        public bool Load()
        {
            if (file == null)
                return false;
            LastRead = file.Read(out var read);
            switch (LastRead)
            {
                case SaveReadResult.Loaded:
                case SaveReadResult.LoadedBackup:
                    if (LastRead == SaveReadResult.LoadedBackup)
                        logger.Warning(Tag, $"Основной файл сохранения не прочитан, взята копия ({file.LastError}).");
                    data = read;
                    // Мир из регионов: состояние лежит по регионам с местными id — собрать в одно с префиксами.
                    if (Regions != null)
                        data.Levels[Level] = WorldSave.Merge(data, Level, Regions);
                    SaveSnapshot.Apply(data, session, clock, Level, items);
                    Loaded = true;
                    break;
                case SaveReadResult.TooNew:
                    readOnly = true;
                    logger.Warning(Tag, "Сохранение записано более новой версией игры — не читается, автосейв выключен.");
                    break;
                case SaveReadResult.Corrupt:
                    logger.Warning(Tag, $"Сохранение не прочитано ({file.LastError}) — новая игра.");
                    break;
            }

            fingerprint = Fingerprint();
            pending = -1f;
            return Loaded;
        }

        /// <summary>Отметить изменение: запись через <see cref="Delay"/> секунд.</summary>
        public void MarkDirty() => pending = 0f;

        public void Tick(float deltaTime)
        {
            var now = Fingerprint();
            if (now != fingerprint)
            {
                fingerprint = now;
                pending = 0f;
            }

            if (pending < 0f || file == null)
                return;
            pending += Math.Max(0f, deltaTime);
            if (pending >= Delay && (canAutosave == null || canAutosave()))
                SaveNow();
        }

        /// <summary>Записать сейчас. false — запись выключена (файл новой версии) или не удалась.</summary>
        public bool SaveNow()
        {
            pending = -1f;
            fingerprint = Fingerprint();
            if (readOnly || file == null)
                return false;
            data = SaveSnapshot.Capture(session, clock, Level, data);
            if (Regions != null)
                WorldSave.Split(data, Level, Regions);
            if (!file.Write(data))
            {
                logger.Warning(Tag, $"Сохранение не записано: {file.LastError}");
                return false;
            }

            Writes++;
            return true;
        }

        /// <summary>Стереть сохранение (новая игра). Сессию не трогает — её пересоздаёт перезапуск сцены.</summary>
        public void Delete()
        {
            file?.Delete();
            data = null;
            Loaded = false;
            readOnly = false;
            pending = -1f;
        }

        private void Touch() => changes++;

        /// <summary>
        /// Отпечаток постоянного состояния: счётчик изменений инвентаря/апгрейдов/опыта и размеры наборов мира (они только
        /// растут). Время суток не входит — оно меняется каждый кадр и пишется вместе с остальным.
        /// </summary>
        private long Fingerprint()
        {
            long h = changes;
            h = h * 31 + session.OpenedShortcuts.Count;
            h = h * 31 + session.OpenedKeyDoors.Count;
            h = h * 31 + session.OpenedBridges.Count;
            h = h * 31 + session.BrokenCrates.Count;
            h = h * 31 + session.OpenedChests.Count;
            h = h * 31 + session.CompletedHints.Count;
            h = h * 31 + session.RevealedZones.Count;
            h = h * 31 + session.LitBonfires.Count;
            h = h * 31 + session.PickedItems.Count;
            h = h * 31 + session.DefeatedBosses.Count;
            h = h * 31 + session.DroppedKeys.Count;
            h = h * 31 + session.GroundKeys.Count;
            h = h * 31 + (session.LastBonfire?.GetHashCode() ?? 0);
            return h;
        }
    }
}
