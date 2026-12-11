using System;
using System.Collections.Generic;
using ColorsAction.Level;
using UnityEngine;

namespace ColorsAction.Unity.Voxel
{
    /// <summary>
    /// Враги и боссы мира по кускам (Docs/WorldStreaming.html, шаг 3): живут только в полном кольце стримера, вне его объект
    /// выключен — не обновляется и не падает сквозь непостроенный пол, а здоровье, место и состояние остаются при нём.
    /// Сброс — как и раньше, только у костра (<see cref="LevelBuilder.RespawnEnemies"/>). Опрос каждый кадр — дешёвый.
    /// </summary>
    public sealed class StreamSleepers : MonoBehaviour
    {
        private Func<IEnumerable<Component>> source;
        private WorldStreamView stream;

        /// <summary>Сколько сейчас спит.</summary>
        public int Sleeping { get; private set; }

        public int Awake { get; private set; }

        public void Init(WorldStreamView streamView, Func<IEnumerable<Component>> sleepers)
        {
            stream = streamView;
            source = sleepers;
            Sweep();
        }

        private void Update() => Sweep();

        /// <summary>Включить тех, чей кусок в полном кольце, выключить остальных.</summary>
        public void Sweep()
        {
            if (stream == null || stream.Streamer == null || source == null)
                return;
            int sleeping = 0, awake = 0;
            foreach (var c in source())
            {
                if (c == null)
                    continue;
                var p = c.transform.position;
                var live = stream.Streamer.Built(ChunkKey.Of(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.z))) == ChunkRing.Full;
                if (c.gameObject.activeSelf != live)
                    c.gameObject.SetActive(live);
                if (live)
                    awake++;
                else
                    sleeping++;
            }

            Sleeping = sleeping;
            Awake = awake;
        }
    }
}
