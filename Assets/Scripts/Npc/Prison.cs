using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Npc
{
    /// <summary>
    /// A prison building in the town (an in-scene component added by PrisonBuilder to each prison instance; the
    /// server reads it). Knows where a released prisoner walks out (<see cref="ReleasePoint"/>, the sidewalk in
    /// front of the gate, facing the street), the cells in the yard (<see cref="TryTakeCell"/>) and the point where
    /// a friend stands at the bail window (<see cref="WindowPoint"/>). The places are child markers of the prison
    /// module, found by name: Prison_Gate, Prison_Cell_0..3, Prison_Window, Prison_Clerk. Missing ones fall back to
    /// places derived from the building's own position, with a warning. Live ones are in <see cref="All"/>.
    /// </summary>
    public class Prison : MonoBehaviour
    {
        public const string GateName = "Prison_Gate", CellName = "Prison_Cell_", WindowName = "Prison_Window", ClerkName = "Prison_Clerk";
        const int CellCount = 4;
        /// <summary>Prisoners sharing a cell stand this far apart sideways (m).</summary>
        const float CellSpread = 0.6f;

        public static readonly List<Prison> All = new();

        readonly List<Transform> cells = new();
        Transform gate, window, clerk;
        int taken;

        /// <summary>The nearest live prison to <paramref name="point"/>, or null.</summary>
        public static Prison Nearest(Vector3 point)
        {
            Prison best = null;
            float bestSqr = float.MaxValue;
            foreach (var p in All)
            {
                if (p == null) continue;
                float d = (p.transform.position - point).sqrMagnitude;
                if (d < bestSqr) { bestSqr = d; best = p; }
            }
            return best;
        }

        /// <summary>Where a released prisoner appears: the sidewalk in front of the gate.</summary>
        public Vector3 ReleasePoint => gate != null ? gate.position : transform.position + transform.forward * 5f;

        /// <summary>Facing the street (the prison's forward).</summary>
        public float ReleaseYaw => transform.eulerAngles.y;

        /// <summary>Where a friend stands at the bail window.</summary>
        public Vector3 WindowPoint => window != null ? window.position : ReleasePoint + transform.right * 2.5f;

        /// <summary>The clerk's seat (centre of the seat surface), or null when the module has no marker.</summary>
        public Transform ClerkSeat => clerk;

        void Awake() => FindMarkers();

        void OnEnable()
        {
            if (!All.Contains(this)) All.Add(this);
        }

        void OnDisable() => All.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        void FindMarkers()
        {
            cells.Clear();
            gate = Find(GateName);
            window = Find(WindowName);
            clerk = Find(ClerkName);
            for (int i = 0; i < CellCount; i++)
            {
                var c = Find(CellName + i);
                if (c != null) cells.Add(c);
            }
            if (gate == null) Debug.LogWarning($"[GoldenMile] {name}: no {GateName} marker; releasing in front of the building.", this);
            if (cells.Count == 0) Debug.LogWarning($"[GoldenMile] {name}: no {CellName}N markers; the cell is behind the building.", this);
        }

        Transform Find(string markerName)
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t.name == markerName) return t;
            return null;
        }

        /// <summary>
        /// Server: the next cell, round-robin, with a small sideways shift per round so prisoners sharing a cell do
        /// not overlap. <paramref name="yaw"/> faces the gate.
        /// </summary>
        public bool TryTakeCell(out Vector3 pos, out float yaw)
        {
            int n = taken++;
            if (cells.Count > 0)
            {
                Transform cell = cells[n % cells.Count];
                int round = n / cells.Count;
                float shift = (round % 3 - 1) * CellSpread; // -, 0, +
                Vector3 toGate = ReleasePoint - cell.position;
                toGate.y = 0f;
                Vector3 facing = toGate.sqrMagnitude > 1e-4f ? toGate.normalized : -transform.forward;
                Vector3 side = Vector3.Cross(Vector3.up, facing);
                pos = cell.position + side * shift;
                yaw = Quaternion.LookRotation(facing).eulerAngles.y;
                return true;
            }
            pos = transform.position - transform.forward * 4f + Vector3.up * 0.2f;
            yaw = ReleaseYaw;
            return true;
        }
    }
}
