using UnityEngine;

namespace GoldenMile.Ufo
{
    /// <summary>
    /// What the saucer looks like on each machine, from its replicated state (no networking of its
    /// own): the hull turns and leans into its flight, and the beam (a cone of light, a pool of light
    /// on the ground and a spot light) is a pale searchlight while it hunts and a bright pulsing
    /// green while it lifts someone. The beam ends on whatever of the town is under the saucer.
    /// </summary>
    [RequireComponent(typeof(UfoSaucer))]
    public class UfoVisuals : MonoBehaviour
    {
        [SerializeField] Transform hull;
        [Tooltip("Unit cone: apex ring at the origin, base 1 m below with radius 1 (UfoPrefabBuilder).")]
        [SerializeField] Renderer beam;
        [Tooltip("Unit disc lying flat: the light on the ground.")]
        [SerializeField] Renderer pool;
        [SerializeField] Light spot;
        [SerializeField] float beamRadius = 2.2f;
        [SerializeField] float spinSpeed = 40f;
        [Tooltip("Degrees of lean per m/s of flight.")]
        [SerializeField] float leanPerSpeed = 1.2f;
        [SerializeField] Color searchColor = new(0.75f, 1f, 0.85f), liftColor = new(0.3f, 1f, 0.45f);
        [SerializeField] float searchIntensity = 0.35f, liftIntensity = 0.85f;
        [SerializeField] float spotIntensity = 60f;

        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int IntensityId = Shader.PropertyToID("_Intensity");

        UfoSaucer saucer;
        MaterialPropertyBlock block;
        Vector3 lastPosition, velocity;
        float spin, glow;
        Color color;
        readonly RaycastHit[] hits = new RaycastHit[16];

        void Awake()
        {
            saucer = GetComponent<UfoSaucer>();
            block = new MaterialPropertyBlock();
            color = searchColor;
        }

        void OnEnable() => lastPosition = transform.position;

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt > 0f) velocity = Vector3.Lerp(velocity, (transform.position - lastPosition) / dt, 1f - Mathf.Exp(-4f * dt));
            lastPosition = transform.position;

            if (hull != null)
            {
                spin = Mathf.Repeat(spin + spinSpeed * dt, 360f);
                Vector3 flat = new(velocity.x, 0f, velocity.z);
                Quaternion lean = flat.sqrMagnitude > 0.01f
                    ? Quaternion.AngleAxis(Mathf.Min(flat.magnitude * leanPerSpeed, 18f), Vector3.Cross(Vector3.up, flat.normalized))
                    : Quaternion.identity;
                float bob = Mathf.Sin(Time.time * 1.7f) * 0.15f;
                hull.SetPositionAndRotation(transform.position + Vector3.up * bob, lean * Quaternion.AngleAxis(spin, Vector3.up));
            }

            UfoState state = saucer.IsSpawned ? saucer.State : UfoState.Arriving;
            bool lifting = state == UfoState.Lifting;
            float want = lifting ? liftIntensity : state == UfoState.Hunting ? searchIntensity : 0f;
            glow = Mathf.MoveTowards(glow, want, dt * 1.5f);
            color = Color.Lerp(color, lifting ? liftColor : searchColor, 1f - Mathf.Exp(-5f * dt));
            bool on = glow > 0.01f;
            if (beam != null && beam.enabled != on) beam.enabled = on;
            if (pool != null && pool.enabled != on) pool.enabled = on;
            if (spot != null && spot.enabled != on) spot.enabled = on;
            if (!on) return;

            float length = BeamLength();
            float pulse = lifting ? 1f + 0.2f * Mathf.Sin(Time.time * 9f) : 1f;
            block.SetColor(ColorId, color);
            block.SetFloat(IntensityId, glow * pulse);
            if (beam != null)
            {
                beam.transform.SetPositionAndRotation(transform.position, Quaternion.identity);
                beam.transform.localScale = new Vector3(beamRadius, length, beamRadius);
                beam.SetPropertyBlock(block);
            }
            if (pool != null)
            {
                pool.transform.SetPositionAndRotation(transform.position + Vector3.down * (length - 0.06f), Quaternion.identity);
                pool.transform.localScale = Vector3.one * (beamRadius * 2.6f);
                pool.SetPropertyBlock(block);
            }
            if (spot != null)
            {
                spot.transform.SetPositionAndRotation(transform.position, Quaternion.LookRotation(Vector3.down));
                spot.range = length + 4f;
                spot.spotAngle = Mathf.Clamp(2f * Mathf.Atan2(beamRadius * 1.4f, length) * Mathf.Rad2Deg, 5f, 90f);
                spot.color = color;
                spot.intensity = spotIntensity * glow * pulse;
            }
        }

        /// <summary>Down to the first thing of the town under the saucer (characters and cars do not stop the light).</summary>
        float BeamLength()
        {
            int n = Physics.RaycastNonAlloc(transform.position, Vector3.down, hits, 80f, ~0, QueryTriggerInteraction.Ignore);
            float best = 40f;
            for (int i = 0; i < n; i++)
                if (hits[i].distance < best && hits[i].collider.GetComponentInParent<Unity.Netcode.NetworkObject>() == null)
                    best = hits[i].distance;
            return best;
        }
    }
}
