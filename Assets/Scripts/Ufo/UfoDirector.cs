using System.Collections.Generic;
using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Ufo
{
    /// <summary>
    /// Server: a game event (<see cref="IGameEvent"/>, paced by the GameEventDirector on the same object): sends a
    /// flying saucer (<see cref="UfoSaucer"/>) for someone: a player, or a townsperson near a player (so that
    /// somebody is there to see it and to save them). One saucer at a time; the cooldown is counted from when
    /// the visit started. Sits on the NetworkManager (UfoPrefabBuilder adds it, with the GameEventDirector);
    /// the prefab must be in the network prefab list.
    /// Cheats (host only, editor and development builds): U sends a saucer at once, for anyone as a normal
    /// visit would pick; I sends one for a player only (the host's own if possible), appearing close by.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class UfoDirector : MonoBehaviour, IGameEvent
    {
        [SerializeField] GameObject saucerPrefab;
        [Tooltip("How likely a visit is picked by the game event director, against the other events.")]
        [SerializeField, Min(0f)] float weight = 2f;
        [Tooltip("Seconds from the start of a game to the first visit (min, max).")]
        [SerializeField] Vector2 firstVisit = new(90f, 180f);
        [Tooltip("Seconds between visits (min, max).")]
        [SerializeField] Vector2 interval = new(150f, 300f);
        [Tooltip("How often it comes for a player rather than for a townsperson.")]
        [SerializeField, Range(0f, 1f)] float playerChance = 0.35f;
        [Tooltip("Townsfolk this close to a player (m) can be picked.")]
        [SerializeField] float witnessRadius = 40f;
        [Tooltip("It appears this far away (m) and this high above its victim, beyond the fog.")]
        [SerializeField] float approachDistance = 150f, approachHeight = 34f;

        NetworkManager network;
        UfoSaucer saucer;
        bool running;
        readonly List<IAbductable> players = new(), townsfolk = new();

        public string EventName => "Flying saucer";
        public float Weight => weight;
        public Vector2 FirstDelay => firstVisit;
        public Vector2 Cooldown => interval;
        public int MaxRunning(int players) => 1;
        public int Running => saucer != null ? 1 : 0;
        public bool TryStart() => running && saucer == null && Launch();

        void Awake()
        {
            network = GetComponent<NetworkManager>();
            network.OnServerStarted += OnServerStarted;
            network.OnServerStopped += OnServerStopped;
        }

        void OnDestroy()
        {
            if (network == null) return;
            network.OnServerStarted -= OnServerStarted;
            network.OnServerStopped -= OnServerStopped;
        }

        void OnServerStarted()
        {
            running = saucerPrefab != null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            anyoneAction = BindCheat("Cheats/SummonUfo", OnSummonAnyone);
            playerAction = BindCheat("Cheats/SummonUfoForPlayer", OnSummonPlayer);
#endif
        }

        void OnServerStopped(bool wasHost)
        {
            running = false;
            saucer = null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (anyoneAction != null) anyoneAction.performed -= OnSummonAnyone;
            if (playerAction != null) playerAction.performed -= OnSummonPlayer;
            anyoneAction = playerAction = null;
#endif
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        InputAction anyoneAction;  // Cheats/SummonUfo (U): a visit as usual, for anyone, at once
        InputAction playerAction;  // Cheats/SummonUfoForPlayer (I): for a player only, appearing close by

        static InputAction BindCheat(string name, System.Action<InputAction.CallbackContext> handler)
        {
            InputAction action = InputSystem.actions?.FindAction(name);
            if (action == null)
            {
                Debug.LogWarning($"[UfoDirector] {name} is not in the project-wide input actions; its key will do nothing.");
                return null;
            }
            action.performed += handler;
            action.Enable();
            return action;
        }

        void OnSummonAnyone(InputAction.CallbackContext _)
        {
            if (running && saucer == null && !Launch()) Debug.Log("[UfoDirector] Nobody out in the open to come for.");
        }

        void OnSummonPlayer(InputAction.CallbackContext _)
        {
            if (!running) { Debug.Log("[UfoDirector] Summon for a player: not running (no saucer prefab, or the server is not started)."); return; }
            if (saucer != null) { Debug.Log("[UfoDirector] Summon for a player: a saucer is already on its way."); return; }
            // Close and low, so it is in sight at once (a normal visit comes in from beyond the fog).
            if (Launch(playersOnly: true, near: true)) Debug.Log("[UfoDirector] Summon for a player: saucer sent.");
            else Debug.Log("[UfoDirector] Summon for a player: no player can be taken now (knocked down, or already in a beam).");
        }
#endif

        /// <summary>Server: sends a saucer for someone now; false if there is nobody to come for. <paramref name="near"/>: it appears 45 m away and 24 m up. <paramref name="playersOnly"/>: for a player (the host's own if they can be taken), never a townsperson.</summary>
        public bool Launch(bool playersOnly = false, bool near = false)
        {
            IAbductable prey = PickVictim(playersOnly);
            if (prey == null) return false;

            Vector2 from = Random.insideUnitCircle.normalized * (near ? 45f : approachDistance);
            Vector3 over = prey.transform.position;
            Vector3 position = over + new Vector3(from.x, near ? 24f : approachHeight, from.y);
            var go = Instantiate(saucerPrefab, position, Quaternion.LookRotation(new Vector3(-from.x, 0f, -from.y)));
            saucer = go.GetComponent<UfoSaucer>();
            saucer.Prepare(prey);
            go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
            return true;
        }

        IAbductable PickVictim(bool playersOnly)
        {
            players.Clear();
            townsfolk.Clear();
            foreach (IAbductable a in Abductables.All)
            {
                if (Abductables.IsGone(a) || !a.CanBeAbducted) continue;
                if (((Component)a).TryGetComponent(out NetworkObject o) && o.IsPlayerObject) players.Add(a);
                else if (NearAPlayer(a.transform.position)) townsfolk.Add(a);
            }
            if (playersOnly)
            {
                IAbductable host = players.Find(p => ((Component)p).GetComponent<NetworkObject>().OwnerClientId == NetworkManager.ServerClientId);
                return host ?? (players.Count > 0 ? players[Random.Range(0, players.Count)] : null);
            }
            bool wantPlayer = Random.value < playerChance;
            List<IAbductable> pool = wantPlayer && players.Count > 0 || townsfolk.Count == 0 ? players : townsfolk;
            return pool.Count > 0 ? pool[Random.Range(0, pool.Count)] : null;
        }

        bool NearAPlayer(Vector3 point)
        {
            foreach (NetworkClient client in network.ConnectedClientsList)
                if (client.PlayerObject != null && (client.PlayerObject.transform.position - point).sqrMagnitude <= witnessRadius * witnessRadius)
                    return true;
            return false;
        }
    }
}
