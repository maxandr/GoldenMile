using GoldenMile.Darts;
using GoldenMile.Gameplay;
using GoldenMile.Items;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// The player's inventory: <see cref="Size"/> slots, each empty or holding a stack of one kind of item
    /// (up to <see cref="ItemData.MaxStack"/>, 10; a picked-up item joins a stack of its kind first)
    /// (<see cref="ItemData"/>, sent as its <see cref="ItemDatabase"/> id). Implements
    /// <see cref="IItemHolder"/>, so E on an <see cref="ItemPickup"/> puts the item here.
    ///
    /// Server-authoritative contents (ADR 0001): <c>slots</c> is a NetworkList that only the server
    /// changes (pick up, throw, drop). The selected slot is owner-written (keys 1-5, the gamepad
    /// d-pad cycles; the selected key again empties the hands), so switching feels instant.
    /// The selected item is shown in the right hand on every client (<see cref="ItemData.HeldPrefab"/>
    /// under <see cref="grip"/>), hidden while drinking or knocked down.
    ///
    /// Attack (LMB) uses the item in the hand. Melee (the cue): the upper-body Item layer plays Swing
    /// (bool Swinging; a cue in the hand also holds the Ready stance, bool HoldMelee); at the blow
    /// the owner sends its chest and aim to the server, which sweeps the volume in front and strikes
    /// what is there (<see cref="IHittable"/>: damage and knockdown; loose items get a push).
    /// Throw (a ball): plays Throw (bool Throwing); at the release the owner sends the hand position
    /// and the velocity towards what the crosshair is on; the server takes the item out of the slot,
    /// spawns its world prefab and launches it (<see cref="ItemPickup.ServerLaunch"/>).
    /// Q drops one item of the stack in the hand in front of the player; a throw uses one. When the player leaves,
    /// <see cref="PlayerPersistence"/> keeps everything for their return (anything still here then falls where they stood).
    /// </summary>
    public class PlayerInventory : NetworkBehaviour, IItemHolder
    {
        public const int Size = 5;

        [SerializeField] InputActionAsset actions;
        [SerializeField] ItemDatabase database;
        [SerializeField] Animator animator;
        [Tooltip("The right fist (PlayerPrefabBuilder): held items go here, grip at the origin, along +Y.")]
        [SerializeField] Transform grip;
        [Tooltip("The left fist: a two-handed item (the cue) runs from it through the right one.")]
        [SerializeField] Transform leftGrip;
        [Tooltip("Farther apart than this (m) the hands are not both on a two-handed item.")]
        [SerializeField] float maxHandsApart = 0.7f;
        [SerializeField] PlayerKnockdown knockdown;
        [SerializeField] PlayerDrinking drinking;
        [SerializeField] PlayerDarts darts;

        [Tooltip("The swing / throw bool is cleared this long before the clip ends, so the layer blends out.")]
        [SerializeField] float blendOut = 0.25f;
        [Tooltip("Where a dropped item appears, relative to the player.")]
        [SerializeField] Vector3 dropOffset = new(0f, 1.1f, 0.55f);
        [Tooltip("The server refuses blows / throws sent from farther than this from the player (m).")]
        [SerializeField] float maxActionDistance = 2.5f;

        static readonly int SwingingId = Animator.StringToHash("Swinging");
        static readonly int ThrowingId = Animator.StringToHash("Throwing");
        static readonly int HoldMeleeId = Animator.StringToHash("HoldMelee");

        readonly NetworkList<int> slots = new();
        readonly NetworkVariable<int> selected = new(-1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        InputAction attack, drop, previous, next;
        readonly InputAction[] slotKeys = new InputAction[Size];
        readonly System.Action<InputAction.CallbackContext>[] slotHandlers = new System.Action<InputAction.CallbackContext>[Size];

        // Owner: the item being used now.
        ItemData using_;
        float useTimer, nextUseAt;
        bool actionDone;
        int thrownSlot = -1; // owner: the slot whose item has left the hand (until the server empties it)

        // Every client: the model in the hand.
        GameObject heldModel;
        int heldId = ItemDatabase.None;

        // Server: when the last blow / throw happened.
        float serverNextActionAt;

        readonly Collider[] overlap = new Collider[32];

        /// <summary>The selected slot, or -1 (empty hands).</summary>
        public int Selected => selected.Value;
        public ItemDatabase Database => database;
        /// <summary>The item id in slot <paramref name="i"/>, or <see cref="ItemDatabase.None"/>.</summary>
        public int SlotItem(int i) => i >= 0 && i < slots.Count ? IdOf(slots[i]) : ItemDatabase.None;
        /// <summary>How many items are stacked in slot <paramref name="i"/> (0 when empty).</summary>
        public int SlotCount(int i) => i >= 0 && i < slots.Count ? CountIn(slots[i]) : 0;

        // A slot is one int: the item id in the low 16 bits and the stack size above them, so the id
        // and the count always arrive together. Empty = ItemDatabase.None.
        const int CountShift = 16, IdMask = 0xFFFF;
        static int Pack(int id, int count) => count <= 0 || id < 0 ? ItemDatabase.None : (count << CountShift) | id;
        static int IdOf(int slot) => slot < 0 ? ItemDatabase.None : slot & IdMask;
        static int CountIn(int slot) => slot < 0 ? 0 : slot >> CountShift;
        /// <summary>The item in the hand, or null.</summary>
        public ItemData Current => database != null ? database.Get(SlotItem(selected.Value)) : null;
        /// <summary>Owner: an item is being swung or thrown.</summary>
        public bool IsUsing => using_ != null;

        public bool HasRoomFor(ItemData item) => IsSpawned && database != null && FreeSlotFor(database.IdOf(item), item) >= 0;

        /// <summary>The slot <paramref name="item"/> would go to: a stack of it with room (the one in the hand first), else an empty slot (the hand first); -1 if none.</summary>
        int FreeSlotFor(int id, ItemData item)
        {
            if (id == ItemDatabase.None || item == null) return -1;
            int sel = selected.Value;
            if (sel >= 0 && sel < slots.Count && SlotItem(sel) == id && SlotCount(sel) < item.MaxStack) return sel;
            for (int i = 0; i < slots.Count; i++)
                if (SlotItem(i) == id && SlotCount(i) < item.MaxStack) return i;
            if (sel >= 0 && sel < slots.Count && slots[sel] == ItemDatabase.None) return sel;
            for (int i = 0; i < slots.Count; i++)
                if (slots[i] == ItemDatabase.None) return i;
            return -1;
        }

        bool Busy =>
            (knockdown != null && knockdown.IsKnockedDown)
            || (drinking != null && drinking.IsDrinking)
            || (darts != null && darts.IsPlaying);

        PlayerNetwork net;
        // Owner of a bot: where its swing / throw goes (a human's goes where the camera looks).
        Vector3 botAim;

        /// <summary>Who strikes with these items (<see cref="GoldenMile.Gameplay.PlayerIds"/>).</summary>
        ulong PlayerId => net != null ? net.PlayerId : OwnerClientId;
        Transform AimView => net != null && net.IsBot ? null : (Camera.main != null ? Camera.main.transform : null);

        void Awake()
        {
            net = GetComponent<PlayerNetwork>();
            var map = actions.FindActionMap("Player", true);
            attack = map.FindAction("Attack", true);
            drop = map.FindAction("Drop", true);
            previous = map.FindAction("Previous", true);
            next = map.FindAction("Next", true);
            for (int i = 0; i < Size; i++)
            {
                int slot = i;
                slotKeys[i] = map.FindAction("Slot" + (i + 1), true);
                slotHandlers[i] = _ => Select(slot);
            }
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer && slots.Count == 0)
                for (int i = 0; i < Size; i++) slots.Add(ItemDatabase.None);
            slots.OnListChanged += OnSlotsChanged;

            if (!IsOwner || (net != null && net.IsBot)) return;
            attack.started += OnAttack;
            drop.performed += OnDrop;
            previous.performed += OnPrevious;
            next.performed += OnNext;
            for (int i = 0; i < Size; i++) slotKeys[i].performed += slotHandlers[i];
        }

        public override void OnNetworkDespawn()
        {
            slots.OnListChanged -= OnSlotsChanged;
            attack.started -= OnAttack;
            drop.performed -= OnDrop;
            previous.performed -= OnPrevious;
            next.performed -= OnNext;
            for (int i = 0; i < Size; i++) slotKeys[i].performed -= slotHandlers[i];

            // Leaving: everything carried falls where the player stood.
            if (IsServer && NetworkManager != null && !NetworkManager.ShutdownInProgress)
                for (int i = 0; i < slots.Count; i++) ServerDropSlot(i, default, all: true);
            ShowHeld(ItemDatabase.None);
        }

        // ---------------------------------------------------------------- server

        public bool TryAdd(ItemData item)
        {
            if (!IsServer || database == null) return false;
            int id = database.IdOf(item);
            if (id == ItemDatabase.None) { Debug.LogWarning($"[PlayerInventory] {item} is not in the item database.", this); return false; }
            int slot = FreeSlotFor(id, item);
            if (slot < 0) return false;
            slots[slot] = Pack(id, SlotCount(slot) + 1);
            return true;
        }

        public int CountOf(ItemData item)
        {
            if (!IsSpawned || database == null || item == null) return 0;
            int id = database.IdOf(item), n = 0;
            for (int i = 0; i < slots.Count; i++) if (SlotItem(i) == id) n += SlotCount(i);
            return n;
        }

        public int RemoveAll(ItemData item)
        {
            if (!IsServer || database == null || item == null) return 0;
            int id = database.IdOf(item), n = 0;
            for (int i = 0; i < slots.Count; i++)
                if (SlotItem(i) == id) { n += SlotCount(i); slots[i] = ItemDatabase.None; }
            return n;
        }

        /// <summary>Server: empties every slot and returns what they held (packed), to give back with <see cref="ServerRestore"/>.</summary>
        public int[] ServerTakeAll()
        {
            var contents = new int[slots.Count];
            for (int i = 0; i < contents.Length; i++)
            {
                contents[i] = slots[i];
                if (IsServer) slots[i] = ItemDatabase.None;
            }
            return contents;
        }

        /// <summary>Server: the slots a returning player left with.</summary>
        public void ServerRestore(int[] contents)
        {
            if (!IsServer || contents == null) return;
            for (int i = 0; i < contents.Length && i < slots.Count; i++) slots[i] = contents[i];
        }

        /// <summary>Server: takes one item out of the stack in <paramref name="slot"/>.</summary>
        void TakeOne(int slot) => slots[slot] = Pack(SlotItem(slot), SlotCount(slot) - 1);

        /// <summary>Server: gives <paramref name="item"/> to the player; with no free slot it falls at their feet.</summary>
        public void ServerGive(ItemData item)
        {
            if (!IsServer || item == null || TryAdd(item) || item.WorldPrefab == null) return;
            var pickup = Instantiate(item.WorldPrefab, transform.TransformPoint(dropOffset), transform.rotation);
            pickup.NetworkObject.Spawn(true);
            pickup.ServerLaunch(transform.forward * 0.5f, transform, PlayerId);
        }

        /// <summary>Server: one item of the stack in <paramref name="slot"/> (all of them with <paramref name="all"/>)
        /// falls out in front of the player (with <paramref name="velocity"/>).</summary>
        void ServerDropSlot(int slot, Vector3 velocity = default, bool all = false)
        {
            var item = database != null ? database.Get(SlotItem(slot)) : null;
            if (item == null) return;
            int n = all ? SlotCount(slot) : 1;
            for (int k = 0; k < n; k++)
            {
                TakeOne(slot);
                if (item.WorldPrefab == null) continue;
                // A pile spreads out a little instead of spawning inside itself.
                Vector3 at = transform.TransformPoint(dropOffset + new Vector3((k % 3 - 1) * 0.15f, 0.12f * (k / 3), 0f));
                var pickup = Instantiate(item.WorldPrefab, at, transform.rotation);
                pickup.NetworkObject.Spawn(true);
                pickup.ServerLaunch(velocity, transform, PlayerId);
            }
        }

        [Rpc(SendTo.Server)]
        void DropRpc(int slot, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            ServerDropSlot(slot, transform.forward * 1.5f);
        }

        /// <summary>The blow of a melee item lands: strike what is in front of <paramref name="chest"/> along <paramref name="aim"/>.</summary>
        [Rpc(SendTo.Server)]
        void StrikeRpc(int slot, Vector3 chest, Vector3 aim, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            var item = database != null ? database.Get(SlotItem(slot)) : null;
            if (item == null || item.Use != ItemUse.Melee || !ServerMayAct(item, chest)) return;

            aim = aim.sqrMagnitude > 1e-4f ? aim.normalized : transform.forward;
            Vector3 end = chest + aim * item.Reach;
            int n = Physics.OverlapCapsuleNonAlloc(chest + aim * item.SweepRadius, end, item.SweepRadius, overlap, ~0, QueryTriggerInteraction.Ignore);
            var struck = new System.Collections.Generic.HashSet<Object>();
            Vector3 flat = new Vector3(aim.x, 0f, aim.z);
            flat = flat.sqrMagnitude > 1e-4f ? flat.normalized : transform.forward;
            for (int i = 0; i < n; i++)
            {
                var c = overlap[i];
                if (c.transform.IsChildOf(transform)) continue;
                if (Impact.IsStrikable(c))
                {
                    var root = (Object)Impact.TargetOf(c) ?? c;
                    if (!struck.Add(root)) continue;
                    Vector3 launch = item.KnockdownSpeed > 0f ? flat * item.KnockdownSpeed + Vector3.up * (item.KnockdownSpeed * 0.4f) : Vector3.zero;
                    Impact.Strike(c, new Hit
                    {
                        damage = item.Damage, knockdown = launch, attacker = PlayerId,
                        point = c.ClosestPoint(chest + aim * (item.Reach * 0.5f)), impulse = flat * item.ImpactSpeed,
                    });
                    continue;
                }
                var pickup = c.GetComponentInParent<ItemPickup>();
                if (pickup != null && struck.Add(pickup))
                {
                    pickup.ServerWake();
                    if (c.attachedRigidbody != null) c.attachedRigidbody.linearVelocity = aim * item.PushSpeed + Vector3.up * 0.5f;
                    continue;
                }
                var rb = c.attachedRigidbody;
                if (rb != null && !rb.isKinematic && struck.Add(rb))
                    rb.AddForce(aim * item.PushSpeed, ForceMode.VelocityChange);
            }
        }

        /// <summary>A thrown item leaves the hand at <paramref name="origin"/> with <paramref name="velocity"/>.</summary>
        [Rpc(SendTo.Server)]
        void ThrowRpc(int slot, Vector3 origin, Vector3 velocity, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            var item = database != null ? database.Get(SlotItem(slot)) : null;
            if (item == null || item.Use != ItemUse.Throw || item.WorldPrefab == null || !ServerMayAct(item, origin)) return;
            if (velocity.magnitude > item.ThrowSpeed * 1.5f) velocity = velocity.normalized * item.ThrowSpeed;

            TakeOne(slot);
            var pickup = Instantiate(item.WorldPrefab, origin, Random.rotation);
            pickup.NetworkObject.Spawn(true);
            pickup.ServerLaunch(velocity, transform, PlayerId);
        }

        bool ServerMayAct(ItemData item, Vector3 from)
        {
            if (Time.time < serverNextActionAt) return false;
            if ((from - transform.position).sqrMagnitude > maxActionDistance * maxActionDistance) return false;
            if (knockdown != null && knockdown.IsKnockedDown) return false;
            serverNextActionAt = Time.time + Mathf.Max(0.2f, item.UseDuration * 0.6f);
            return true;
        }

        // ---------------------------------------------------------------- owner

        void Select(int slot)
        {
            if (!IsOwner || IsUsing || (darts != null && darts.IsPlaying)) return;
            selected.Value = selected.Value == slot ? -1 : slot;
        }

        void OnPrevious(InputAction.CallbackContext _) => Cycle(-1);
        void OnNext(InputAction.CallbackContext _) => Cycle(1);

        void Cycle(int step)
        {
            if (!IsOwner || IsUsing || (darts != null && darts.IsPlaying)) return;
            int s = selected.Value < 0 ? (step > 0 ? -1 : Size) : selected.Value;
            selected.Value = (s + step + Size) % Size;
        }

        void OnDrop(InputAction.CallbackContext _)
        {
            if (IsUsing || Busy || Current == null) return;
            DropRpc(selected.Value);
        }

        void OnSlotsChanged(NetworkListEvent<int> change)
        {
            if (!IsOwner) return;
            // The server took the thrown item out of its stack: the next one of the stack shows in the hand.
            if (thrownSlot >= 0 && change.Index == thrownSlot) thrownSlot = -1;
            // Picked something up with empty hands: take it in the hand.
            bool added = change.Type == NetworkListEvent<int>.EventType.Value && change.Value != ItemDatabase.None;
            if (added && !IsUsing && Current == null) selected.Value = change.Index;
        }

        void OnAttack(InputAction.CallbackContext _)
        {
            if (InputCapture.Buttons || Cursor.lockState != CursorLockMode.Locked) return;
            var cam = Camera.main;
            StartUse(cam != null ? cam.transform.forward : transform.forward);
        }

        /// <summary>Owner, without input (an AI player): selects slot <paramref name="slot"/> (-1 empties the hands).</summary>
        public void SelectSlot(int slot)
        {
            if (!IsOwner || IsUsing || (darts != null && darts.IsPlaying)) return;
            selected.Value = slot >= 0 && slot < Size ? slot : -1;
        }

        /// <summary>
        /// Owner, without input (an AI player): swings or throws the item in the hand along <paramref name="aim"/>
        /// (a world direction; a throw flies to the first thing along it). False if nothing can be used now.
        /// </summary>
        public bool TryUse(Vector3 aim)
        {
            if (!IsOwner || aim.sqrMagnitude < 1e-6f) return false;
            botAim = aim.normalized;
            return StartUse(botAim);
        }

        bool StartUse(Vector3 aim)
        {
            var item = Current;
            if (item == null || IsUsing || Busy || Time.time < nextUseAt) return false;
            using_ = item;
            useTimer = 0f;
            actionDone = false;
            nextUseAt = Time.time + item.UseDuration;
            animator.SetBool(item.Use == ItemUse.Melee ? SwingingId : ThrowingId, true);

            // Strike / throw the way the camera (a bot: its aim) looks: the body turns to it.
            Vector3 f = aim; f.y = 0f;
            if (f.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(f);
            return true;
        }

        void Update()
        {
            if (!IsSpawned) return;
            if (IsOwner) OwnerUpdate();
        }

        void OwnerUpdate()
        {
            ItemData current = Current;
            animator.SetBool(HoldMeleeId, current != null && current.Use == ItemUse.Melee && !Busy);

            if (using_ == null) return;
            if (knockdown != null && knockdown.IsKnockedDown) { EndUse(); return; }

            useTimer += Time.deltaTime;
            if (!actionDone && useTimer >= using_.ActionTime)
            {
                actionDone = true;
                Act(using_);
            }
            if (useTimer >= using_.UseDuration - blendOut)
                animator.SetBool(using_.Use == ItemUse.Melee ? SwingingId : ThrowingId, false);
            if (useTimer >= using_.UseDuration) EndUse();
        }

        void EndUse()
        {
            animator.SetBool(SwingingId, false);
            animator.SetBool(ThrowingId, false);
            using_ = null;
        }

        void Act(ItemData item)
        {
            int slot = selected.Value;
            if (database.Get(SlotItem(slot)) != item) return; // switched away meanwhile
            // A human aims with the camera; a bot from its eyes along the aim it was given.
            Transform cam = AimView;
            Vector3 eye = cam != null ? cam.position : transform.position + Vector3.up * 1.6f;
            Vector3 forward = cam != null ? cam.forward : (botAim.sqrMagnitude > 1e-4f ? botAim : transform.forward);
            if (item.Use == ItemUse.Melee)
            {
                StrikeRpc(slot, transform.position + Vector3.up * 1.0f, forward);
                return;
            }

            // Throw towards whatever the centre of the view is on.
            Vector3 origin = grip != null ? grip.position : transform.position + Vector3.up * 1.5f;
            var ray = new Ray(eye, forward);
            Vector3 target = ray.GetPoint(40f);
            float best = 40f;
            foreach (var h in Physics.RaycastAll(ray, 40f, ~0, QueryTriggerInteraction.Ignore))
                if (!h.collider.transform.IsChildOf(transform) && h.distance < best && h.distance > 0.3f) { best = h.distance; target = h.point; }
            Vector3 velocity = DartFlight.Aim(origin, target, item.ThrowSpeed);
            thrownSlot = slot;
            ThrowRpc(slot, origin, velocity);
        }

        // ---------------------------------------------------------------- every client

        void LateUpdate()
        {
            if (!IsSpawned) return;
            int id = SlotItem(selected.Value);
            bool hidden = (knockdown != null && knockdown.IsKnockedDown)
                          || (drinking != null && drinking.IsDrinking)
                          || (IsOwner && darts != null && darts.IsPlaying)
                          || (IsOwner && thrownSlot >= 0 && thrownSlot == selected.Value);
            ShowHeld(hidden ? ItemDatabase.None : id);
            if (heldModel != null) AimTwoHanded(database.Get(heldId));
        }

        /// <summary>
        /// A two-handed item (the cue) runs through both fists, whatever the animation does: from a
        /// little past the left grip (the butt) through the right one, so the swing clip's hands always
        /// hold it. If the hands are too far apart to share a handle, it stays in the right hand as built.
        /// </summary>
        void AimTwoHanded(ItemData item)
        {
            Transform model = heldModel.transform;
            if (item == null || !item.TwoHanded || leftGrip == null)
            {
                model.localPosition = Vector3.zero;
                model.localRotation = Quaternion.identity;
                return;
            }
            Vector3 low = leftGrip.position, high = grip.position;
            Vector3 axis = high - low;
            float apart = axis.magnitude;
            if (apart < 0.03f || apart > maxHandsApart)
            {
                model.localPosition = Vector3.zero;
                model.localRotation = Quaternion.identity;
                return;
            }
            axis /= apart;
            // The held prefab's origin is GripFromButt up the item from its butt.
            Vector3 butt = low - axis * item.ButtOverhang;
            model.SetPositionAndRotation(butt + axis * item.GripFromButt, Quaternion.FromToRotation(grip.up, axis) * grip.rotation);
        }

        void ShowHeld(int id)
        {
            if (id == heldId) return;
            heldId = id;
            if (heldModel != null) Destroy(heldModel);
            heldModel = null;
            var item = database != null ? database.Get(id) : null;
            if (item == null || item.HeldPrefab == null || grip == null) return;
            heldModel = Instantiate(item.HeldPrefab, grip, false);
            heldModel.transform.localPosition = Vector3.zero;
            heldModel.transform.localRotation = Quaternion.identity;
        }

        public override void OnDestroy()
        {
            if (heldModel != null) Destroy(heldModel);
            base.OnDestroy();
        }
    }
}
