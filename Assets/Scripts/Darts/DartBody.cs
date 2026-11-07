using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Darts
{
    /// <summary>
    /// A character a dart can stick into (a player, an NPC): any networked object with a humanoid
    /// Animator and skinned meshes. Its colliders (the CharacterController capsule, the ragdoll) are
    /// only a rough hull, so a dart that enters them is tested against the real surface: the skinned
    /// meshes as posed right now (<see cref="SkinnedMeshRenderer.BakeMesh(Mesh, bool)"/>, baked once per throw).
    /// A dart that passes through the hull without touching the mesh flies on. A hit is kept
    /// relative to the nearest humanoid bone, so every client can stick its dart to the same spot
    /// of the body however the body moves afterwards (<see cref="ThrownDart"/>; the bone is
    /// <see cref="GoldenMile.Gameplay.HumanoidBones.Nearest"/>).
    /// </summary>
    public sealed class DartBody
    {
        public NetworkObject NetworkObject { get; private set; }
        public Animator Animator { get; private set; }

        readonly List<Vector3> triangles = new(); // world, three per triangle
        Bounds bounds;

        /// <summary>The character a collider belongs to, or null if it is not one.</summary>
        public static DartBody Of(Collider collider)
        {
            var no = collider.GetComponentInParent<NetworkObject>();
            if (no == null) return null;
            var animator = no.GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman) return null;
            var renderers = no.GetComponentsInChildren<SkinnedMeshRenderer>();
            if (renderers.Length == 0) return null;

            var body = new DartBody { NetworkObject = no, Animator = animator };
            var baked = new Mesh();
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            bool any = false;
            // A bone collapsed for a first-person view (PlayerCamera hides the local player's head by
            // shrinking its bone) still has its real size for everyone else: bake it at full size.
            var collapsed = new List<(Transform bone, Vector3 scale)>();
            for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++)
            {
                var t = animator.GetBoneTransform(b);
                if (t != null && t.localScale.x < 0.01f) { collapsed.Add((t, t.localScale)); t.localScale = Vector3.one; }
            }
            foreach (var smr in renderers)
            {
                if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null) continue;
                baked.Clear();
                smr.BakeMesh(baked, true);
                // With the scale baked in, the vertices only need the renderer's position and rotation.
                var toWorld = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                baked.GetVertices(vertices);
                for (int sub = 0; sub < baked.subMeshCount; sub++)
                {
                    baked.GetTriangles(indices, sub);
                    for (int i = 0; i + 2 < indices.Count; i += 3)
                        for (int k = 0; k < 3; k++)
                        {
                            Vector3 p = toWorld.MultiplyPoint3x4(vertices[indices[i + k]]);
                            body.triangles.Add(p);
                            if (!any) { body.bounds = new Bounds(p, Vector3.zero); any = true; }
                            else body.bounds.Encapsulate(p);
                        }
                }
            }
            foreach (var (bone, scale) in collapsed) bone.localScale = scale;
            Object.Destroy(baked);
            if (!any) return null;
            body.bounds.Expand(0.02f);
            return body;
        }

        /// <summary>Where the segment <paramref name="from"/> → <paramref name="to"/> first meets the surface (fraction of the segment).</summary>
        public bool Intersect(Vector3 from, Vector3 to, out float fraction, out Vector3 point)
        {
            fraction = float.MaxValue; point = default;
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 1e-6f || !bounds.IntersectRay(new Ray(from, d / len), out float enter) || enter > len) return false;

            for (int i = 0; i < triangles.Count; i += 3)
            {
                // Möller–Trumbore, both faces.
                Vector3 a = triangles[i], e1 = triangles[i + 1] - a, e2 = triangles[i + 2] - a;
                Vector3 p = Vector3.Cross(d, e2);
                float det = Vector3.Dot(e1, p);
                if (det > -1e-9f && det < 1e-9f) continue;
                float inv = 1f / det;
                Vector3 s = from - a;
                float u = Vector3.Dot(s, p) * inv;
                if (u < 0f || u > 1f) continue;
                Vector3 q = Vector3.Cross(s, e1);
                float v = Vector3.Dot(d, q) * inv;
                if (v < 0f || u + v > 1f) continue;
                float t = Vector3.Dot(e2, q) * inv;
                if (t >= 0f && t <= 1f && t < fraction) fraction = t;
            }
            if (fraction > 1f) return false;
            point = from + d * fraction;
            return true;
        }
    }
}
