using GoldenMile.Npc;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// The prison's staff and bail window. <see cref="BuildClerk"/> makes Assets/Prefabs/Police/PrisonClerk.prefab:
    /// the Grandma model sitting (SitIdle, now and then SitLook; PrisonClerk.controller), her bag hidden, the origin
    /// at the middle of the seat surface (hips fitted as for the bar patrons) facing +Z. Decoration only: no network,
    /// no collider. <see cref="AddPrison"/> (called by TownSceneBuilder for every prison building) adds to a prison
    /// instance the <see cref="Prison"/> component, the <see cref="PrisonDesk"/> bail window (an in-scene placed
    /// NetworkObject at Prison_Window, hashed by TownSceneBuilder) and the clerk on the Prison_Clerk seat.
    /// GoldenMile > Build Prison Clerk.
    /// </summary>
    static class PrisonBuilder
    {
        const string ClerkModel = "Grandma";
        const string ClerkPrefabPath = "Assets/Prefabs/Police/PrisonClerk.prefab";
        const string ControllerPath = "Assets/Art/Characters/Grandma/PrisonClerk.controller";
        const string PrefabDir = "Assets/Prefabs/Police";
        /// <summary>How close (m, horizontally) the player must be to the look-at point of the bail window.</summary>
        const float DeskRange = 2f;

        /// <summary>Whether a civic building instance is a prison (not the hospital).</summary>
        public static bool IsPrison(GameObject civic) => civic != null && civic.name.StartsWith("Prison");

        [MenuItem("GoldenMile/Build Prison Clerk")]
        public static GameObject BuildClerk()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterSetup.TownsfolkModelPath(ClerkModel));
            if (model == null)
            {
                Debug.LogWarning($"[GoldenMile] {CharacterSetup.TownsfolkModelPath(ClerkModel)} is missing; no prison clerk.");
                return null;
            }
            CharacterSetup.SetupMaterial();
            var controller = BuildController();
            System.IO.Directory.CreateDirectory(PrefabDir);

            var root = new GameObject("PrisonClerk");
            try
            {
                var body = (GameObject)PrefabUtility.InstantiatePrefab(model);
                body.name = ClerkModel + "Model";
                body.transform.SetParent(root.transform, false);
                var animator = body.GetComponent<Animator>();
                if (animator == null) animator = body.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                // Face the root's +Z: the left arm on -X (as in PatronBuilder).
                Transform leftArm = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.LeftUpperArm) : null;
                if (leftArm != null && root.transform.InverseTransformPoint(leftArm.position).x > 0f)
                    body.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * body.transform.localRotation;

                // No bag on the lap of a seated clerk.
                foreach (var smr in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (smr.name.EndsWith("_Bag")) smr.gameObject.SetActive(false);

                body.transform.localPosition = -PatronBuilder.SeatedOn(animator, root.transform) + Vector3.forward * PatronBuilder.HipsAboveSeatForward;

                var prefab = PrefabUtility.SaveAsPrefabAsset(root, ClerkPrefabPath);
                Debug.Log($"[GoldenMile] Prison clerk built: {ClerkPrefabPath}");
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>SitIdle on a loop; every pass but the first goes on to SitLook and back.</summary>
        static AnimatorController BuildController()
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (ctrl == null)
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ControllerPath));
                ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            }
            var sm = ctrl.layers[0].stateMachine;
            foreach (var s in sm.states) sm.RemoveState(s.state);

            var idle = sm.AddState("Sit", new Vector3(300, 0));
            idle.motion = CharacterSetup.LoadClip("SitIdle");
            var look = sm.AddState("Look", new Vector3(300, 60));
            look.motion = CharacterSetup.LoadClip("SitLook");
            if (idle.motion == null || look.motion == null)
                Debug.LogWarning("[GoldenMile] SitIdle / SitLook clips are missing; the prison clerk will not sit.");
            sm.defaultState = idle;
            foreach (var (from, to) in new[] { (idle, look), (look, idle) })
            {
                var t = from.AddTransition(to);
                t.hasExitTime = true;
                t.exitTime = 1f;
                t.hasFixedDuration = true;
                t.duration = 0.4f;
            }
            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            return ctrl;
        }

        /// <summary>
        /// Gives <paramref name="prisonInstance"/> (a prison building in the scene) its Prison component, the bail
        /// window at Prison_Window and the clerk (<paramref name="clerkPrefab"/>) on Prison_Clerk. Missing markers are warned about.
        /// </summary>
        public static Prison AddPrison(GameObject prisonInstance, GameObject clerkPrefab)
        {
            if (prisonInstance == null) return null;
            var prison = prisonInstance.GetComponent<Prison>();
            if (prison == null) prison = prisonInstance.AddComponent<Prison>();

            Transform window = FindMarker(prisonInstance.transform, Prison.WindowName);
            Transform clerkSeat = FindMarker(prisonInstance.transform, Prison.ClerkName);
            float yaw = prisonInstance.transform.eulerAngles.y;

            if (window == null)
                Debug.LogWarning($"[GoldenMile] {prisonInstance.name}: no {Prison.WindowName} marker; no bail window.");
            else
            {
                var desk = new GameObject("PrisonDesk");
                desk.transform.SetParent(prisonInstance.transform, true);
                desk.transform.SetPositionAndRotation(window.position, Quaternion.Euler(0f, yaw, 0f));
                desk.AddComponent<NetworkObject>();
                var deskComponent = desk.AddComponent<PrisonDesk>();
                var so = new SerializedObject(deskComponent);
                so.FindProperty("prison").objectReferenceValue = prison;
                so.FindProperty("range").floatValue = DeskRange;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            if (clerkSeat == null)
                Debug.LogWarning($"[GoldenMile] {prisonInstance.name}: no {Prison.ClerkName} marker; no clerk.");
            else if (clerkPrefab != null)
            {
                var clerk = (GameObject)PrefabUtility.InstantiatePrefab(clerkPrefab);
                clerk.transform.SetParent(prisonInstance.transform, true);
                clerk.transform.SetPositionAndRotation(clerkSeat.position, Quaternion.Euler(0f, yaw, 0f));
            }
            return prison;
        }

        static Transform FindMarker(Transform root, string markerName)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == markerName) return t;
            return null;
        }
    }
}
