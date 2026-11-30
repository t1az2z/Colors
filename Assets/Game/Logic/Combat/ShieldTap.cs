namespace ColorsAction.Combat
{
    /// <summary>
    /// Кнопка щита: удержание — блок, короткое нажатие — удар щитом. Блок поднимается сразу при нажатии (парирование не
    /// опаздывает), а удар — в момент отпускания, если кнопку продержали не дольше maxTap секунд.
    /// Считает по удержанию кнопки, кадр за кадром.
    /// </summary>
    public sealed class ShieldTap
    {
        private bool wasHeld;
        private float heldFor;

        /// <summary>Сколько секунд кнопка зажата сейчас (0 — не зажата).</summary>
        public float HeldFor => wasHeld ? heldFor : 0f;

        /// <param name="dt">Время кадра, секунды.</param>
        /// <param name="held">Кнопка щита зажата в этом кадре.</param>
        /// <param name="maxTap">Самое долгое нажатие, которое ещё считается коротким, секунды.</param>
        /// <returns>true — в этом кадре кнопку отпустили после короткого нажатия: удар щитом.</returns>
        public bool Tick(float dt, bool held, float maxTap)
        {
            var tapped = false;
            if (held)
                heldFor = wasHeld ? heldFor + dt : 0f;
            else if (wasHeld)
                tapped = heldFor <= maxTap;
            wasHeld = held;
            return tapped;
        }

        /// <summary>
        /// Забыть нажатие (нет контроля, щит снят). Кнопка, зажатая в этот момент, — уже не короткое нажатие:
        /// её отпускание удара не даст.
        /// </summary>
        public void Reset(bool held = false)
        {
            wasHeld = held;
            heldFor = held ? float.MaxValue : 0f;
        }
    }
}
