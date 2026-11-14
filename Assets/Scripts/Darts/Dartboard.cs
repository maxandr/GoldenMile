using System.Collections.Generic;
using GoldenMile.Gameplay;
using Unity.Netcode;
using UnityEngine;

namespace GoldenMile.Darts
{
    /// <summary>
    /// A dartboard on a bar wall. E ("Play Darts") takes the board: the server makes the player its
    /// <see cref="Thrower"/> and tells their <see cref="IDartThrower"/>, whose owner steps up to the
    /// <see cref="Oche"/> and aims in first person. Each throw goes to the server
    /// (<see cref="ServerThrow"/>), which flies the dart (<see cref="DartFlight.Simulate"/>), scores
    /// it (<see cref="DartboardLayout"/>), keeps the turn in NetworkVariables and sends the throw to
    /// every client, which flies its own copy of the dart (<see cref="ThrownDart"/>). A turn is
    /// <see cref="DartsPerTurn"/> darts; a little later the darts are pulled out and the next turn starts.
    /// The board's best turn is kept while the game runs.
    /// An in-scene placed NetworkObject (TownSceneBuilder puts one on every bar's Dartboard). Its
    /// origin is the centre of the face, +Z points into the wall (the way the player looks), X to
    /// the player's right and Y up.
    /// </summary>
    public class Dartboard : Interactable
    {
        public const ulong Nobody = ulong.MaxValue;

        [Tooltip("Where the thrower stands (the oche), facing the board.")]
        [SerializeField] Transform oche;
        [Tooltip("Radius of the face disc (m); the whole face, number ring included.")]
        [SerializeField] float faceRadius = 0.42f;
        [SerializeField] ThrownDart dartPrefab;
        [SerializeField] int dartsPerTurn = 3;
        [Tooltip("Seconds the last turn's darts stay in the board before the next turn.")]
        [SerializeField] float turnPause = 2.5f;
        [Tooltip("The server refuses throws faster than this (s).")]
        [SerializeField] float minThrowInterval = 0.3f;
        [Tooltip("The server refuses throws from farther than this from the oche (m).")]
        [SerializeField] float maxThrowDistance = 2.5f;
        [Tooltip("Health a dart takes from a player it sticks into.")]
        [SerializeField] float bodyDamage = 0.04f;

        readonly NetworkVariable<ulong> thrower = new(Nobody);
        // The darts of the current turn: count in bits 0-1, then a 7-bit DartboardLayout code per dart.
        readonly NetworkVariable<int> turn = new();
        readonly NetworkVariable<int> best = new();
        readonly NetworkVariable<ulong> bestBy = new(Nobody);

        readonly List<ThrownDart> darts = new(); // this client's copies, in flight or stuck
        readonly List<(float at, NetworkObject target, Hit hit)> strikes = new(); // server: darts on their way into bodies
        float nextTurnAt = -1f, lastThrowAt = -10f; // server
        NetworkObject throwerObject; // server: the thrower's player object

        public Transform Oche => oche;
        public ThrownDart DartPrefab => dartPrefab;
        public float FaceRadius => faceRadius;
        public int DartsPerTurn => dartsPerTurn;

