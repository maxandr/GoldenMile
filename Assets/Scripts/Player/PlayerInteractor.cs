using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Interact (E). The owner keeps <see cref="Focus"/> on the <see cref="Interactable"/> it is
    /// looking at (camera direction) within that interactable's range, which the HUD shows as a
    /// prompt; E asks the server to use it. The server checks the distance and
    /// <see cref="Interactable.CanInteract"/> again before calling <see cref="Interactable.Interact"/>.
    /// Nothing can be used while knocked down, drinking or playing darts.
    /// </summary>
    public class PlayerInteractor : NetworkBehaviour
    {
        [SerializeField] InputActionAsset actions;
        [SerializeField] PlayerKnockdown knockdown;
        [SerializeField] PlayerDrinking drinking;
        [SerializeField] PlayerDarts darts;

        [Tooltip("Largest angle (degrees) between the view direction and an interactable that still focuses it.")]
        [SerializeField] float maxViewAngle = 35f;
        [Tooltip("The server allows this much more distance than the range (the owner's position reaches it late).")]
        [SerializeField] float serverSlack = 1f;

        /// <summary>Seconds between searches for the focus: the town has hundreds of interactables.</summary>
        const float FocusInterval = 0.1f;

        InputAction interact;
        PlayerNetwork net;
        float nextFocus;

        /// <summary>What E would use now (owner only; null if nothing).</summary>
        public Interactable Focus { get; private set; }

        void Awake()
        {
            interact = actions.FindActionMap("Player", true).FindAction("Interact", true);
            net = GetComponent<PlayerNetwork>();
        }

        public override void OnNetworkSpawn()
        {
            // started, not performed: Interact has a Hold interaction, a tap must be enough.
            if (IsLocalHuman) interact.started += OnInteract;
        }

        public override void OnNetworkDespawn() => interact.started -= OnInteract;

        void OnInteract(InputAction.CallbackContext _)
        {
            Focus = FindFocus(); // the prompt may be up to one FocusInterval old
            if (Focus != null) InteractRpc(new NetworkBehaviourReference(Focus));
        }

        void Update()
        {
            if (!IsSpawned || !IsLocalHuman || Time.unscaledTime < nextFocus) return;
            nextFocus = Time.unscaledTime + FocusInterval;
            Focus = FindFocus();
        }

        bool IsLocalHuman => IsOwner && (net == null || !net.IsBot);

        bool Busy =>
            (knockdown != null && knockdown.IsKnockedDown)
            || (drinking != null && drinking.IsDrinking)
            || (darts != null && darts.IsPlaying);

        /// <summary>
        /// Owner, without input (an AI player): uses <paramref name="it"/> if it is in range and usable now,
        /// through the same server request as E. False when it cannot be used now.
        /// </summary>
        public bool TryInteract(Interactable it)
        {
            if (!IsSpawned || !IsOwner || it == null || Busy || !InRange(it, 0f) || !it.CanInteract(gameObject)) return false;
            InteractRpc(new NetworkBehaviourReference(it));
            return true;
        }

        /// <summary>Whether <paramref name="it"/> is near enough to use (feet within its range, at a reachable height).</summary>
        public bool InRange(Interactable it) => it != null && InRange(it, 0f);

        Interactable FindFocus()
        {
            if (Busy) return null;

            Transform view = Camera.main != null ? Camera.main.transform : transform;
            float minDot = Mathf.Cos(maxViewAngle * Mathf.Deg2Rad);
            Interactable best = null;
            float bestScore = float.MaxValue;
            foreach (var it in Interactable.All)
            {
                if (it == null || !InRange(it, 0f)) continue;
                Vector3 toIt = it.InteractPoint - view.position;
                float dot = Vector3.Dot(view.forward, toIt.normalized);
                if (dot < minDot) continue;
                if (!it.CanInteract(gameObject)) continue;
                float score = 1f - dot; // the one closest to the centre of the view
                if (score < bestScore) { bestScore = score; best = it; }
            }
            return best;
        }

        bool InRange(Interactable it, float slack)
        {
            Vector3 d = it.InteractPoint - transform.position;
            if (d.y < -1f || d.y > 2.5f) return false;
            d.y = 0f;
            float r = it.Range + slack;
            return d.sqrMagnitude <= r * r;
        }

        [Rpc(SendTo.Server)]
        void InteractRpc(NetworkBehaviourReference target, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (!target.TryGet(out Interactable it)) return;
            if (!InRange(it, serverSlack) || !it.CanInteract(gameObject)) return;
            it.Interact(gameObject);
        }
    }
}
