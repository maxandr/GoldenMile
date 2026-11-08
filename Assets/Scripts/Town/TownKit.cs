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
    }
}
