namespace ColorsAction
{
    /// <summary>Игрок сел у костра (F / X). <see cref="States.PlayState"/> переводит игру в <see cref="States.BonfireState"/>.</summary>
    public readonly struct BonfireRestRequested
    {
        public readonly string BonfireId;

        public BonfireRestRequested(string bonfireId)
        {
            BonfireId = bonfireId;
        }
    }

    /// <summary>
    /// Отдых у костра: здоровье и выносливость восстановлены, костёр стал точкой возрождения.
    /// Уровень по этому событию возрождает всех врагов.
    /// </summary>
    public readonly struct BonfireRested
    {
        public readonly string BonfireId;

        public BonfireRested(string bonfireId)
        {
            BonfireId = bonfireId;
        }
    }

    /// <summary>
    /// Выбран костёр в меню путешествия (<see cref="States.BonfireState.Travel"/>): платформа закрывает экран шторкой,
    /// переносит игрока к костру <see cref="To"/> и отвечает <see cref="BonfireTravelArrived"/>.
    /// </summary>
    public readonly struct BonfireTravelRequested
    {
        public readonly string From;
        public readonly string To;

        public BonfireTravelRequested(string from, string to)
        {
            From = from;
            To = to;
        }
    }

    /// <summary>Игрок перенесён к костру <see cref="BonfireId"/> (экран ещё чёрный): <see cref="States.BonfireState"/> возвращает игру.</summary>
    public readonly struct BonfireTravelArrived
    {
        public readonly string BonfireId;

        public BonfireTravelArrived(string bonfireId)
        {
            BonfireId = bonfireId;
        }
    }

    /// <summary>Игрок появился после смерти (у последнего костра или на старте уровня).</summary>
    public readonly struct PlayerRespawned
    {
    }
}
