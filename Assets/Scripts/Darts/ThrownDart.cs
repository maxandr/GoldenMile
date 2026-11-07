using UnityEngine;

namespace GoldenMile.Darts
{
    /// <summary>
    /// A dart in flight, on one client: local and not networked. Every client gets the throw from
    /// the <see cref="Dartboard"/> (origin, velocity and the server's result) and flies its own
    /// copy along the same arc (<see cref="DartFlight.Position"/>), then sticks it where the server
    /// said it landed. The model's tip is at its origin and it points along +Z.
    /// Prefab: Assets/Prefabs/Darts/Dart.prefab (DartsBuilder); also the dart the thrower holds.
    /// </summary>
    public class ThrownDart : MonoBehaviour
    {
        [Tooltip("How deep the tip goes into what it hits (m).")]
        [SerializeField] float embed = 0.015f;
        [Tooltip("How much a stuck dart's tail droops (the tip points this much up, per unit of its direction).")]
        [SerializeField] float droop = 0.25f;

        Vector3 origin, velocity;
        DartHit hit;
        float t;
        bool flying;

        public void Launch(Vector3 from, Vector3 launchVelocity, DartHit result)
        {
            origin = from;
            velocity = launchVelocity;
            hit = result;
            t = 0f;
            flying = true;
            Place(0f);
        }

        void Update()
        {
            if (!flying) return;
            t += Time.deltaTime;
            if (t < hit.time) { Place(t); return; }

            flying = false;
            if (hit.lost) { Destroy(gameObject); return; }
            Vector3 dir = DartFlight.Velocity(velocity, hit.time).normalized;
            // Stuck darts sag tail down (and are seen from the side, not just their flights edge-on).
            Vector3 rest = (dir + Vector3.up * droop).normalized;
            transform.SetPositionAndRotation(hit.point + dir * embed, Quaternion.LookRotation(rest));
        }

        void Place(float time)
        {
            Vector3 v = DartFlight.Velocity(velocity, time);
            transform.SetPositionAndRotation(DartFlight.Position(origin, velocity, time),
                v.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(v) : transform.rotation);
        }
    }
}
