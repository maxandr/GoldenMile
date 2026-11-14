using GoldenMile.Networking;
using Unity.Netcode;

namespace GoldenMile.Player
{
    /// <summary>
    /// Server: when the player leaves (or the host stops) hands their position, vitals, money and
    /// inventory to <see cref="PlayerSpawner"/>, and gives them back when the same player connects
    /// again, so leaving and coming back continues the game instead of starting over.
    /// </summary>
    public class PlayerPersistence : NetworkBehaviour
    {
        bool kept;

        // A bot is nobody's to come back to (and its client id is the host's): nothing is kept or restored.
        bool IsBot => PlayerControl.IsBot(this);

        public override void OnNetworkSpawn()
        {
            if (!IsServer || IsBot) return;
            kept = false;
            NetworkManager.OnPreShutdown += Keep;
        }

        protected override void OnNetworkPostSpawn()
        {
            if (!IsServer || IsBot || PlayerSpawner.Instance == null) return;
            if (!PlayerSpawner.Instance.TryTakeBack(OwnerClientId, out PlayerReturnData data)) return;
            GetComponent<PlayerVitals>().ServerRestore(data.health, data.intoxication, data.bladder);
            GetComponent<PlayerWallet>().ServerSet(data.money);
            GetComponent<PlayerInventory>().ServerRestore(data.slots);
            if (data.jailSecondsLeft > 0f && TryGetComponent(out PlayerLaw law))
                law.ServerRestoreSentence(data.jailSecondsLeft, data.releasePosition, data.releaseYaw);
        }

        public override void OnNetworkPreDespawn()
        {
            if (IsServer && !IsBot) Keep();
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer && NetworkManager != null) NetworkManager.OnPreShutdown -= Keep;
        }

        void Keep()
        {
            if (kept || PlayerSpawner.Instance == null) return;
            kept = true;
            var vitals = GetComponent<PlayerVitals>();
            var data = new PlayerReturnData
            {
                position = transform.position,
                rotation = transform.rotation,
                health = vitals.ServerHealth,
                intoxication = vitals.ServerIntoxication,
                bladder = vitals.ServerBladder,
                money = GetComponent<PlayerWallet>().Money,
                // Taken out: it goes with the player and does not fall where they stood.
                slots = GetComponent<PlayerInventory>().ServerTakeAll(),
            };
            // A sentence (or an arrest on its way) goes with the player: position becomes the cell.
            if (TryGetComponent(out PlayerLaw law)) law.ServerFillReturnData(data);
            PlayerSpawner.Instance.Keep(OwnerClientId, data);
        }
    }
}
