namespace GoldenMile.Networking
{
    /// <summary>
    /// Single access point to the active connection backend. To switch to Steam,
    /// change the implementation created here; nothing else in the game should change.
    /// </summary>
    public static class Connection
    {
        public const int MaxPlayers = 4;

        public static IConnectionService Service { get; } = new UnitySessionConnection(MaxPlayers);
    }
}
