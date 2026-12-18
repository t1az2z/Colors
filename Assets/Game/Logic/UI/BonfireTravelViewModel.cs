using System;
using System.Collections.Generic;
using ColorsAction.Progression;
using GameCore.UI;

namespace ColorsAction.UI
{
    /// <summary>
    /// Вкладка «Путешествие» меню костра: зажжённые костры карты по локациям (<see cref="BonfireTravel.Destinations"/>).
    /// Геймпад/клавиатура: <see cref="Navigate"/> + <see cref="Confirm"/>, мышь: <see cref="Hover"/> + <see cref="Select"/>.
    /// <see cref="Cancel"/> и смена вкладки — обратно к улучшениям (<see cref="Back"/>).
    /// </summary>
    public sealed class BonfireTravelViewModel : ViewModel, IExclusiveScreen
    {
        private readonly BonfireTravel travel;
        private readonly Func<string, bool> go;
        private readonly List<TravelDestination> destinations;

        public IReadOnlyList<TravelDestination> Destinations => destinations;

        /// <summary>Номер костра под курсором в <see cref="Destinations"/>.</summary>
        public ReactiveProperty<int> Cursor { get; }

        /// <summary>Сообщение о неудачной попытке («Вы здесь»); сдвиг курсора его очищает.</summary>
        public ReactiveProperty<string> Message { get; } = new ReactiveProperty<string>(string.Empty);

        /// <summary>Обратно к улучшениям (Esc / B, Q/E / LB/RB).</summary>
        public ReactiveCommand Back { get; }

        public BonfireTravelViewModel(BonfireTravel travel, Func<string, bool> go, Action back)
        {
            this.travel = travel ?? throw new ArgumentNullException(nameof(travel));
            this.go = go ?? (_ => false);
            Back = Own(new ReactiveCommand(back ?? (() => { })));
            destinations = travel.Destinations();
            var start = destinations.FindIndex(d => d.IsCurrent);
            Cursor = Own(new ReactiveProperty<int>(Math.Max(0, start)));
        }

        public bool IsEmpty => destinations.Count == 0;

        public TravelDestination? Selected => InRange(Cursor.Value) ? destinations[Cursor.Value] : (TravelDestination?)null;

        /// <summary>Первый костёр своей локации: над ним вью рисует заголовок локации.</summary>
        public bool StartsRegion(int index) =>
            InRange(index) && !string.IsNullOrEmpty(destinations[index].RegionName) &&
            (index == 0 || destinations[index - 1].Region != destinations[index].Region);

        /// <summary>Сдвиг курсора по списку: dy > 0 — вниз. Список не зациклен.</summary>
        public void Navigate(int dy)
        {
            if (destinations.Count == 0 || dy == 0)
                return;
            var next = Math.Max(0, Math.Min(destinations.Count - 1, Cursor.Value + Math.Sign(dy)));
            Message.Value = string.Empty;
            Cursor.Value = next;
        }

        public void Hover(int index)
        {
            if (!InRange(index) || index == Cursor.Value)
                return;
            Message.Value = string.Empty;
            Cursor.Value = index;
        }

        public bool Select(int index)
        {
            if (!InRange(index))
                return false;
            Cursor.Value = index;
            return Confirm();
        }

        /// <summary>Перенестись к костру под курсором (A / Enter). false — нельзя, причина в <see cref="Message"/>.</summary>
        public bool Confirm()
        {
            if (!InRange(Cursor.Value))
                return false;
            var target = destinations[Cursor.Value];
            if (target.IsCurrent)
            {
                Message.Value = "Вы у этого костра";
                return false;
            }

            if (!travel.CanTravelTo(target.Id) || !go(target.Id))
            {
                Message.Value = "Сюда сейчас не попасть";
                return false;
            }

            return true;
        }

        public void Cancel() => Back.Execute();

        private bool InRange(int index) => index >= 0 && index < destinations.Count;
    }
}
