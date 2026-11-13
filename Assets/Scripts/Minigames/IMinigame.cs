namespace GoldenMile.Minigames
{
    public enum MinigameOutcome { Playing, Won, Lost }

    /// <summary>
    /// Rules of a one-button minigame, free of Unity so it can be driven and tested anywhere.
    /// The view ticks it with unscaled time and forwards the Hit button to <see cref="Press"/>.
    /// </summary>
    public interface IMinigame
    {
        MinigameOutcome State { get; }
        /// <summary>Bumped on every change worth redrawing a cached picture for.</summary>
        int Version { get; }
        void Tick(float deltaTime);
        /// <summary>The player pressed Hit. Returns true if the press scored.</summary>
        bool Press();
    }
}
