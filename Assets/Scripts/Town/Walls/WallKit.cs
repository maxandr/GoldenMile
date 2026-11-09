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

        [Header("Door leaf (doors only)")]
        [Tooltip("The leaf that swings open, modelled about its hinge.")]
        public Mesh leaf;
        public Material[] leafMaterials;
        [Tooltip("The hinge, in the section's space.")]
        public Vector3 leafHinge;
        public Quaternion leafRotation = Quaternion.identity;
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
        [Tooltip("The little hall behind a door (the wall is cut open over the doorway); its lamp is the hall's light.")]
        public WallSection[] vestibules;
        [Tooltip("A pillar 1 m tall, stretched to the wall's height at corners and open ends.")]
        public WallSection corner;

        [Header("Door lamp")]
        public Color lampColor = Color.white;
        public float lampRange = 6f;
        public float lampIntensity = 4f;

        [Header("Vestibule light (on while the door is open)")]
        public Color hallLightColor = new(1f, 0.82f, 0.6f);
        public float hallLightRange = 4f;
        public float hallLightIntensity = 2.5f;
    }
}
