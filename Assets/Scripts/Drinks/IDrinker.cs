namespace GoldenMile.Drinks
{
    /// <summary>
    /// Someone who can drink a served drink (the player's <c>PlayerDrinking</c>). Drinks code hands
    /// drinks over through this, so it does not depend on the player.
    /// </summary>
    public interface IDrinker
    {
        /// <summary>Not drinking or knocked down, so it can take a drink. Replicated state only.</summary>
        bool CanDrink { get; }

        /// <summary>Server only: start drinking <paramref name="drink"/>; its effect is applied when
        /// the drinking animation ends. False if the drinker is busy (the drink stays where it was).</summary>
        bool TryStartDrinking(DrinkData drink);
    }
}
