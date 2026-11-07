using System;
using System.Threading.Tasks;

namespace GoldenMile.Networking
{
    /// <summary>
    /// Creating, joining and leaving a multiplayer game, independent of the backend
    /// (Unity Sessions + Relay now, Steam lobbies later). Gameplay code should only
    /// talk to this interface, never to a backend's API directly.
    /// </summary>
    public interface IConnectionService
    {
        /// <summary>Maximum number of players in one game, host included.</summary>
        int MaxPlayers { get; }

        bool IsConnected { get; }
        bool IsHost { get; }

        /// <summary>True in a local game started by <see cref="PlaySoloAsync"/>.</summary>
        bool IsSolo { get; }

        /// <summary>Code that friends enter to join; null when not connected.</summary>
        string JoinCode { get; }

        /// <summary>Raised with the backend's player ID when someone joins.</summary>
        event Action<string> PlayerJoined;

        /// <summary>Raised with the backend's player ID when someone leaves.</summary>
        event Action<string> PlayerLeft;

        /// <summary>Raised when this client loses the game (kicked, host closed it, connection dropped).</summary>
        event Action Disconnected;

        /// <summary>
        /// Joins any open game that has room; if there is none, hosts a new open game
        /// that the next player to call this will join. No join code needed.
        /// </summary>
        /// <exception cref="ConnectionException">No game could be joined or created.</exception>
        Task PlayAsync();

        /// <summary>
        /// Starts a local game with this client as host, without any online service: no sign-in,
        /// no matchmaking, nobody else can join. Starts at once, for testing and single player.
        /// </summary>
        /// <exception cref="ConnectionException">The local game could not be started.</exception>
        Task PlaySoloAsync();

        /// <summary>Creates a game with this client as host and returns its join code.</summary>
        /// <exception cref="ConnectionException">The game could not be created.</exception>
        Task<string> HostAsync();

        /// <summary>Joins a friend's game by its join code.</summary>
        /// <exception cref="ConnectionException">The game could not be joined.</exception>
        Task JoinAsync(string joinCode);

        /// <summary>Leaves the current game. Does nothing when not connected.</summary>
        Task LeaveAsync();
    }

    public class ConnectionException : Exception
    {
        public ConnectionException(string message, Exception inner = null) : base(message, inner) { }
    }
}
