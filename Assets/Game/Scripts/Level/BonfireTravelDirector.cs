using System;
using ColorsAction.Configs;
using ColorsAction.Progression;
using GameCore.DI;
using GameCore.Events;
using UnityEngine;

namespace ColorsAction.Unity
{
    /// <summary>
    /// Путешествие между кострами в мире (<see cref="BonfireTravelRequested"/> от <see cref="States.BonfireState.Travel"/>):
    /// чёрная шторка (<see cref="ScreenFade"/>) → игрок у костра назначения (<see cref="Bonfire.RestPoint"/>), это его
    /// точка возрождения, камера сразу там → мир вокруг достраивается под шторкой (стример строит непостроенное под
    /// игроком сразу) → <see cref="BonfireTravelArrived"/> и шторка уходит. Тайминги — Configs/Travel.json.
    /// Создаёт <see cref="GameBootstrap"/>.
    /// </summary>
    public sealed class BonfireTravelDirector : GameBehaviour
    {
        private IEventBus events;
        private TravelConfig config;
        private IDisposable subscription;
        private string target;
        private float arriveAt = -1f;

        /// <summary>Идёт перенос (шторка закрывается или держится).</summary>
        public bool Busy => target != null;

        /// <summary>Сколько раз игрок перенесён (плейтест).</summary>
        public int Travels { get; private set; }

        protected override void OnConstruct(IResolver resolver)
        {
            events = resolver.Resolve<IEventBus>();
            config = resolver.TryResolve<BonfireTravel>(out var travel) ? travel.Config : new TravelConfig();
            subscription = events.Subscribe<BonfireTravelRequested>(OnRequested);
        }

        private void OnDestroy() => subscription?.Dispose();

        private void OnRequested(BonfireTravelRequested e)
        {
            if (target != null)
                return;
            target = e.To;
            arriveAt = -1f;
            GameAudio.Play("ui.menu_start");
            ScreenFade.ToBlack(config.FadeOutSeconds, MovePlayer);
        }

        /// <summary>Экран чёрный: перенести игрока к костру назначения.</summary>
        private void MovePlayer()
        {
            var bonfire = Bonfire.Find(target);
            var player = FindAnyObjectByType<PlayerController>();
            if (bonfire != null && player != null)
            {
                player.Teleport(bonfire.RestPoint, bonfire.RestYaw);
                player.SetSpawn(bonfire.RestPoint, bonfire.RestYaw);
                var rig = FindAnyObjectByType<CameraRig>();
                if (rig != null)
                    rig.Warp();
                Travels++;
            }
            else
            {
                Debug.LogWarning($"[BonfireTravel] Нет костра «{target}» или игрока — перенос пропущен.");
            }

            arriveAt = Time.unscaledTime + config.HoldSeconds;
        }

        private void Update()
        {
            if (target == null || arriveAt < 0f || Time.unscaledTime < arriveAt)
                return;
            var arrived = target;
            target = null;
            arriveAt = -1f;
            events.Publish(new BonfireTravelArrived(arrived));
            ScreenFade.FromBlack(config.FadeInSeconds);
        }
    }
}
