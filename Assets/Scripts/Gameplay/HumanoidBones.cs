using UnityEngine;

namespace GoldenMile.Gameplay
{
    /// <summary>Finding the humanoid bone nearest to a point (where a blow or a dart landed).</summary>
    public static class HumanoidBones
    {
        // Each bone and where it ends (a child bone, or a short length along its parent's direction).
        static readonly (HumanBodyBones bone, HumanBodyBones end)[] Segments =
        {
            (HumanBodyBones.Hips, HumanBodyBones.Spine),
            (HumanBodyBones.Spine, HumanBodyBones.Chest),
            (HumanBodyBones.Chest, HumanBodyBones.Neck),
            (HumanBodyBones.Neck, HumanBodyBones.Head),
            (HumanBodyBones.Head, HumanBodyBones.LastBone),
            (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm),
            (HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand),
            (HumanBodyBones.LeftHand, HumanBodyBones.LastBone),
            (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm),
            (HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand),
            (HumanBodyBones.RightHand, HumanBodyBones.LastBone),
            (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg),
            (HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot),
            (HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
            (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg),
            (HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot),
            (HumanBodyBones.RightFoot, HumanBodyBones.RightToes),
        };

        /// <summary>The humanoid bone of <paramref name="animator"/> nearest to <paramref name="point"/> (distance to the bone's segment).</summary>
        public static HumanBodyBones Nearest(Animator animator, Vector3 point)
        {
            var best = HumanBodyBones.Hips;
            float bestDistance = float.MaxValue;
            foreach (var (bone, end) in Segments)
            {
                Transform t = animator.GetBoneTransform(bone);
                if (t == null) continue;
                Vector3 a = t.position;
                Transform e = end != HumanBodyBones.LastBone ? animator.GetBoneTransform(end) : null;
                Vector3 b = e != null ? e.position : a + (t.parent != null ? (a - t.parent.position).normalized : Vector3.up) * 0.12f;
                Vector3 ab = b - a;
                float s = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(point - a, ab) / ab.sqrMagnitude) : 0f;
                float dist = Vector3.Distance(point, a + ab * s);
                if (dist < bestDistance) { bestDistance = dist; best = bone; }
            }
            return best;
        }
    }
}
