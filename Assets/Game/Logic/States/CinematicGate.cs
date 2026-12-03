namespace ColorsAction.States
{
    /// <summary>
    /// Идёт (или ждёт очереди) сцена, которую логика должна переждать: отлёт камеры на раскрытие зоны мира. Флаг ставит
    /// движок (RevealDirector), читает <see cref="BonfireState"/> — меню костра открывается только после отлёта.
    /// </summary>
    public sealed class CinematicGate
    {
        public bool Busy { get; set; }
    }
}
