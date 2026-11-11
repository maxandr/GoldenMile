using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace GoldenMile.Darts
{
    /// <summary>
    /// A dart in flight, on one client: local and not networked. Every client gets the throw from
    /// the <see cref="Dartboard"/> (origin, velocity and the server's result) and flies its own
    /// copy along the same arc (<see cref="DartFlight.Position"/>), then sticks it where the server
    /// said it landed. A dart that hit a character (<see cref="StickTo"/>) sticks into the bone the
    /// server found, at the same spot of the body, follows it from then on and goes after
    /// <see cref="bodyLifetime"/>. The model's tip is at its origin and it points along +Z.
    /// Prefab: Assets/Prefabs/Darts/Dart.prefab (DartsBuilder); also the dart the thrower holds.
    /// </summary>
    [DefaultExecutionOrder(100)] // after the body's animation and HitReaction have posed the bone
    public class ThrownDart : MonoBehaviour
    {
        [Tooltip("How deep the tip goes into what it hits (m).")]
        [SerializeField] float embed = 0.015f;
        [Tooltip("How deep the tip goes into a body (m).")]
        [SerializeField] float bodyEmbed = 0.03f;
        [Tooltip("How much a stuck dart's tail droops (the tip points this much up, per unit of its direction).")]
        [SerializeField] float droop = 0.25f;
        [Tooltip("Seconds a dart stays in a body.")]
        [SerializeField] float bodyLifetime = 45f;

        Vector3 origin, velocity;
        DartHit hit;
        float t;
        bool flying;

        // Stuck into a character.
        bool toBody;
        ulong bodyId;
        HumanBodyBones bone;
        Vector3 boneLocalPoint, boneLocalDirection;
        Transform stuckBone;   // followed every frame once stuck
        Renderer[] renderers;
        Renderer headRenderer; // the body's head mesh, when stuck in the head

        public void Launch(Vector3 from, Vector3 launchVelocity, DartHit result)
        {
            origin = from;
            velocity = launchVelocity;
            hit = result;
            t = 0f;
            flying = true;
            Place(0f);
        }

        /// <summary>The dart lands in the body of the networked object <paramref name="id"/>, at a spot given in <paramref name="humanBone"/>'s space.</summary>
        public void StickTo(ulong id, HumanBodyBones humanBone, Vector3 localPoint, Vector3 localDirection)
        {
            toBody = true;
            bodyId = id;
            bone = humanBone;
            boneLocalPoint = localPoint;
            boneLocalDirection = localDirection;
        }

        void Update()
        {
            if (!flying) return;
            t += Time.deltaTime;
            if (t < hit.time) { Place(t); return; }

            flying = false;
            if (toBody) { StickIntoBody(); return; }
            if (hit.lost) { Destroy(gameObject); return; }
            Vector3 dir = DartFlight.Velocity(velocity, hit.time).normalized;
            // Stuck darts sag tail down (and are seen from the side, not just their flights edge-on).
            Vector3 rest = (dir + Vector3.up * droop).normalized;
            transform.SetPositionAndRotation(hit.point + dir * embed, Quaternion.LookRotation(rest));
        }

        void StickIntoBody()
        {
            var nm = NetworkManager.Singleton;
            Transform b = null;
            NetworkObject body = null;
            if (nm != null && nm.SpawnManager != null && nm.SpawnManager.SpawnedObjects.TryGetValue(bodyId, out body) && body != null)
            {
                var animator = body.GetComponentInChildren<Animator>();
                if (animator != null && animator.isHuman) b = animator.GetBoneTransform(bone);
            }
            if (b == null) { Destroy(gameObject); return; } // gone meanwhile

            // Not parented: the dart follows the bone's position and rotation.
            stuckBone = b;
            renderers = GetComponentsInChildren<Renderer>();
            if (bone == HumanBodyBones.Head)
                foreach (var r in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (r.name.EndsWith(Player.PlayerCamera.HeadRendererSuffix)) { headRenderer = r; break; }
            FollowBone();
            Destroy(gameObject, bodyLifetime);
        }

        void LateUpdate()
        {
            if (stuckBone == null) { if (toBody && !flying && renderers != null) Destroy(gameObject); return; }
            FollowBone();
        }

        void FollowBone()
        {
            Vector3 dir = (stuckBone.rotation * boneLocalDirection).normalized;
            transform.SetPositionAndRotation(stuckBone.position + stuckBone.rotation * boneLocalPoint + dir * bodyEmbed, Quaternion.LookRotation(dir));
            // In one's own head seen from inside (first person, the head is shadow only): shadow only too.
            if (headRenderer == null) return;
            var mode = headRenderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
            foreach (var r in renderers) if (r != null) r.shadowCastingMode = mode;
        }

        void Place(float time)
        {
            Vector3 v = DartFlight.Velocity(velocity, time);
            transform.SetPositionAndRotation(DartFlight.Position(origin, velocity, time),
                v.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(v) : transform.rotation);
        }
    }
}
