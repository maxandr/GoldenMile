using System;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Multiplayer;
using UnityEngine;

namespace GoldenMile.Networking
{
    /// <summary>
    /// <see cref="IConnectionService"/> backed by Unity Multiplayer Services: sessions with
    /// Relay networking. The session's network handler starts and stops the
    /// NetworkManager (host or client) automatically, so a NetworkManager must exist in
    /// the scene. Requires the project to be linked to a Unity Cloud project.
    /// </summary>
    public class UnitySessionConnection : IConnectionService
    {
        private const string SoloPlayerKey = "solo";

        private ISession _session;
        private bool _solo;
        private string _lastSessionId;

        public int MaxPlayers { get; }
        public bool IsConnected => _session != null || _solo;
        public bool IsHost => _solo || (_session?.IsHost ?? false);
        public bool IsSolo => _solo;
        public string JoinCode => _session?.Code;

        public event Action<string> PlayerJoined;
        public event Action<string> PlayerLeft;
        public event Action Disconnected;

        public UnitySessionConnection(int maxPlayers)
        {
            MaxPlayers = maxPlayers;
        }

        public async Task PlayAsync()
        {
            EnsureNotConnected();
            await EnsureSignedInAsync();
            SetJoinTicket(AuthenticationService.Instance.PlayerId);

            if (await TryReturnAsync()) return;

            // Timeout zero: try one quick join, and if no open game has room, create one at once.
            var quickJoin = new QuickJoinOptions { CreateSession = true };
            try
            {
                Attach(await MultiplayerService.Instance.MatchmakeSessionAsync(quickJoin, NewSessionOptions()));
            }
            catch (Exception e)
            {
                throw new ConnectionException($"Could not find or create a game: {e.Message}", e);
            }
        }

        /// <summary>
        /// Back to the game this player was last in, if it is still going: one the backend still counts
        /// them in (the connection dropped), or the one they left. A game that is over is simply skipped.
        /// </summary>
        private async Task<bool> TryReturnAsync()
        {
            try
            {
                foreach (string id in await MultiplayerService.Instance.GetJoinedSessionIdsAsync())
                {
                    Attach(await MultiplayerService.Instance.ReconnectToSessionAsync(id, new ReconnectSessionOptions()));
                    return true;
                }
            }
            catch (Exception e)
            {
                Debug.Log($"[Connection] Could not reconnect to a joined game: {e.Message}");
            }

            if (string.IsNullOrEmpty(_lastSessionId))
                return false;
            try
            {
                Attach(await MultiplayerService.Instance.JoinSessionByIdAsync(_lastSessionId));
                return true;
            }
            catch (Exception e)
            {
                Debug.Log($"[Connection] The last game is gone: {e.Message}");
                _lastSessionId = null;
                return false;
            }
        }

        /// <summary>Tells the server who is connecting and which town this client has loaded (<see cref="JoinTicket"/>).</summary>
        private static void SetJoinTicket(string playerKey)
        {
            var network = NetworkManager.Singleton;
            if (network == null)
                throw new ConnectionException("No NetworkManager in the scene.");
            var town = Town.TownLayout.Current;
            network.NetworkConfig.ConnectionData = JoinTicket.Encode(playerKey, town != null && town.Plan != null ? town.Plan.seed : 0);
        }

        public Task PlaySoloAsync()
        {
            EnsureNotConnected();

            var network = NetworkManager.Singleton;
            if (network == null)
                throw new ConnectionException("No NetworkManager in the scene.");
            SetJoinTicket(SoloPlayerKey);

            // A previous online game leaves the transport set to Relay; switch it back to a direct
            // connection on localhost. Port 0 lets the OS pick a free port, so several editor
            // instances can each play solo at the same time.
            if (network.NetworkConfig.NetworkTransport is UnityTransport transport)
                transport.SetConnectionData("127.0.0.1", 0, "127.0.0.1");

            if (!network.StartHost())
                throw new ConnectionException("Could not start a local game.");

            _solo = true;
            network.OnClientStopped += OnSoloStopped;
            return Task.CompletedTask;
        }

        private void OnSoloStopped(bool wasHost)
        {
            if (!_solo)
                return;
            _solo = false;
            if (NetworkManager.Singleton != null)
                NetworkManager.Singleton.OnClientStopped -= OnSoloStopped;
        }

