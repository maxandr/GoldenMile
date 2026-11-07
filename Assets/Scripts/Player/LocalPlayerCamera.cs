using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>Points the scene's ThirdPersonCamera at this client's own player when it spawns.</summary>
    [RequireComponent(typeof(ThirdPersonCamera))]
    public class LocalPlayerCamera : MonoBehaviour
    {
        ThirdPersonCamera orbit;

        void Awake() => orbit = GetComponent<ThirdPersonCamera>();

        void OnEnable()
        {
            PlayerNetwork.LocalPlayerSpawned += Follow;
            PlayerNetwork.LocalPlayerDespawned += Release;
            if (PlayerNetwork.Local != null) Follow(PlayerNetwork.Local);
        }

        void OnDisable()
        {
            PlayerNetwork.LocalPlayerSpawned -= Follow;
            PlayerNetwork.LocalPlayerDespawned -= Release;
        }

        void Follow(PlayerNetwork player) => orbit.SetTarget(player.transform);
        void Release(PlayerNetwork player) => orbit.SetTarget(null);
    }
}
