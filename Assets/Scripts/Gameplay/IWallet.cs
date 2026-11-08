namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Whoever has money (the player's <c>PlayerWallet</c>). Lets things that pay or charge
    /// (the can recycler, later shops and fines) work without depending on the Player module.
    /// </summary>
    public interface IWallet
    {
        /// <summary>Dollars now (replicated: readable on every instance).</summary>
        int Money { get; }

        /// <summary>Server: adds <paramref name="amount"/> dollars (negative takes them away, never below 0).</summary>
        void Add(int amount);
    }
}
