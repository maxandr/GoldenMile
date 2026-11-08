using UnityEngine;

namespace GoldenMile.Items
{
    /// <summary>What the Attack button does with an item in the hand.</summary>
    public enum ItemUse
    {
        /// <summary>Swung (the pool cue): hits what is in front of the player.</summary>
        Melee,
        /// <summary>Thrown (a pool ball): leaves the hand and flies where the player looks.</summary>
        Throw,
    }

    /// <summary>
    /// A kind of item that can be picked up into the inventory (ScriptableObject in
    /// Assets/Data/Items/, made by ItemPrefabBuilder, listed in <see cref="ItemDatabase"/>).
    /// <see cref="WorldPrefab"/> is the networked object lying in the world (<see cref="ItemPickup"/>);
    /// <see cref="HeldPrefab"/> is the plain model shown in the hand on every client, with the grip
    /// at its origin and the item running along its +Y (the way the thumb points out of the fist).
    /// The timings come from the player's Mixamo clips (CharacterSetup) and are filled in by the builder.
    /// </summary>
    [CreateAssetMenu(menuName = "GoldenMile/Item", fileName = "Item")]
    public class ItemData : ScriptableObject
    {
        [SerializeField] string displayName = "Item";
        [Tooltip("Colour of the item's square in the HUD inventory.")]
        [SerializeField] Color hudColor = Color.white;
        [SerializeField] ItemUse use;
        [SerializeField] ItemPickup worldPrefab;
        [SerializeField] GameObject heldPrefab;
        [Tooltip("How many of it fit in one inventory slot.")]
        [Min(1)] [SerializeField] int maxStack = 10;

        [Header("Hold")]
        [Tooltip("Held with both hands: the item runs from the left fist through the right one (PlayerInventory).")]
        [SerializeField] bool twoHanded;
        [Tooltip("Where the held prefab's origin is, from the item's butt (m).")]
        [SerializeField] float gripFromButt;
        [Tooltip("How far the butt sticks out past the lower (left) hand (m).")]
        [SerializeField] float buttOverhang = 0.1f;

        [Header("Use")]
        [Tooltip("Length of the swing / throw animation (s).")]
        [SerializeField] float useDuration = 1.5f;
        [Tooltip("When the blow lands / the item leaves the hand, from the start of the animation (s).")]
        [SerializeField] float actionTime = 0.7f;
        [Tooltip("Health taken by a hit (0..1).")]
        [SerializeField] float damage = 0.1f;

        [Header("Melee")]
        [Tooltip("How far in front of the chest the swing reaches (m).")]
        [SerializeField] float reach = 1.7f;
        [Tooltip("Thickness of the swept volume (m).")]
        [SerializeField] float sweepRadius = 0.45f;
        [Tooltip("Horizontal launch speed of a player that is hit (m/s); 0: no knockdown.")]
        [SerializeField] float knockdownSpeed = 4f;
        [Tooltip("Speed given to loose objects (pool balls) that are hit (m/s).")]
        [SerializeField] float pushSpeed = 4f;
        [Tooltip("How hard a struck body flinches (HitReaction), as an impulse in m/s.")]
        [SerializeField] float impactSpeed = 14f;

        [Header("Throw")]
        [Tooltip("Speed the item leaves the hand at (m/s).")]
        [SerializeField] float throwSpeed = 16f;

        public string DisplayName => displayName;
        public Color HudColor => hudColor;
        public ItemUse Use => use;
        public ItemPickup WorldPrefab => worldPrefab;
        public GameObject HeldPrefab => heldPrefab;
        public int MaxStack => Mathf.Max(1, maxStack);
        public bool TwoHanded => twoHanded;
        public float GripFromButt => gripFromButt;
        public float ButtOverhang => buttOverhang;
        public float UseDuration => useDuration;
        public float ActionTime => actionTime;
        public float Damage => damage;
        public float Reach => reach;
        public float SweepRadius => sweepRadius;
        public float KnockdownSpeed => knockdownSpeed;
        public float PushSpeed => pushSpeed;
        public float ImpactSpeed => impactSpeed;
        public float ThrowSpeed => throwSpeed;
    }
}
