namespace GoldenMile.Darts
{
    /// <summary>
    /// Someone who can play darts (the player's <c>PlayerDarts</c>). The board starts a game
    /// through this, so Darts does not depend on the player.
    /// </summary>
    public interface IDartThrower
    {
        /// <summary>Free to start a game (not busy, not knocked down). Replicated state only.</summary>
        bool CanPlayDarts { get; }

        /// <summary>Server only: <paramref name="board"/> is now this player's; the owner steps up to the oche.</summary>
        void BeginDarts(Dartboard board);
    }
}
