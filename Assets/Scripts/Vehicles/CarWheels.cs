using UnityEngine;

namespace GoldenMile.Vehicles
{
    /// <summary>
    /// Spins the wheels and steers the front ones from how the car actually moved this frame, so it
    /// works the same on the server and on clients (where NetworkTransform moves the car) and
    /// needs no network data. The wheels are separate meshes with their pivot on the axle and
    /// identity rest rotation (prepare_meshy_vehicle.py), rolling around their local X axis.
    /// </summary>
    public class CarWheels : MonoBehaviour
    {
        [SerializeField] Transform[] frontWheels;
        [SerializeField] Transform[] rearWheels;
        [Tooltip("Distance between the axles (m), for the steering angle.")]
        [SerializeField] float wheelbase = 2.2f;
        [SerializeField] float maxSteer = 35f;
        [Tooltip("How quickly the front wheels follow the steering angle.")]
        [SerializeField] float steerSharpness = 8f;

        Transform[] wheels;
        Quaternion[] rest;
        float[] radius;
        float[] spin;
        Vector3 lastPos;
        float lastYaw;
        float steer;

        void Awake()
        {
            int nf = frontWheels?.Length ?? 0, nr = rearWheels?.Length ?? 0;
            wheels = new Transform[nf + nr];
            for (int i = 0; i < nf; i++) wheels[i] = frontWheels[i];
            for (int i = 0; i < nr; i++) wheels[nf + i] = rearWheels[i];
            rest = new Quaternion[wheels.Length];
            radius = new float[wheels.Length];
            spin = new float[wheels.Length];
            for (int i = 0; i < wheels.Length; i++)
            {
                rest[i] = wheels[i].localRotation;
                var mf = wheels[i].GetComponent<MeshFilter>();
                float r = mf != null && mf.sharedMesh != null ? mf.sharedMesh.bounds.extents.y * wheels[i].lossyScale.y : 0.3f;
                radius[i] = Mathf.Max(0.05f, r);
            }
        }

        void OnEnable()
        {
            lastPos = transform.position;
            lastYaw = transform.eulerAngles.y;
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 delta = transform.position - lastPos;
            float yaw = transform.eulerAngles.y;
            float travelled = Vector3.Dot(delta, transform.forward);
            float turned = Mathf.DeltaAngle(lastYaw, yaw);
            lastPos = transform.position;
            lastYaw = yaw;

            // A teleport (spawn, late join snapping) is not driving.
            if (delta.sqrMagnitude > 25f) return;

            // Bicycle model: tan(steer) = wheelbase * yawRate / speed.
            if (Mathf.Abs(travelled) > 0.001f)
            {
                float target = Mathf.Atan(wheelbase * turned * Mathf.Deg2Rad / travelled) * Mathf.Rad2Deg;
                steer = Mathf.Lerp(steer, Mathf.Clamp(target, -maxSteer, maxSteer), 1f - Mathf.Exp(-steerSharpness * dt));
            }

            int nf = frontWheels?.Length ?? 0;
            for (int i = 0; i < wheels.Length; i++)
            {
                spin[i] = Mathf.Repeat(spin[i] + travelled / radius[i] * Mathf.Rad2Deg, 360f);
                Quaternion roll = Quaternion.Euler(spin[i], 0f, 0f);
                wheels[i].localRotation = i < nf ? Quaternion.Euler(0f, steer, 0f) * rest[i] * roll : rest[i] * roll;
            }
        }
    }
}
