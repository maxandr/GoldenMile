using System;
using UnityEngine;

namespace GoldenMile.Town.Walls
{
    /// <summary>
    /// What stands on a wall in one bay. Its mesh faces +Z, x centred on the bay, y = 0 at the floor
    /// of its storey, z = 0 on the wall's face (modelled by Art/Blender/make_wall_kit.py).
    /// </summary>
    [Serializable]
    public class WallSection
    {
        public string name;
        public Mesh mesh;
        public Material[] materials;
        [Tooltip("Boxes for steps and the like; the wall itself has its own collider.")]
        public Mesh collision;
        [Tooltip("How often this one is picked among its kind.")]
        public float weight = 1f;
        public bool hasLamp;
        public Vector3 lamp;
    }

    /// <summary>The pieces walls are made of. Built by GoldenMile > Build Wall Kit (Assets/Prefabs/Town/WallKit.asset).</summary>
    [CreateAssetMenu(menuName = "GoldenMile/Wall Kit")]
    public class WallKit : ScriptableObject
    {
        [Header("Materials of the swept parts")]
        public Material[] bricks;
        public Material stone;
        public Material trim;
        public Material roof;

        [Header("Sections")]
        public WallSection[] groundWindows;
        public WallSection[] upperWindows;
        public WallSection[] doors;
        [Tooltip("A pillar 1 m tall, stretched to the wall's height at corners and open ends.")]
        public WallSection corner;

        [Header("Door lamp")]
        public Color lampColor = Color.white;
        public float lampRange = 6f;
        public float lampIntensity = 4f;
    }
}
