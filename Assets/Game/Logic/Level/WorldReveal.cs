using System;
using System.Collections.Generic;

namespace ColorsAction.Level
{
    /// <summary>
    /// Раскрытие мира на карте: какие зоны (<see cref="VoxelLevel.Zones"/>) уже раскрыты и что их раскрывает.
    /// Состояние — <see cref="GameSession.RevealedZones"/> (уходит в сохранение). Зона раскрывается один раз:
    /// когда срабатывает её триггер — событие объекта карты (<see cref="Fire"/>: первый отдых у костра, смерть врага,
    /// дальняя створка разводного моста легла на берег — не разрыв цепей, а удар после падения)
    /// или набор сессии (<see cref="Check"/>: подобранные предметы, открытые сундуки, двери-срезки и двери на ключ,
    /// подобранная награда босса — триггер-босс срабатывает не на победе, а на подборе того, что от него осталось).
    /// Триггер-дверь выполнен, когда открыта любая дверь её линии (<see cref="RevealTriggers.DoorLine"/>): так и в
    /// сохранении, где записаны id клеток дверей, — после загрузки зона узнаётся по любой открытой клетке.
    /// Зоны "start" раскрыты всегда. Карта без зон раскрыта целиком (<see cref="AllOpen"/>) — старые и тестовые карты.
    /// </summary>
    public sealed class WorldReveal
    {
        private readonly VoxelLevel level;
        private readonly GameSession session;

        /// <summary>Для каждой зоны — id объектов, событие любого из которых выполняет её триггер (линия дверей).</summary>
        private readonly string[][] triggers;

        /// <summary>Для триггеров-боссов — id их награды в <see cref="GameSession.PickedItems"/> (у остальных null).</summary>
        private readonly string[][] drops;

        /// <summary>Зона раскрыта: номер для шейдера (с 1), зона, анимировать ли (false — из сохранения или "start").</summary>
        public event Action<int, RevealZone, bool> Revealed;

        public WorldReveal(VoxelLevel level, GameSession session)
        {
            this.level = level ?? throw new ArgumentNullException(nameof(level));
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            triggers = new string[level.Zones.Count][];
            drops = new string[level.Zones.Count][];
            for (int i = 0; i < triggers.Length; i++)
            {
                var zone = level.Zones[i];
                triggers[i] = zone.OpenAtStart || string.IsNullOrEmpty(zone.Trigger)
                    ? Array.Empty<string>()
                    : RevealTriggers.DoorLine(level, zone.Trigger);
                drops[i] = new string[triggers[i].Length];
                for (int j = 0; j < triggers[i].Length; j++)
                    if (level.FindObject(triggers[i][j])?.Kind == LevelObjectKind.Boss)
                        drops[i][j] = ColorsAction.Configs.LevelBoss.DropSaveIdOf(triggers[i][j]);
            }
        }

        public IReadOnlyList<RevealZone> Zones => level.Zones;

        /// <summary>На карте нет зон: весь мир раскрыт (до зон так выглядели все раскрашенные карты).</summary>
        public bool AllOpen => level.Zones.Count == 0;

        /// <summary>Раскрыта ли зона с номером <paramref name="index"/> (с 1; 0 — вне зон, раскрыто только если зон нет).</summary>
        public bool IsRevealed(int index)
        {
            if (index <= 0 || index > level.Zones.Count)
                return AllOpen;
            var zone = level.Zones[index - 1];
            return zone.OpenAtStart || session.RevealedZones.Contains(zone.Id);
        }

        /// <summary>Номер зоны по id (с 1), 0 — нет такой.</summary>
        public int IndexOf(string zoneId)
        {
            for (int i = 0; i < level.Zones.Count; i++)
                if (level.Zones[i].Id == zoneId)
                    return i + 1;
            return 0;
        }

        /// <summary>Сработал объект карты: раскрыть все его ещё закрытые зоны (с анимацией), у двери — и зоны других дверей её линии.</summary>
        public int Fire(string objectId, bool animate = true)
        {
            if (string.IsNullOrEmpty(objectId) || objectId == RevealZone.StartTrigger)
                return 0;
            var count = 0;
            for (int i = 0; i < level.Zones.Count; i++)
            {
                var zone = level.Zones[i];
                if (Array.IndexOf(triggers[i], objectId) < 0 || !session.RevealedZones.Add(zone.Id))
                    continue;
                count++;
                Revealed?.Invoke(i + 1, zone, animate);
            }

            return count;
        }

        /// <summary>
        /// Триггеры, которые видны по наборам сессии: подобран предмет/оружие (<see cref="GameSession.PickedItems"/>),
        /// открыт сундук, открыта дверь-срезка или дверь на ключ (любая дверь линии). Дёшево — зовётся каждый кадр.
        /// </summary>
        public int Check(bool animate = true)
        {
            var count = 0;
            for (int i = 0; i < level.Zones.Count; i++)
            {
                var zone = level.Zones[i];
                if (zone.OpenAtStart || string.IsNullOrEmpty(zone.Trigger) || session.RevealedZones.Contains(zone.Id))
                    continue;
                for (int j = 0; j < triggers[i].Length; j++)
                {
                    var id = triggers[i][j];
                    var drop = drops[i][j];
                    // Опущенный мост — только без анимации (загрузка): в игре зону раскрывает удар створки о берег
                    // (Fire из DrawBridge), а в OpenedBridges мост попадает раньше, в момент разрыва цепей.
                    if (!session.PickedItems.Contains(id) && !session.OpenedChests.Contains(id) &&
                        !session.OpenedShortcuts.Contains(id) && !session.OpenedKeyDoors.Contains(id) &&
                        (animate || !session.OpenedBridges.Contains(id)) &&
                        (drop == null || !session.PickedItems.Contains(drop)))
                        continue;
                    count += Fire(id, animate);
                    break;
                }
            }

            return count;
        }

        /// <summary>
        /// Клетка объекта-триггера зоны (центр кольца); null — "start" или объекта нет. У разводного моста — середина
        /// моста (<see cref="BridgeMiddle"/>), где опущенная створка ложится на ближнюю, а не якорь на берегу.
        /// </summary>
        public Int3? Origin(RevealZone zone)
        {
            if (zone == null || zone.OpenAtStart || string.IsNullOrEmpty(zone.Trigger))
                return null;
            var o = level.FindObject(zone.Trigger);
            if (o == null)
                return null;
            return o.Kind == LevelObjectKind.DrawBridge ? BridgeMiddle(o.Cell, o.Yaw) : o.Cell;
        }

        /// <summary>Клетка середины моста по якорю: первая клетка дальней створки, средний ряд.</summary>
        public static Int3 BridgeMiddle(Int3 anchor, float yaw) =>
            DrawBridgeShape.Cell(anchor, yaw, DrawBridgeShape.LeafLength, DrawBridgeShape.Width / 2);

        /// <summary>Радиус кольца, при котором зона раскрыта целиком: до дальнего угла самого дальнего столбца, м.</summary>
        public static float MaxRadius(RevealZone zone, float originX, float originZ)
        {
            var max = 0f;
            foreach (var c in zone.Cells)
            {
                var dx = Math.Max(Math.Abs(c.X - originX), Math.Abs(c.X + 1 - originX));
                var dz = Math.Max(Math.Abs(c.Z - originZ), Math.Abs(c.Z + 1 - originZ));
                max = Math.Max(max, (float)Math.Sqrt(dx * dx + dz * dz));
            }

            return max;
        }
    }
}