        /// <summary>The player playing now (<see cref="PlayerIds"/>), or <see cref="Nobody"/>.</summary>
        public ulong Thrower => thrower.Value;
        public int DartsThrown => turn.Value & 3;
        /// <summary>The <see cref="DartboardLayout"/> code of dart <paramref name="i"/> of this turn.</summary>
        public int DartCode(int i) => (turn.Value >> (2 + 7 * i)) & 127;
        public int TurnTotal
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < DartsThrown; i++) sum += DartboardLayout.Points(DartCode(i));
                return sum;
            }
        }
        public bool TurnOver => DartsThrown >= dartsPerTurn;
        public int Best => best.Value;
        public ulong BestBy => bestBy.Value;

        public override Vector3 InteractPoint => transform.position;

        public override string Prompt => "Play Darts";

        public override bool CanInteract(GameObject player) =>
            thrower.Value == Nobody && player.TryGetComponent(out IDartThrower t) && t.CanPlayDarts;

        public override void Interact(GameObject player)
        {
            if (!player.TryGetComponent(out IDartThrower t) || !player.TryGetComponent(out NetworkObject no)) return;
            thrower.Value = t.PlayerId;
            throwerObject = no;
            NewTurn();
            t.BeginDarts(this);
        }

        /// <summary>
        /// Whether the segment <paramref name="from"/> → <paramref name="to"/> goes into the face from
        /// the front, inside its radius: where (fraction of the segment) and at which point of the
        /// face (board millimetres).
        /// </summary>
        public bool CrossesFace(Vector3 from, Vector3 to, out float fraction, out Vector2 facePoint)
        {
            fraction = 0f; facePoint = default;
            Vector3 a = transform.InverseTransformPoint(from), b = transform.InverseTransformPoint(to);
            if (a.z >= 0f || b.z < 0f) return false;
            fraction = -a.z / (b.z - a.z);
            Vector3 p = Vector3.Lerp(a, b, fraction);
            if (p.x * p.x + p.y * p.y > faceRadius * faceRadius) return false;
            facePoint = new Vector2(p.x, p.y) * (DartboardLayout.FaceRadiusMm / faceRadius);
            return true;
        }

        /// <summary>Server: <paramref name="clientId"/>'s dart leaves <paramref name="origin"/> at <paramref name="velocity"/>.</summary>
        public void ServerThrow(ulong clientId, Vector3 origin, Vector3 velocity, Transform throwerRoot)
        {
            if (!IsServer || clientId != thrower.Value || TurnOver) return;
            if (Time.time - lastThrowAt < minThrowInterval) return;
            if (oche != null && (origin - oche.position).sqrMagnitude > maxThrowDistance * maxThrowDistance) return;
            if (velocity.sqrMagnitude > 30f * 30f) return;
            lastThrowAt = Time.time;

            DartHit hit = DartFlight.Simulate(origin, velocity, this, throwerRoot);
            int code = hit.onBoard ? DartboardLayout.Code(hit.facePoint) : 0;
            int count = DartsThrown;
            turn.Value = (turn.Value & ~3) | (code << (2 + 7 * count)) | (count + 1);
            if (hit.body != null)
            {
                // The blow lands when the dart arrives, not when it is thrown.
                strikes.Add((Time.time + hit.time, hit.body.NetworkObject, new Hit
                {
                    damage = bodyDamage, attacker = clientId,
                    point = hit.point, impulse = DartFlight.Velocity(velocity, hit.time) * 0.4f,
                }));
                StuckRpc(origin, velocity, hit.time, hit.point, hit.body.NetworkObject.NetworkObjectId, (int)hit.bone, hit.boneLocalPoint, hit.boneLocalDirection);
            }
            else ThrownRpc(origin, velocity, hit.time, hit.point, hit.lost);

            if (count + 1 >= dartsPerTurn)
            {
                int total = TurnTotal;
                if (total > best.Value) { best.Value = total; bestBy.Value = clientId; }
                nextTurnAt = Time.time + turnPause;
            }
        }

        /// <summary>Server: <paramref name="clientId"/> stops playing (if it is playing here).</summary>
        public void ServerStop(ulong clientId)
        {
            if (!IsServer || clientId != thrower.Value) return;
            thrower.Value = Nobody;
            nextTurnAt = -1f;
        }

        void NewTurn()
        {
            turn.Value = 0;
            nextTurnAt = -1f;
            ClearRpc();
        }

        void Update()
        {
            if (!IsSpawned || !IsServer) return;
            for (int i = strikes.Count - 1; i >= 0; i--)
            {
                if (Time.time < strikes[i].at) continue;
                if (strikes[i].target != null && strikes[i].target.IsSpawned) Impact.Strike(strikes[i].target, strikes[i].hit);
                strikes.RemoveAt(i);
            }
            // The thrower left (a client disconnected, a bot was removed).
            if (thrower.Value != Nobody && (throwerObject == null || !throwerObject.IsSpawned))
                ServerStop(thrower.Value);
            if (nextTurnAt > 0f && Time.time >= nextTurnAt) NewTurn();
        }

        [Rpc(SendTo.ClientsAndHost)]
        void ThrownRpc(Vector3 origin, Vector3 velocity, float time, Vector3 point, bool lost)
        {
            if (dartPrefab == null) return;
            var dart = Instantiate(dartPrefab);
            dart.Launch(origin, velocity, new DartHit { time = time, point = point, lost = lost });
            darts.Add(dart);
        }

        /// <summary>A dart that sticks into a character: it stays in the body (not in this turn's darts) and goes on its own.</summary>
        [Rpc(SendTo.ClientsAndHost)]
        void StuckRpc(Vector3 origin, Vector3 velocity, float time, Vector3 point, ulong bodyId, int bone, Vector3 localPoint, Vector3 localDirection)
        {
            if (dartPrefab == null) return;
            var dart = Instantiate(dartPrefab);
            dart.Launch(origin, velocity, new DartHit { time = time, point = point });
            dart.StickTo(bodyId, (HumanBodyBones)bone, localPoint, localDirection);
        }

        [Rpc(SendTo.ClientsAndHost)]
        void ClearRpc() => ClearDarts();

        void ClearDarts()
        {
            foreach (var d in darts) if (d != null) Destroy(d.gameObject);
            darts.Clear();
        }

        public override void OnNetworkDespawn()
        {
            ClearDarts();
            base.OnNetworkDespawn();
        }
    }
}
