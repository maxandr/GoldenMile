using System.IO;
using GoldenMile.Darts;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Darts assets and the playable boards in the bars.
    /// <see cref="Build"/> (GoldenMile > Build Darts) makes:
    ///   Assets/Art/Darts/DartboardFace.png  the face, painted from <see cref="DartboardLayout"/> (so it scores what it shows)
    ///   Assets/Art/Darts/DartboardFace.asset  a unit disc facing -Z, and the materials
    ///   Assets/Prefabs/Darts/Dart.prefab  a dart from primitives (tip at the origin, pointing +Z), <see cref="ThrownDart"/>;
    ///     local only (every client flies its own copy), so it is not a network prefab.
    /// <see cref="AddBoard"/> (called by TownSceneBuilder for every bar) puts a <see cref="Dartboard"/>
    /// (in-scene placed NetworkObject) on the bar's Dartboard model: the painted face just in front
    /// of it and the oche <see cref="OcheDistance"/> in front of the board.
    /// </summary>
    static class DartsBuilder
    {
        const string ArtDir = "Assets/Art/Darts";
        const string FaceTexturePath = ArtDir + "/DartboardFace.png";
        const string FaceMeshPath = ArtDir + "/DartboardFace.asset";
        const string FaceMaterialPath = ArtDir + "/M_DartboardFace.mat";
        const string DartPrefabPath = "Assets/Prefabs/Darts/Dart.prefab";
        const int TextureSize = 1024;

        /// <summary>From the face to the throw line (m). The board is ~1.9× a real one, the room is small.</summary>
        const float OcheDistance = 1.7f;
        /// <summary>How far in front of the board model the painted face sits (m).</summary>
        const float FaceGap = 0.004f;
        /// <summary>The name of the board model in the bar module (Town.fbx).</summary>
        const string BoardModelName = "Dartboard";

        [MenuItem("GoldenMile/Build Darts")]
        public static ThrownDart Build()
        {
            Directory.CreateDirectory(ArtDir);
            BuildFaceTexture();
            BuildFaceMesh();
            BuildFaceMaterial();
            var dart = BuildDartPrefab();
            AssetDatabase.SaveAssets();
            Debug.Log("[GoldenMile] Darts built: " + DartPrefabPath + ", " + FaceTexturePath);
            return dart;
        }

        // ---------------------------------------------------------------- the board in a bar

        /// <summary>
        /// A playable board on the bar module's Dartboard model: a scene object (not a child of the
        /// bar) at the centre of the face, +Z into the wall, with the painted face and the oche.
        /// </summary>
        public static void AddBoard(Transform bar, ThrownDart dartPrefab)
        {
            Transform model = FindChild(bar, BoardModelName);
            if (model == null || !model.TryGetComponent(out Renderer modelRenderer))
            {
                Debug.LogWarning($"[GoldenMile] No {BoardModelName} in {bar.name}; no darts there.");
                return;
            }

            // The board hangs on a wall: its thinnest horizontal side is the normal; it points into the room.
            Bounds b = BarFrame.Bounds(modelRenderer, bar);
            bool alongX = b.size.x < b.size.z;
            Vector3 normal = bar.TransformDirection(alongX ? Vector3.right : Vector3.forward);
            float halfThickness = alongX ? b.extents.x : b.extents.z;
            Vector3 center = bar.TransformPoint(b.center);
            Transform shell = FindChild(bar, "Bar_Shell");
            Vector3 inside = shell != null && shell.TryGetComponent(out Renderer shellRenderer) ? shellRenderer.bounds.center : bar.position;
            if (Vector3.Dot(inside - center, normal) < 0f) normal = -normal;
            float faceRadius = Mathf.Max(b.size.y, alongX ? b.size.z : b.size.x) * 0.5f;

            var root = new GameObject("Dartboard_" + bar.name);
            root.transform.SetPositionAndRotation(center + normal * (halfThickness + FaceGap), Quaternion.LookRotation(-normal, Vector3.up));

            var face = new GameObject("Face");
            face.transform.SetParent(root.transform, false);
            face.transform.localScale = new Vector3(faceRadius, faceRadius, 1f);
            face.AddComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(FaceMeshPath);
            var faceRenderer = face.AddComponent<MeshRenderer>();
            faceRenderer.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(FaceMaterialPath);
            faceRenderer.shadowCastingMode = ShadowCastingMode.Off;

            // The oche: on the floor in front of the board, facing it.
            var oche = new GameObject("Oche").transform;
            oche.SetParent(root.transform, false);
            Vector3 ochePos = root.transform.position + normal * OcheDistance;
            Physics.SyncTransforms();
            ochePos.y = Physics.Raycast(ochePos, Vector3.down, out RaycastHit floor, 3f, ~0, QueryTriggerInteraction.Ignore)
                ? floor.point.y
                : bar.position.y;
            oche.SetPositionAndRotation(ochePos, Quaternion.LookRotation(-normal, Vector3.up));

            root.AddComponent<NetworkObject>();
            var board = root.AddComponent<Dartboard>();
            var so = new SerializedObject(board);
            so.FindProperty("oche").objectReferenceValue = oche;
            so.FindProperty("faceRadius").floatValue = faceRadius;
            so.FindProperty("dartPrefab").objectReferenceValue = dartPrefab;
            // Usable from the oche and a bit beyond (the range is measured to the face centre).
            so.FindProperty("range").floatValue = OcheDistance + 0.9f;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---------------------------------------------------------------- face

        static readonly Color Black = new(0.06f, 0.06f, 0.06f);
        static readonly Color Cream = new(0.93f, 0.86f, 0.7f);
        static readonly Color Red = new(0.75f, 0.08f, 0.08f);
        static readonly Color Green = new(0.04f, 0.45f, 0.18f);
        static readonly Color Wire = new(0.72f, 0.72f, 0.7f);
        static readonly Color Digit = new(0.92f, 0.92f, 0.88f);
        const float WireMm = 0.8f;
        const float NumberRadiusMm = 198f, NumberHeightMm = 28f;

        // 5×7 digits, top row first.
        static readonly string[][] Glyphs =
        {
            new[] { "01110", "10001", "10011", "10101", "11001", "10001", "01110" },
            new[] { "00100", "01100", "00100", "00100", "00100", "00100", "01110" },
            new[] { "01110", "10001", "00001", "00010", "00100", "01000", "11111" },
            new[] { "11111", "00010", "00100", "00010", "00001", "10001", "01110" },
            new[] { "00010", "00110", "01010", "10010", "11111", "00010", "00010" },
            new[] { "11111", "10000", "11110", "00001", "00001", "10001", "01110" },
            new[] { "00110", "01000", "10000", "11110", "10001", "10001", "01110" },
            new[] { "11111", "00001", "00010", "00100", "01000", "01000", "01000" },
            new[] { "01110", "10001", "10001", "01110", "10001", "10001", "01110" },
            new[] { "01110", "10001", "10001", "01111", "00001", "00010", "01100" },
        };

        static void BuildFaceTexture()
        {
            var tex = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, false);
            var pixels = new Color[TextureSize * TextureSize];
            const int ss = 2; // 2×2 supersampling
            float mmPerPixel = 2f * DartboardLayout.FaceRadiusMm / TextureSize;
            for (int py = 0; py < TextureSize; py++)
            for (int px = 0; px < TextureSize; px++)
            {
                Color sum = Color.clear;
                for (int sy = 0; sy < ss; sy++)
                for (int sx = 0; sx < ss; sx++)
                {
                    var mm = new Vector2((px + (sx + 0.5f) / ss) * mmPerPixel - DartboardLayout.FaceRadiusMm,
                                         (py + (sy + 0.5f) / ss) * mmPerPixel - DartboardLayout.FaceRadiusMm);
                    sum += FaceColor(mm);
                }
                pixels[py * TextureSize + px] = sum / (ss * ss);
            }
            tex.SetPixels(pixels);
            tex.Apply();
            File.WriteAllBytes(FaceTexturePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(FaceTexturePath, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(FaceTexturePath) is TextureImporter ti)
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = true;
                ti.mipmapEnabled = true;
                ti.anisoLevel = 8;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.maxTextureSize = TextureSize;
                ti.SaveAndReimport();
            }
        }

        /// <summary>The colour of the face at <paramref name="mm"/> (board mm, x right, y up).</summary>
        static Color FaceColor(Vector2 mm)
        {
            float r = mm.magnitude;
            if (r > DartboardLayout.DoubleOuterMm + WireMm) return IsDigit(mm) ? Digit : Black;

            float[] rings =
            {
                DartboardLayout.InnerBullMm, DartboardLayout.OuterBullMm, DartboardLayout.TrebleInnerMm,
                DartboardLayout.TrebleOuterMm, DartboardLayout.DoubleInnerMm, DartboardLayout.DoubleOuterMm,
            };
            foreach (float ring in rings)
                if (Mathf.Abs(r - ring) < WireMm * 0.5f) return Wire;

            if (r > DartboardLayout.OuterBullMm)
            {
                // Distance to the nearest sector border (borders at 9° + k·18° clockwise from the top).
                float angle = Mathf.Atan2(mm.x, mm.y) * Mathf.Rad2Deg + 360f;
                float off = Mathf.Repeat(angle - 9f, 18f);
                float toBorder = Mathf.Min(off, 18f - off) * Mathf.Deg2Rad * r;
                if (toBorder < WireMm * 0.5f) return Wire;
            }

            int code = DartboardLayout.Code(mm);
            int value = code / 4, mult = code % 4;
            if (value == 25) return mult == 2 ? Red : Green;
            bool dark = DartboardLayout.IsDarkSector(DartboardLayout.SectorIndex(mm));
            if (mult >= 2) return dark ? Red : Green;
            return dark ? Black : Cream;
        }

        /// <summary>Whether <paramref name="mm"/> is on the number of the sector it is in (upright digits round the ring).</summary>
        static bool IsDigit(Vector2 mm)
        {
            int index = DartboardLayout.SectorIndex(mm);
            string number = DartboardLayout.Sectors[index].ToString();
            float a = index * 18f * Mathf.Deg2Rad;
            Vector2 centre = new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * NumberRadiusMm;

            float unit = NumberHeightMm / 7f;
            float widthUnits = number.Length * 6 - 1;
            float u = (mm.x - centre.x) / unit + widthUnits / 2f;   // 0 at the left edge
            float v = (centre.y - mm.y) / unit + 3.5f;              // 0 at the top
            if (u < 0f || v < 0f || u >= widthUnits || v >= 7f) return false;
            int col = Mathf.FloorToInt(u), row = Mathf.FloorToInt(v);
            int digit = col / 6, x = col % 6;
            if (x == 5) return false; // spacing
            return Glyphs[number[digit] - '0'][row][x] == '1';
        }

        /// <summary>A disc of radius 1 in the XY plane, seen from -Z (front faces towards -Z), UV 0..1 across it.</summary>
        static void BuildFaceMesh()
        {
            const int segments = 96;
            var verts = new Vector3[segments + 1];
            var uvs = new Vector2[segments + 1];
            var normals = new Vector3[segments + 1];
            var tris = new int[segments * 3];
            verts[0] = Vector3.zero; uvs[0] = new Vector2(0.5f, 0.5f); normals[0] = Vector3.back;
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                var p = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                verts[i + 1] = p;
                uvs[i + 1] = p * 0.5f + new Vector2(0.5f, 0.5f);
                normals[i + 1] = Vector3.back;
                // Clockwise as seen from -Z: centre, next, this.
                tris[i * 3] = 0;
                tris[i * 3 + 1] = (i + 1) % segments + 1;
                tris[i * 3 + 2] = i + 1;
            }
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(FaceMeshPath);
            bool created = mesh == null;
            if (created) mesh = new Mesh { name = "DartboardFace" };
            mesh.Clear();
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.normals = normals;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            if (created) AssetDatabase.CreateAsset(mesh, FaceMeshPath);
            else EditorUtility.SetDirty(mesh);
        }

        static void BuildFaceMaterial()
        {
            var mat = LitMaterial(FaceMaterialPath, Color.white, 0f, 0.15f);
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(FaceTexturePath));
            EditorUtility.SetDirty(mat);
        }

        // ---------------------------------------------------------------- dart

        static ThrownDart BuildDartPrefab()
        {
            var steel = LitMaterial(ArtDir + "/M_DartSteel.mat", new Color(0.8f, 0.8f, 0.82f), 1f, 0.75f);
            var barrel = LitMaterial(ArtDir + "/M_DartBarrel.mat", new Color(0.25f, 0.26f, 0.28f), 1f, 0.6f);
            var shaft = LitMaterial(ArtDir + "/M_DartShaft.mat", new Color(0.05f, 0.05f, 0.05f), 0f, 0.5f);
            var flight = LitMaterial(ArtDir + "/M_DartFlight.mat", new Color(0.85f, 0.1f, 0.1f), 0f, 0.3f);

            var root = new GameObject("Dart");
            try
            {
                // Lengths along -Z from the tip (m), real size; the root is scaled up below.
                Rod(root.transform, "Tip", 0f, 0.04f, 0.0035f, steel);
                Rod(root.transform, "Barrel", 0.04f, 0.095f, 0.009f, barrel);
                Rod(root.transform, "Shaft", 0.095f, 0.15f, 0.0045f, shaft);
                for (int i = 0; i < 2; i++)
                {
                    var f = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Object.DestroyImmediate(f.GetComponent<Collider>());
                    f.name = "Flight" + (i + 1);
                    f.transform.SetParent(root.transform, false);
                    f.transform.localPosition = new Vector3(0f, 0f, -0.15f);
                    f.transform.localRotation = Quaternion.Euler(0f, 0f, i * 90f);
                    f.transform.localScale = new Vector3(0.036f, 0.0008f, 0.045f);
                    f.GetComponent<MeshRenderer>().sharedMaterial = flight;
                }
                // The board is ~1.9× a real one: a real-sized dart is hard to see in it.
                root.transform.localScale = Vector3.one * 1.5f;
                root.AddComponent<ThrownDart>();

                Directory.CreateDirectory(Path.GetDirectoryName(DartPrefabPath));
                var prefab = PrefabUtility.SaveAsPrefabAsset(root, DartPrefabPath);
                return prefab.GetComponent<ThrownDart>();
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>A cylinder along -Z from <paramref name="from"/> to <paramref name="to"/> metres behind the tip.</summary>
        static void Rod(Transform parent, string name, float from, float to, float diameter, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0f, -(from + to) * 0.5f);
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            go.transform.localScale = new Vector3(diameter, (to - from) * 0.5f, diameter);
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        static Material LitMaterial(string path, Color color, float metallic, float smoothness)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Transform FindChild(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }
    }
}
