using UnityEngine;
using UnityEngine.AI;

namespace GoldenMile.Bots
{
    /// <summary>
    /// Server: walks a bot's body (through its <c>ThirdPersonPlayer</c>, as a wished direction) along a NavMesh
    /// path to a goal. The town's NavMesh is built by NpcSpawner when the server starts; the bot may use every
    /// area, roads only cost more than sidewalks. Without a NavMesh (or a path) it heads straight for the goal.
    /// A body that stops making progress jumps, then sidesteps and searches the path again.
    /// Plain C#: <see cref="PlayerBot"/> owns and ticks it.
    /// </summary>
    public class BotNavigator
    {
        /// <summary>Roads and crossings (the default area) cost this much more than sidewalks.</summary>
        const float RoadCost = 2.5f;
        const float RepathInterval = 0.6f;
        const float CornerReached = 0.45f;

        readonly Transform body;
        readonly NavMeshPath path = new();
        readonly Vector3[] corners = new Vector3[64];
        int cornerCount, corner;
        Vector3 goal, pathGoal;
        float stopDistance;
        bool hasGoal, direct;
        float nextRepath;

        // Stuck detection.
        Vector3 lastPosition;
        float stuckTime, sidestepUntil;
        Vector3 sidestep;

        public BotNavigator(Transform body)
        {
            this.body = body;
            lastPosition = body.position;
        }

        /// <summary>Wished direction this frame (world, length 0..1).</summary>
        public Vector3 Move { get; private set; }
        /// <summary>The body asks for a jump (over a kerb, out of a corner).</summary>
        public bool WantsJump { get; set; }
        public bool HasGoal => hasGoal;
        /// <summary>Within the stop distance of the goal (or no goal).</summary>
        public bool Arrived { get; private set; } = true;
        /// <summary>Horizontal distance to the goal.</summary>
        public float Remaining => hasGoal ? Flat(goal - body.position).magnitude : 0f;

        /// <summary>
        /// Walk to <paramref name="target"/> and stop within <paramref name="stop"/> m of it. <paramref name="straight"/>:
        /// no path, head straight for it (the last step to a counter the NavMesh does not lead to).
        /// </summary>
        public void SetGoal(Vector3 target, float stop, bool straight = false)
        {
            stopDistance = Mathf.Max(0.2f, stop);
            if (straight != direct) { direct = straight; hasGoal = false; }
            // A goal that moved a little keeps the current path (a followed player walks on).
            if (hasGoal && (target - pathGoal).sqrMagnitude < 1.5f * 1.5f) { goal = target; return; }
            goal = target;
            hasGoal = true;
            nextRepath = 0f;
        }

        public void Stop()
        {
            hasGoal = false;
            Arrived = true;
            Move = Vector3.zero;
            cornerCount = corner = 0;
            stuckTime = 0f;
        }

        /// <summary>The body was moved (a teleport): the old path is no use.</summary>
        public void Reset()
        {
            lastPosition = body.position;
            nextRepath = 0f;
            stuckTime = 0f;
        }

        public void Tick(float dt)
        {
            Vector3 position = body.position;
            if (!hasGoal) { Move = Vector3.zero; lastPosition = position; return; }

            float remaining = Flat(goal - position).magnitude;
            Arrived = remaining <= stopDistance;
            if (Arrived) { Move = Vector3.zero; stuckTime = 0f; lastPosition = position; return; }

            if (direct) cornerCount = corner = 0;
            else if (Time.time >= nextRepath) Repath(position);

            // Follow the corners; past the last one head for the goal itself.
            while (corner < cornerCount && Flat(corners[corner] - position).magnitude < CornerReached) corner++;
            Vector3 towards = corner < cornerCount ? corners[corner] : goal;
            Vector3 dir = Flat(towards - position);
            if (dir.sqrMagnitude < 1e-4f) dir = Flat(goal - position);
            dir = dir.normalized;

            // Slow down for the last metre so the body does not overshoot.
            float speed = Mathf.Clamp01((remaining - stopDistance) / 1.0f + 0.35f);

            // Stuck: no progress although it wants to go.
            float moved = Flat(position - lastPosition).magnitude;
            lastPosition = position;
            stuckTime = moved < 0.4f * dt ? stuckTime + dt : Mathf.Max(0f, stuckTime - dt * 2f);
            // Jump only on the way, never in the last metres: next to a goal the obstacle is the counter or the
            // table it stands at, and a jump would put the body on top of it.
            bool onTheWay = !direct && remaining > 3f;
            if (onTheWay && stuckTime > 0.8f && stuckTime - dt <= 0.8f) WantsJump = true;
            if (onTheWay && stuckTime > 2f)
            {
                stuckTime = 0f;
                sidestepUntil = Time.time + 0.8f;
                sidestep = Vector3.Cross(Vector3.up, dir) * (Random.value < 0.5f ? -1f : 1f);
                nextRepath = Time.time + 0.8f;
            }
            if (Time.time < sidestepUntil) dir = (sidestep + dir * 0.3f).normalized;

            Move = dir * speed;
        }

        void Repath(Vector3 position)
        {
            nextRepath = Time.time + RepathInterval;
            pathGoal = goal;
            cornerCount = corner = 0;
            var filter = new NavMeshQueryFilter { agentTypeID = 0, areaMask = NavMesh.AllAreas };
            filter.SetAreaCost(0, RoadCost);
            if (!NavMesh.SamplePosition(position, out NavMeshHit from, 2f, filter)) return;
            if (!NavMesh.SamplePosition(goal, out NavMeshHit to, 4f, filter)) return;
            if (!NavMesh.CalculatePath(from.position, to.position, filter, path) || path.status == NavMeshPathStatus.PathInvalid) return;
            cornerCount = path.GetCornersNonAlloc(corners);
            corner = cornerCount > 1 ? 1 : 0; // the first corner is where it stands
        }

        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);
    }
}
