namespace GoldenMile.Gameplay
{
    /// <summary>
    /// Who a player character is, as one number: the owning client's id for a human, or a bot id for an AI
    /// player (bots are player objects the server owns, so their client id would be the host's). Everything
    /// that tells players apart by id (<see cref="Hit.attacker"/>, <see cref="IIntoxicated.ClientId"/>,
    /// <see cref="ILawbreaker.ClientId"/>, the dartboard's thrower) uses this id. Bot ids never collide with
    /// client ids; an RPC aimed at one player's client must skip bot ids (<see cref="IsBot"/>).
    /// </summary>
    public static class PlayerIds
    {
        /// <summary>The first bot id; client ids stay far below it.</summary>
        public const ulong FirstBot = 1UL << 40;

        /// <summary>The id of bot number <paramref name="number"/> (1, 2, ...).</summary>
        public static ulong Bot(int number) => FirstBot + (ulong)number;

        /// <summary>Whether <paramref name="id"/> is a bot's (no client to send messages to).</summary>
        public static bool IsBot(ulong id) => id >= FirstBot && id != ulong.MaxValue;

        /// <summary>Bot number of <paramref name="id"/> (0 for a human).</summary>
        public static int BotNumber(ulong id) => IsBot(id) ? (int)(id - FirstBot) : 0;
    }
}
