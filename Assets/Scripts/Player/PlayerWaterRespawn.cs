using GoldenMile.Town;
using Unity.Netcode.Components;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// Owner-only. On a town with an island bar, a player who sinks into the pond is put back on the furthest
    /// checkpoint reached (or the start). After reaching the island, the next respawn is the exit on the bank.
    /// Movement is owner-authoritative (Docs/Decisions/0001), so the owner teleports itself.
    /// </summary>
    public class PlayerWaterRespawn : MonoBehaviour
    {
        [SerializeField] CharacterController controller;
        [SerializeField] NetworkTransform networkTransform;
        [SerializeField] ThirdPersonPlayer movement;
        [SerializeField] PlayerKnockdown knockdown;

        const float CheckpointRadius = 2.5f;
        const float CheckpointDeckTolerance = 0.3f;
        const float SinkDepth = 0.6f;
        const float Cooldown = 1f;
        const float GoalMinY = -0.3f;

        IslandPlan island;
        int checkpointIndex = -1;
        bool goalReached;
        float nextTeleportAt;

        void OnEnable()
        {
            checkpointIndex = -1;
            goalReached = false;
        }

        void Update()
        {
            TownLayout layout = TownLayout.Current;
            TownPlan plan = layout != null ? layout.Plan : null;
            IslandPlan current = plan != null && plan.HasIsland ? plan.island : null;
            if (current != island)
            {
                island = current;
                checkpointIndex = -1;
                goalReached = false;
            }
            if (island == null) return;

            Vector3 pos = transform.position;
            Track(pos);

            if (!island.InPond(pos) || pos.y >= island.waterLevel - SinkDepth || Time.time < nextTeleportAt) return;
            // Wait for the get-up of a player knocked down in the water.
            if (knockdown != null && knockdown.IsKnockedDown) return;
            Respawn();
        }

        void Track(Vector3 pos)
        {
            Vector3 flat = pos - island.center;
            flat.y = 0f;
            if (pos.y >= GoalMinY && flat.sqrMagnitude <= island.radius * island.radius)
            {
                // Course finished: progress resets, the next respawn is the exit.
                goalReached = true;
                checkpointIndex = -1;
                return;
            }

            CoursePoint[] cps = island.checkpoints;
            if (cps == null) return;
            for (int i = cps.Length - 1; i > checkpointIndex; i--)
            {
                Vector3 cp = cps[i].position;
                if (pos.y < cp.y - CheckpointDeckTolerance) continue;
                Vector3 d = cp - pos;
                d.y = 0f;
                if (d.sqrMagnitude > CheckpointRadius * CheckpointRadius) continue;
                checkpointIndex = i;
                goalReached = false;
                return;
            }
        }

        void Respawn()
        {
            CoursePoint target;
            if (goalReached) target = island.exit;
            else if (checkpointIndex >= 0 && island.checkpoints != null && checkpointIndex < island.checkpoints.Length)
                target = island.checkpoints[checkpointIndex];
            else target = island.start;
            // Back on the bank: a new try at the course starts from the pier.
            goalReached = false;

            Vector3 pos = target.position + Vector3.up * 0.1f;
            Quaternion rot = Quaternion.Euler(0f, target.yaw, 0f);

            bool cc = controller != null && controller.enabled;
            if (controller != null) controller.enabled = false;
            if (networkTransform != null) networkTransform.Teleport(pos, rot, transform.localScale);
            transform.SetPositionAndRotation(pos, rot);
            if (controller != null) controller.enabled = cc;
            if (movement != null) movement.ResetVelocity();
            nextTeleportAt = Time.time + Cooldown;
        }
    }
}