        public async Task<string> HostAsync()
        {
            EnsureNotConnected();
            await EnsureSignedInAsync();
            SetJoinTicket(AuthenticationService.Instance.PlayerId);

            try
            {
                Attach(await MultiplayerService.Instance.CreateSessionAsync(NewSessionOptions()));
            }
            catch (Exception e)
            {
                throw new ConnectionException($"Could not create a game: {e.Message}", e);
            }

            return _session.Code;
        }

        public async Task JoinAsync(string joinCode)
        {
            if (string.IsNullOrWhiteSpace(joinCode))
                throw new ConnectionException("Join code is empty.");

            EnsureNotConnected();
            await EnsureSignedInAsync();
            SetJoinTicket(AuthenticationService.Instance.PlayerId);

            try
            {
                Attach(await MultiplayerService.Instance.JoinSessionByCodeAsync(joinCode.Trim().ToUpperInvariant()));
            }
            catch (Exception e)
            {
                throw new ConnectionException($"Could not join game '{joinCode}': {e.Message}", e);
            }
        }

        public async Task LeaveAsync()
        {
            if (_solo)
            {
                StopNetwork();
                OnSoloStopped(true);
                return;
            }

            if (_session == null)
                return;

            var session = _session;
            Detach();
            try
            {
                await session.LeaveAsync();
            }
            catch (Exception e)
            {
                // We are already detached locally; failing to notify the backend is not fatal.
                Debug.LogWarning($"[Connection] Error while leaving session: {e.Message}");
            }
            StopNetwork();
        }

        /// <summary>
        /// The session's network handler normally stops the NetworkManager itself; make sure it
        /// is stopped anyway, so a new game can be hosted or joined right after.
        /// </summary>
        private static void StopNetwork()
        {
            var network = NetworkManager.Singleton;
            if (network != null && network.IsListening && !network.ShutdownInProgress)
                network.Shutdown();
        }

        /// <summary>Open (public) game for <see cref="MaxPlayers"/>, networked through Relay.</summary>
        private SessionOptions NewSessionOptions() =>
            new SessionOptions { MaxPlayers = MaxPlayers, IsPrivate = false }.WithRelayNetwork();

        private void EnsureNotConnected()
        {
            if (IsConnected)
                throw new ConnectionException("Already in a game. Call LeaveAsync first.");
        }

        private static async Task EnsureSignedInAsync()
        {
            try
            {
                if (UnityServices.State == ServicesInitializationState.Uninitialized)
                {
                    var options = new InitializationOptions();
#if UNITY_EDITOR
                    // Multiplayer Play Mode virtual players would otherwise share one cached
                    // anonymous account, and a session refuses the same player joining twice.
                    options.SetProfile("editor_" + Guid.NewGuid().ToString("N").Substring(0, 16));
#endif
                    await UnityServices.InitializeAsync(options);
                }
                else if (UnityServices.State == ServicesInitializationState.Initializing)
                {
                    while (UnityServices.State == ServicesInitializationState.Initializing)
                        await Task.Yield();
                }

                if (!AuthenticationService.Instance.IsSignedIn)
                    await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }
            catch (Exception e)
            {
                throw new ConnectionException($"Could not sign in to Unity Services: {e.Message}", e);
            }
        }

        private void Attach(ISession session)
        {
            _session = session;
            // A game we host ends when we leave; only someone else's can be returned to.
            _lastSessionId = session.IsHost ? null : session.Id;
            _session.PlayerJoined += OnPlayerJoined;
            _session.PlayerHasLeft += OnPlayerLeft;
            _session.RemovedFromSession += OnLost;
            _session.Deleted += OnLost;
        }

        private void Detach()
        {
            if (_session == null)
                return;

            _session.PlayerJoined -= OnPlayerJoined;
            _session.PlayerHasLeft -= OnPlayerLeft;
            _session.RemovedFromSession -= OnLost;
            _session.Deleted -= OnLost;
            _session = null;
        }

        private void OnPlayerJoined(string playerId) => PlayerJoined?.Invoke(playerId);
        private void OnPlayerLeft(string playerId) => PlayerLeft?.Invoke(playerId);

        private void OnLost()
        {
            Detach();
            StopNetwork();
            Disconnected?.Invoke();
        }
    }
}
