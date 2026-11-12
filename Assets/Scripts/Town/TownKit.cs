using UnityEngine;

namespace GoldenMile.Town
{
    /// <summary>
    /// The pieces the town is built from. Building modules face +Z (their street) with the pivot
    /// at the middle of the front on the building line, at ground level; street props have the
    /// pivot at the bottom centre at sidewalk height. Built by TownKitBuilder from Town.fbx
    /// (Assets/Prefabs/Town/TownKit.asset); materials are the town's palette materials.
    /// </summary>
    [CreateAssetMenu(menuName = "GoldenMile/Town Kit")]
    public class TownKit : ScriptableObject
    {
        /// <summary>
        /// Layer of what is hardly seen from afar: bar interiors, the people in them, loose items.
        /// The camera stops drawing it at a short distance (PlayerCamera); with a dozen bars it is most of the town's draw calls.
        /// </summary>
        public const string InteriorLayer = "Interior";

        /// <summary>Puts every renderer under <paramref name="root"/> on <see cref="InteriorLayer"/>.</summary>
        public static void SetInteriorLayer(GameObject root)
        {
            int layer = LayerMask.NameToLayer(InteriorLayer);
            if (layer < 0)
            {
                Debug.LogError($"[GoldenMile] No layer {InteriorLayer} in the Tag Manager.");
                return;
            }
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.gameObject.layer = layer;
        }

        [Header("Buildings")]
        public GameObject bar;
        public GameObject irishBar;
        public GameObject[] houses;
        public GameObject[] endBlocks;
        [Tooltip("Three plots wide (TownPlanSettings.CivicLots).")]
        public GameObject hospital;
        public GameObject prison;

        [Header("Street props")]
        public GameObject streetLamp;
        public GameObject tree;
        public GameObject hydrant;

        [Header("Generated geometry")]
        public Material asphalt;
        public Material curb;
        public Material sidewalk;
        public Material laneLine;
        public Material grass;
        public Material wall;

        [Header("Island")]
        public Material water;
        public Material stone;
        public Material sand;
        public Material wood;
        public Material woodDark;
        public Material woodFloor;
        public Material lampGlow;
    }
}
