using GoldenMile.Town;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GoldenMile.Player
{
    /// <summary>
    /// Cheat (editor and development builds only), owner-only: Cheats/TeleportToNextBar (F7) puts the player in front
    /// of the next bar of the town plan, in plan order, starting after the bar nearest to the player. Movement is
    /// owner-authoritative (Docs/Decisions/0001), so the owner teleports itself.
    /// </summary>
    public class PlayerBarTeleportCheat : MonoBehaviour, IHumanOnly
    {
        [SerializeField] CharacterController controller;
        [SerializeField] NetworkTransform networkTransform;
        [SerializeField] ThirdPersonPlayer movement;
        [SerializeField] PlayerKnockdown knockdown;

        const float FrontDistance = 1.6f; // as the players' spawn point in front of the spawn bar

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        InputAction action;

        void OnEnable()
        {
            action = InputSystem.actions?.FindAction("Cheats/TeleportToNextBar");
            if (action == null)
            {
                Debug.LogWarning("PlayerBarTeleportCheat: action Cheats/TeleportToNextBar is missing.");
                return;
            }
            action.performed += OnTeleport;
            action.Enable();
        }

        void OnDisable()
        {
            if (action != null) action.performed -= OnTeleport;
            action = null;
        }

        void OnTeleport(InputAction.CallbackContext _)
        {
            TownLayout layout = TownLayout.Current;
            TownPlan plan = layout != null ? layout.Plan : null;
            if (plan == null || plan.lots == null) return;
            if (knockdown != null && knockdown.IsKnockedDown) return;

            // The bar nearest to the player is "this" bar; the next one in plan order is the target.
            Vector3 here = transform.position;
            int nearest = -1;
            float best = float.MaxValue;
            int count = plan.lots.Count;
            for (int i = 0; i < count; i++)
            {
                if (plan.lots[i].kind != LotKind.Bar) continue;
                Vector3 d = plan.lots[i].position - here;
                d.y = 0f;
                if (d.sqrMagnitude < best) { best = d.sqrMagnitude; nearest = i; }
            }
            if (nearest < 0) return;

            int target = nearest;
            for (int step = 1; step <= count; step++)
            {
                int i = (nearest + step) % count;
                if (plan.lots[i].kind == LotKind.Bar) { target = i; break; }
            }

            Lot bar = plan.lots[target];
            Vector3 pos = bar.position + bar.Facing * FrontDistance + Vector3.up * (TownPlan.SidewalkHeight + 0.1f);
            Quaternion rot = Quaternion.Euler(0f, bar.yaw + 180f, 0f); // facing the bar's door

            bool cc = controller != null && controller.enabled;
            if (controller != null) controller.enabled = false;
            if (networkTransform != null) networkTransform.Teleport(pos, rot, transform.localScale);
            transform.SetPositionAndRotation(pos, rot);
            if (controller != null) controller.enabled = cc;
            if (movement != null) movement.ResetVelocity();
        }
#endif
    }
}
