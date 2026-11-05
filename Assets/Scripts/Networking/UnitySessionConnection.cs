using System;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.Core;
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
        private ISession _session;

        public int MaxPlayers { get; }
        public bool IsConnected => _session != null;
        public bool IsHost => _session?.IsHost ?? false;
        public string JoinCode => _session?.Code;

        public event Action<string> PlayerJoined;
        public event Action<string> PlayerLeft;
        public event Action Disconnected;

        public UnitySessionConnection(int maxPlayers)
        {
            MaxPlayers = maxPlayers;
        }

        public async Task<string> HostAsync()
        {
            EnsureNotConnected();
            await EnsureSignedInAsync();

            var options = new SessionOptions { MaxPlayers = MaxPlayers }.WithRelayNetwork();
            try
            {
                Attach(await MultiplayerService.Instance.CreateSessionAsync(options));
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
        }

        private void EnsureNotConnected()
        {
            if (_session != null)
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
            Disconnected?.Invoke();
        }
    }
}
