using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Adds a ragdoll to a humanoid model (like Unity's Ragdoll Wizard, but from the Animator's
    /// humanoid bones, so it needs no manual setup): 11 bodies (hips, spine, head, upper/lower
    /// arms, upper/lower legs) with capsule/sphere colliders and CharacterJoints.
    /// Bodies are kinematic and colliders off; Ragdoll switches them at runtime.
    /// The model must stand in its bind pose facing +Z, with +X on its right.
    /// Joint axes and limits follow the Ragdoll Wizard's; the arms are mirrored so both elbows
    /// and shoulders bend forward.
    /// </summary>
    static class RagdollBuilder
    {
        const float TotalMass = 70f;

        /// <summary>Builds the ragdoll and returns its bodies, parents before children (hips first).</summary>
        public static Rigidbody[] Build(Animator animator)
        {
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
            Transform hips = B(HumanBodyBones.Hips), spine = B(HumanBodyBones.Spine), neck = B(HumanBodyBones.Neck),
                head = B(HumanBodyBones.Head),
                lUpperArm = B(HumanBodyBones.LeftUpperArm), lLowerArm = B(HumanBodyBones.LeftLowerArm), lHand = B(HumanBodyBones.LeftHand),
                rUpperArm = B(HumanBodyBones.RightUpperArm), rLowerArm = B(HumanBodyBones.RightLowerArm), rHand = B(HumanBodyBones.RightHand),
                lUpperLeg = B(HumanBodyBones.LeftUpperLeg), lLowerLeg = B(HumanBodyBones.LeftLowerLeg), lFoot = B(HumanBodyBones.LeftFoot),
                rUpperLeg = B(HumanBodyBones.RightUpperLeg), rLowerLeg = B(HumanBodyBones.RightLowerLeg), rFoot = B(HumanBodyBones.RightFoot);
            if (neck == null) neck = head;

            Vector3 right = Vector3.right, up = Vector3.up, forward = Vector3.forward;
            var bodies = new List<Rigidbody>();

            // Hips: a capsule across the pelvis.
            Vector3 pelvisLift = up * 0.05f;
            var rbHips = AddBody(hips, 0.16f, bodies);
            AddCapsule(hips, lUpperLeg.position + pelvisLift, rUpperLeg.position + pelvisLift, 0.13f);

            // Spine carries the chest, neck and shoulders: a capsule across the chest.
            var rbSpine = AddBody(spine, 0.26f, bodies);
            Vector3 chest = (spine.position + neck.position) / 2f;
            float halfChest = 0.3f * Vector3.Distance(lUpperArm.position, rUpperArm.position);
            float chestRadius = Mathf.Clamp(0.4f * Vector3.Distance(spine.position, neck.position), 0.1f, 0.18f);
            AddCapsule(spine, chest - right * halfChest, chest + right * halfChest, chestRadius);
            AddJoint(spine, rbHips, right, forward, -20f, 20f, 10f);

            var rbHead = AddBody(head, 0.08f, bodies);
            AddSphere(head, head.position + up * 0.09f, 0.11f);
            AddJoint(head, rbSpine, right, forward, -40f, 25f, 25f);

            // Arms; the right side's twist axis is flipped so both arms bend forward.
            foreach (var (upper, lower, hand, side) in new[] { (lUpperArm, lLowerArm, lHand, 1f), (rUpperArm, rLowerArm, rHand, -1f) })
            {
                var rbUpper = AddBody(upper, 0.03f, bodies);
                AddCapsule(upper, upper.position, lower.position, 0.05f);
                AddJoint(upper, rbSpine, up * side, forward, -70f, 10f, 50f);

                AddBody(lower, 0.02f, bodies);
                Vector3 wrist = hand != null ? hand.position : lower.position + (lower.position - upper.position) * 0.9f;
                AddCapsule(lower, lower.position, wrist + (wrist - lower.position).normalized * 0.08f, 0.045f);
                AddJoint(lower, rbUpper, up * side, forward, -90f, 0f, 0f);
            }

            foreach (var (upper, lower, foot) in new[] { (lUpperLeg, lLowerLeg, lFoot), (rUpperLeg, rLowerLeg, rFoot) })
            {
                var rbUpper = AddBody(upper, 0.10f, bodies);
                AddCapsule(upper, upper.position, lower.position, 0.075f);
                AddJoint(upper, rbHips, right, forward, -20f, 70f, 30f);

                AddBody(lower, 0.06f, bodies);
                Vector3 ankle = foot != null ? foot.position : lower.position + (lower.position - upper.position);
                AddCapsule(lower, lower.position, ankle, 0.055f);
                AddJoint(lower, rbUpper, right, forward, -80f, 0f, 0f);
            }
            return bodies.ToArray();
        }

        static Rigidbody AddBody(Transform bone, float massShare, List<Rigidbody> bodies)
        {
            var rb = bone.gameObject.AddComponent<Rigidbody>();
            rb.mass = TotalMass * massShare;
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.None; // PlayerKnockdown moves the root under them
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.linearDamping = 0.05f;
            rb.angularDamping = 0.5f;
            rb.solverIterations = 12;
            rb.solverVelocityIterations = 4;
            bodies.Add(rb);
            return rb;
        }

        static float Scale(Transform bone) => Mathf.Max(1e-4f, Mathf.Abs(bone.lossyScale.x));

        /// <summary>A capsule from world point a to b (end caps included in the length).</summary>
        static void AddCapsule(Transform bone, Vector3 a, Vector3 b, float radius)
        {
            Vector3 la = bone.InverseTransformPoint(a), lb = bone.InverseTransformPoint(b), d = lb - la;
            int axis = 0;
            if (Mathf.Abs(d.y) > Mathf.Abs(d[axis])) axis = 1;
            if (Mathf.Abs(d.z) > Mathf.Abs(d[axis])) axis = 2;
            float s = Scale(bone);
            var c = bone.gameObject.AddComponent<CapsuleCollider>();
            c.direction = axis;
            c.center = (la + lb) / 2f;
            c.radius = radius / s;
            c.height = Mathf.Abs(d[axis]) + 2f * radius / s;
            c.enabled = false;
        }

        static void AddSphere(Transform bone, Vector3 center, float radius)
        {
            var c = bone.gameObject.AddComponent<SphereCollider>();
            c.center = bone.InverseTransformPoint(center);
            c.radius = radius / Scale(bone);
            c.enabled = false;
        }

        /// <summary>Joint to the parent body; axes are world directions in the bind pose.</summary>
        static void AddJoint(Transform bone, Rigidbody parent, Vector3 twistAxis, Vector3 swingAxis, float low, float high, float swing)
        {
            var j = bone.gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = parent;
            j.axis = bone.InverseTransformDirection(twistAxis).normalized;
            j.swingAxis = bone.InverseTransformDirection(swingAxis).normalized;
            j.lowTwistLimit = new SoftJointLimit { limit = low };
            j.highTwistLimit = new SoftJointLimit { limit = high };
            j.swing1Limit = new SoftJointLimit { limit = swing };
            j.swing2Limit = new SoftJointLimit { limit = swing };
            // Tight projection and no preprocessing: the bodies must not drift from their parent (Ragdoll.Awake applies the same).
            j.enableProjection = true;
            j.projectionDistance = 0.01f;
            j.projectionAngle = 30f;
            j.enablePreprocessing = false;
            j.enableCollision = false;
        }
    }
}
