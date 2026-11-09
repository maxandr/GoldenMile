using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Town.Walls
{
    /// <summary>
    /// The leaf of a house's front door that swings open into its vestibule (<see cref="WallMesher"/>
    /// cuts the doorway, the kit's Vestibule_* is the little hall behind it). Plain local code, not
    /// networked: houses are built on every client from the plan, and a door only opens when a
    /// townsperson goes in or comes out (GoldenMile.Npc.Townsperson), whose phase is replicated,
    /// so every client swings its own copy at the same moment. The hall's light is on only while
    /// the door is open. The wall's collider is not cut, so the player cannot walk in.
    /// Made by <see cref="Create"/> as an unsaved child of the house, like its door lamps.
    /// </summary>
    public class HouseDoor : MonoBehaviour
    {
        public const float OpenAngle = 95f;
        /// <summary>How long the leaf takes to swing, roughly (s).</summary>
        public const float SwingTime = 0.45f;

        static readonly List<HouseDoor> all = new();

        public static IReadOnlyList<HouseDoor> All => all;

        Quaternion shut;
        float sign = 1f, angle, target, velocity;
        GameObject hallLight;
        Vector3 localSill, localOutward;

        /// <summary>The middle of the doorway at the top of the stoop, in world space.</summary>
        public Vector3 Sill => transform.parent != null ? transform.parent.TransformPoint(localSill) : localSill;

        /// <summary>Out of the house, in world space.</summary>
        public Vector3 Outward => transform.parent != null ? transform.parent.TransformDirection(localOutward) : localOutward;

        public bool IsOpen => target > 0f;

        /// <summary>The vestibule's light (inactive while the door is shut), a sibling of the leaf.</summary>
        public GameObject HallLight => hallLight;

        void Awake() => all.Add(this);

        void OnDestroy()
        {
            all.Remove(this);
            if (hallLight != null) Release(hallLight);
        }

        /// <summary>A door leaf (and its hall light) under <paramref name="parent"/>, which is the wall's space.</summary>
        public static HouseDoor Create(Transform parent, DoorPlace place, WallKit kit)
        {
            var go = new GameObject("DoorLeaf") { hideFlags = HideFlags.DontSave, layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            go.transform.SetLocalPositionAndRotation(place.hinge, place.rotation);
            go.AddComponent<MeshFilter>().sharedMesh = place.leaf;
            go.AddComponent<MeshRenderer>().sharedMaterials = place.leafMaterials;

            var door = go.AddComponent<HouseDoor>();
            door.shut = place.rotation;
            door.localSill = place.sill;
            door.localOutward = place.outward;
            door.enabled = false;

            // Swing inwards: of the two ways about the hinge, the one that takes the leaf away from the street.
            Vector3 middle = place.leaf.bounds.center;
            float inwards = Vector3.Dot(place.rotation * (Quaternion.Euler(0f, 90f, 0f) * middle), place.outward);
            float outwards = Vector3.Dot(place.rotation * (Quaternion.Euler(0f, -90f, 0f) * middle), place.outward);
            door.sign = inwards <= outwards ? 1f : -1f;

            if (place.hasLight)
            {
                var lightGo = new GameObject("HallLight") { hideFlags = HideFlags.DontSave };
                lightGo.transform.SetParent(parent, false);
                lightGo.transform.localPosition = place.light;
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = kit.hallLightColor;
                light.range = kit.hallLightRange;
                light.intensity = kit.hallLightIntensity;
                light.shadows = LightShadows.None;
                // Off until the door opens (DistantLights tracks inactive lights too).
                lightGo.SetActive(false);
                DistantLights.Register(light);
                door.hallLight = lightGo;
            }
            return door;
        }

        /// <summary>The door nearest to <paramref name="point"/> (by its sill), if one is within <paramref name="maxDistance"/>.</summary>
        public static HouseDoor Nearest(Vector3 point, float maxDistance)
        {
            HouseDoor best = null;
            float bestDistance = maxDistance * maxDistance;
            foreach (HouseDoor door in all)
            {
                float d = (door.Sill - point).sqrMagnitude;
                if (d < bestDistance) { bestDistance = d; best = door; }
            }
            return best;
        }

        public void Open()
        {
            target = OpenAngle;
            enabled = true;
            if (hallLight != null) hallLight.SetActive(true);
        }

        public void Close()
        {
            target = 0f;
            enabled = true;
        }

        /// <summary>Open or shut at once, without the swing (previews in the editor).</summary>
        public void Snap(bool open)
        {
            target = angle = open ? OpenAngle : 0f;
            velocity = 0f;
            if (hallLight != null) hallLight.SetActive(open);
            transform.localRotation = shut * Quaternion.Euler(0f, sign * angle, 0f);
        }

        void Update()
        {
            angle = Mathf.SmoothDamp(angle, target, ref velocity, SwingTime * 0.4f);
            if (Mathf.Abs(angle - target) < 0.2f)
            {
                angle = target;
                velocity = 0f;
                enabled = false;
                if (target <= 0f && hallLight != null) hallLight.SetActive(false);
            }
            transform.localRotation = shut * Quaternion.Euler(0f, sign * angle, 0f);
        }

        static void Release(Object thing)
        {
            if (Application.isPlaying) Destroy(thing);
            else DestroyImmediate(thing);
        }
    }
}
