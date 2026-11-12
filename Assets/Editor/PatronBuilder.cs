using System.Collections.Generic;
using System.Text.RegularExpressions;
using GoldenMile.Npc;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// The customers in the bars. <see cref="BuildPrefabs"/> makes Assets/Prefabs/Patrons/Patron_{name}.prefab
    /// from the townsfolk models: the root's origin is where the seat's surface is under them (measured on the
    /// mesh in the SitIdle pose, so every body rests on the seat), +Z is the way they face.
    /// <see cref="AddPatrons"/> seats a seeded handful in a bar, on its stools, chairs and booths, as in-scene placed
    /// NetworkObjects: only in the island bar, which is always occupied. <see cref="AddSeats"/> bakes free
    /// <see cref="BarSeat"/>s in every other bar, for townsfolk on a bar errand to sit on (BarSitter).
    /// GoldenMile > Build Patron Prefabs; TownSceneBuilder calls both.
    /// </summary>
    static class PatronBuilder
    {
        const string PrefabDir = "Assets/Prefabs/Patrons";
        const string ScreenName = "TV_Football_Screen";
        // The grannies have their own views on drinking (GrandmaPatrol), so no Grandma on a bar stool;
        // the police are on duty (PolicePatrol), so no officers either.
        static readonly string[] Models = { "Elder", "Skater", "Streetwise" };
        // The townsfolk's faces are ordinary: their mouths are ~14 cm in front of the head bone.
        internal static readonly Vector3 MouthFromHead = new(0f, 0.02f, 0.14f);

        static readonly Regex SeatName = new(@"^(IrishPub_)?(Chair|BarStool)_\d+$");
        static readonly Regex TableName = new(@"^Table_\d+$");

        const float MugHeadroomFromEdge = 0.14f, MugToTheLeft = 0.14f;
        internal const float HipsAboveSeatForward = 0.04f; // hips this far forward of the middle of the seat
        const float ApproachBehind = 0.6f; // a BarSeat's approach point is this far behind the seat

        [MenuItem("GoldenMile/Build Patron Prefabs")]
        public static GameObject[] BuildPrefabs()
        {
            var controller = CharacterSetup.BuildPatronController();
            System.IO.Directory.CreateDirectory(PrefabDir);
            var drink = CharacterSetup.LoadClip("Drink");
            var result = new List<GameObject>();
            RemoveStalePatrons();
            foreach (string name in Models)
            {
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterSetup.TownsfolkModelPath(name));
                if (model == null)
                {
                    Debug.LogWarning($"[GoldenMile] {CharacterSetup.TownsfolkModelPath(name)} is missing; no patron {name}.");
                    continue;
                }
                result.Add(BuildOne(name, model, controller, drink != null ? drink.length : 4f));
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[GoldenMile] Patron prefabs built: {result.Count} in {PrefabDir}");
            return result.ToArray();
        }

        /// <summary>Deletes Patron_*.prefab of models no longer in <see cref="Models"/> (the officers) and drops them, and any empty entries, from the network prefab list.</summary>
        static void RemoveStalePatrons()
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>("Assets/DefaultNetworkPrefabs.asset");
            if (!AssetDatabase.IsValidFolder(PrefabDir)) return;
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { PrefabDir }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string file = System.IO.Path.GetFileNameWithoutExtension(path);
                if (!file.StartsWith("Patron_") || System.Array.IndexOf(Models, file.Substring("Patron_".Length)) >= 0) continue;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (list != null) DropFromList(list, e => e.Prefab == prefab);
                AssetDatabase.DeleteAsset(path);
            }
            if (list != null) DropFromList(list, e => e.Prefab == null);
        }

        static void DropFromList(NetworkPrefabsList list, System.Predicate<NetworkPrefab> match)
        {
            var doomed = new List<NetworkPrefab>();
            foreach (var entry in list.PrefabList) if (match(entry)) doomed.Add(entry);
            if (doomed.Count == 0) return;
            foreach (var entry in doomed) list.Remove(entry);
            EditorUtility.SetDirty(list);
        }

        static GameObject BuildOne(string name, GameObject model, RuntimeAnimatorController controller, float drinkSeconds)
        {
            var root = new GameObject("Patron_" + name);
            try
            {
                var body = (GameObject)PrefabUtility.InstantiatePrefab(model);
                body.name = name + "Model";
                body.transform.SetParent(root.transform, false);
                var animator = body.GetComponent<Animator>();
                if (animator == null) animator = body.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                // Face the root's +Z: the left arm on -X (as in NpcPrefabBuilder).
                Transform leftArm = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.LeftUpperArm) : null;
                if (leftArm != null && root.transform.InverseTransformPoint(leftArm.position).x > 0f)
                    body.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * body.transform.localRotation;

                body.transform.localPosition = -SeatedOn(animator, root.transform) + Vector3.forward * HipsAboveSeatForward;

                GameObject heldMug = PlayerPrefabBuilder.AddHeldMug(animator, MouthFromHead);
                var mugHolder = new GameObject("TableMug").transform;
                mugHolder.SetParent(root.transform, false);
                DrinkPrefabBuilder.AddMugModel(mugHolder, out _);

                var head = body.AddComponent<PatronHead>();
                root.AddComponent<NetworkObject>();
                NpcPrefabBuilder.AddHitReaction(root, animator);

                // Something for blows and darts to land on (the seat holds no one up).
                var capsule = root.AddComponent<CapsuleCollider>();
                capsule.height = 1.05f;
                capsule.radius = 0.24f;
                capsule.center = new Vector3(0f, 0.36f, 0f);

                var patron = root.AddComponent<BarPatron>();
                var so = new SerializedObject(patron);
                so.FindProperty("animator").objectReferenceValue = animator;
                so.FindProperty("head").objectReferenceValue = head;
                so.FindProperty("tableMug").objectReferenceValue = mugHolder.gameObject;
                so.FindProperty("heldMug").objectReferenceValue = heldMug;
                so.FindProperty("drinkSeconds").floatValue = Mathf.Max(1f, drinkSeconds - 0.3f);
                so.ApplyModifiedPropertiesWithoutUndo();

                GoldenMile.Town.TownKit.SetInteriorLayer(root);
                return PrefabUtility.SaveAsPrefabAsset(root, $"{PrefabDir}/{root.name}.prefab");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// What the body rests on in the SitIdle pose, in <paramref name="root"/>'s space: the lowest point of the
        /// mesh the hips bone carries (the buttocks), directly under the hips.
        /// </summary>
        internal static Vector3 SeatedOn(Animator animator, Transform root)
        {
            var clip = CharacterSetup.LoadClip("SitIdle");
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            if (clip == null || hips == null) { Debug.LogWarning($"[GoldenMile] {root.name}: no SitIdle clip or hips; not fitted to the seat."); return Vector3.zero; }

            AnimationMode.StartAnimationMode();
            try
            {
                AnimationMode.BeginSampling();
                AnimationMode.SampleAnimationClip(animator.gameObject, clip, 0f);
                AnimationMode.EndSampling();

                Vector3 hipsAt = hips.position;
                float lowest = hipsAt.y;
                var mesh = new Mesh();
                foreach (var smr in animator.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    int hipsIndex = System.Array.IndexOf(smr.bones, hips);
                    if (hipsIndex < 0) continue;
                    smr.BakeMesh(mesh, true);
                    var toWorld = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                    var vertices = mesh.vertices;
                    var weights = smr.sharedMesh.boneWeights;
                    for (int i = 0; i < vertices.Length && i < weights.Length; i++)
                    {
                        // Only what the hips carry: with short cartoon legs the feet are right under them too.
                        var w = weights[i];
                        float carried = (w.boneIndex0 == hipsIndex ? w.weight0 : 0f) + (w.boneIndex1 == hipsIndex ? w.weight1 : 0f)
                                      + (w.boneIndex2 == hipsIndex ? w.weight2 : 0f) + (w.boneIndex3 == hipsIndex ? w.weight3 : 0f);
                        if (carried < 0.5f) continue;
                        Vector3 p = toWorld.MultiplyPoint3x4(vertices[i]);
                        if (p.y < lowest) lowest = p.y;
                    }
                }
                Object.DestroyImmediate(mesh);
                Vector3 seat = root.InverseTransformPoint(new Vector3(hipsAt.x, lowest, hipsAt.z));
                Debug.Log($"[GoldenMile] {root.name}: seated at {seat}, hips {hipsAt.y - lowest:0.00} m above the seat.");
                return seat;
            }
            finally
            {
                AnimationMode.StopAnimationMode();
            }
        }

        struct Seat
        {
            public string name;
            public Vector3 position, forward, mug;
            public Transform table; // null at the counter
        }

        /// <summary>Seats a handful of patrons in <paramref name="bar"/>, the same ones for the same seed; returns how many.</summary>
        public static int AddPatrons(Transform bar, GameObject[] prefabs, int seed)
        {
            if (prefabs.Length == 0) return 0;
            Physics.SyncTransforms();
            var rng = new System.Random(seed);
            FindSeats(bar, out var stools, out var tables);

            var chosen = new List<Seat>();
            Shuffle(stools, rng);
            for (int i = 0, n = rng.Next(2, 4); i < n && i < stools.Count; i++) chosen.Add(stools[i]);
            var tableKeys = new List<Transform>(tables.Keys);
            tableKeys.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            Shuffle(tableKeys, rng);
            for (int t = 0, used = rng.Next(2, 4); t < used && t < tableKeys.Count; t++)
            {
                var seats = tables[tableKeys[t]];
                Shuffle(seats, rng);
                // Mostly in twos, sometimes someone alone or three friends.
                int r = rng.Next(10);
                int count = r < 2 ? 1 : r < 8 ? 2 : 3;
                for (int i = 0; i < count && i < seats.Count; i++) chosen.Add(seats[i]);
            }

            Transform screen = FindByName(bar, ScreenName);
            if (screen == null) Debug.LogWarning($"[GoldenMile] No {ScreenName} in {bar.name}; its patrons have no TV to watch.");

            int body = rng.Next(prefabs.Length);
            for (int i = 0; i < chosen.Count; i++)
            {
                Seat seat = chosen[i];
                var patron = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[(body + i) % prefabs.Length]);
                patron.name = $"Patron_{bar.name}_{i}";
                patron.transform.SetPositionAndRotation(seat.position, Quaternion.LookRotation(seat.forward));
                FindByName(patron.transform, "TableMug").position = seat.mug;

                var so = new SerializedObject(patron.GetComponent<BarPatron>());
                bool canSee = false;
                if (screen != null)
                {
                    Vector3 toScreen = screen.position - seat.position;
                    toScreen.y = 0f;
                    canSee = Vector3.Dot(toScreen.normalized, seat.forward) > -0.25f; // up to ~105 degrees of turning
                }
                so.FindProperty("tv").objectReferenceValue = canSee ? screen : null;
                so.FindProperty("supportsHome").boolValue = rng.Next(2) == 0;

                // Whoever sits nearest, if they are near enough for a chat.
                float best = float.MaxValue;
                Vector3 neighbour = default;
                for (int j = 0; j < chosen.Count; j++)
                {
                    if (j == i) continue;
                    float d = (chosen[j].position - seat.position).sqrMagnitude;
                    if (d < best) { best = d; neighbour = chosen[j].position; }
                }
                bool talks = best < 2.4f * 2.4f;
                so.FindProperty("hasNeighbour").boolValue = talks;
                if (talks) so.FindProperty("neighbourHead").vector3Value = neighbour + Vector3.up * 0.75f;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            return chosen.Count;
        }

        /// <summary>
        /// Bakes a <see cref="BarSeat"/> for every stool, chair and booth place of <paramref name="bar"/>, as children of
        /// the bar (for an ordinary bar: its customers are townsfolk who take a free seat). Numbered from
        /// <paramref name="nextId"/> in a fixed order (stools by name, then the tables by name with their seats by name);
        /// returns how many. No randomness.
        /// </summary>
        public static int AddSeats(Transform bar, ref int nextId)
        {
            Physics.SyncTransforms();
            FindSeats(bar, out var stools, out var tables);

            var ordered = new List<Seat>();
            stools.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            ordered.AddRange(stools);
            var tableKeys = new List<Transform>(tables.Keys);
            tableKeys.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            foreach (var key in tableKeys)
            {
                var seats = tables[key];
                seats.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
                ordered.AddRange(seats);
            }

            Transform screen = FindByName(bar, ScreenName);
            if (screen == null) Debug.LogWarning($"[GoldenMile] No {ScreenName} in {bar.name}; its customers have no TV to watch.");

            foreach (Seat seat in ordered)
            {
                var go = new GameObject($"BarSeat_{seat.name}");
                go.transform.SetParent(bar, false);
                go.transform.SetPositionAndRotation(seat.position, Quaternion.LookRotation(seat.forward));

                bool canSee = false;
                if (screen != null)
                {
                    Vector3 toScreen = screen.position - seat.position;
                    toScreen.y = 0f;
                    canSee = Vector3.Dot(toScreen.normalized, seat.forward) > -0.25f; // up to ~105 degrees of turning
                }
                // Behind the seat, on the bar's floor; the NavMesh refines it at runtime.
                Vector3 approach = seat.position - seat.forward * ApproachBehind;
                approach.y = bar.position.y;

                var component = go.AddComponent<BarSeat>();
                var so = new SerializedObject(component);
                so.FindProperty("id").intValue = nextId++;
                so.FindProperty("mug").vector3Value = seat.mug;
                so.FindProperty("tv").objectReferenceValue = canSee ? screen : null;
                so.FindProperty("approach").vector3Value = approach;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            return ordered.Count;
        }

        static void FindSeats(Transform bar, out List<Seat> stools, out Dictionary<Transform, List<Seat>> tables)
        {
            stools = new List<Seat>();
            tables = new Dictionary<Transform, List<Seat>>();
            var tableList = new List<Transform>();
            Transform counter = null, booths = null;
            var seatObjects = new List<Transform>();
            foreach (var t in bar.GetComponentsInChildren<Transform>(true))
            {
                if (TableName.IsMatch(t.name)) tableList.Add(t);
                else if (SeatName.IsMatch(t.name)) seatObjects.Add(t);
                else if (t.name == "BarCounter") counter = t;
                else if (t.name == "IrishPub_Booths") booths = t;
            }

            foreach (var t in seatObjects)
            {
                if (!Surface(t, Centre(t), out Vector3 top))
                {
                    Debug.LogWarning($"[GoldenMile] {bar.name}: no seat surface on {t.name}.");
                    continue;
                }
                if (t.name.Contains("BarStool"))
                {
                    // Facing the counter, with the mug on its near edge.
                    Vector3 forward = -bar.forward;
                    if (counter != null)
                        stools.Add(new Seat { name = t.name, position = top, forward = forward, mug = OnCounter(bar, counter, top, forward) });
                    continue;
                }
                Transform table = Nearest(tableList, top);
                if (table == null) continue;
                AddTableSeat(tables, table, t.name, top);
            }

            // The booths in the Irish pub: two places on each bench, across the table from each other.
            if (booths == null) return;
            foreach (var table in tableList)
            {
                if (table.name != "Table_03" && table.name != "Table_06") continue;
                Vector3 c = Centre(table);
                foreach (float across in new[] { -1f, 1f })
                    foreach (float along in new[] { -0.4f, 0.4f })
                    {
                        Vector3 spot = c + bar.forward * (across * 1.2f) + bar.right * along;
                        if (Surface(booths, spot, out Vector3 top)) AddTableSeat(tables, table, $"Booth_{table.name}_{across}_{along}", top);
                    }
            }
        }

        static void AddTableSeat(Dictionary<Transform, List<Seat>> tables, Transform table, string name, Vector3 top)
        {
            Vector3 c = Centre(table);
            Vector3 forward = c - top;
            forward.y = 0f;
            forward.Normalize();
            if (!tables.TryGetValue(table, out var list)) tables[table] = list = new List<Seat>();
            // On the table in front of them, by the left hand.
            Vector3 left = Vector3.Cross(forward, Vector3.up);
            Vector3 mug = top + forward * (Vector3.Distance(Flat(top), Flat(c)) - 0.45f) + left * MugToTheLeft;
            Surface(table, mug, out mug);
            list.Add(new Seat { name = name, position = top, forward = forward, mug = mug, table = table });
        }

        static Vector3 OnCounter(Transform bar, Transform counter, Vector3 top, Vector3 forward)
        {
            // In the bar's axes, where the counter's box is the counter whichever way the bar stands.
            Bounds box = BarFrame.Bounds(counter.GetComponent<Renderer>(), bar);
            Vector3 local = bar.InverseTransformPoint(top), localForward = bar.InverseTransformDirection(forward);
            // Where the seat's view line enters the counter's box, a little further in.
            var from = new Vector3(local.x, box.center.y, local.z);
            Vector3 mug = box.IntersectRay(new Ray(from, localForward), out float dist)
                ? from + localForward * (dist + MugHeadroomFromEdge)
                : from + localForward * 0.6f;
            mug += Vector3.Cross(localForward, Vector3.up) * MugToTheLeft;
            mug.y = box.max.y;
            Surface(counter, bar.TransformPoint(mug), out mug);
            return mug;
        }

        /// <summary>The top of <paramref name="t"/>'s collider above or below <paramref name="at"/>.</summary>
        static bool Surface(Transform t, Vector3 at, out Vector3 top)
        {
            top = at;
            var collider = t.GetComponent<Collider>();
            if (collider == null) return false;
            if (!collider.Raycast(new Ray(new Vector3(at.x, at.y + 3f, at.z), Vector3.down), out RaycastHit hit, 6f)) return false;
            top = hit.point;
            return true;
        }

        static Vector3 Centre(Transform t) => t.TryGetComponent(out Renderer r) ? r.bounds.center : t.position;
        static Vector3 Flat(Vector3 v) => new(v.x, 0f, v.z);

        static Transform Nearest(List<Transform> list, Vector3 point)
        {
            Transform best = null;
            float bestD = float.MaxValue;
            foreach (var t in list)
            {
                float d = (Flat(Centre(t)) - Flat(point)).sqrMagnitude;
                if (d < bestD) { bestD = d; best = t; }
            }
            return best;
        }

        static Transform FindByName(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static void Shuffle<T>(IList<T> list, System.Random rng)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
