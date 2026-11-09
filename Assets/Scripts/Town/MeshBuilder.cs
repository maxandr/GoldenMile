using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GoldenMile.Town
{
    /// <summary>Collects faces per material into one mesh with a submesh per material.</summary>
    public sealed class MeshBuilder
    {
        readonly List<Vector3> vertices = new();
        readonly List<Vector3> normals = new();
        readonly List<Vector2> uvs = new();
        readonly List<Material> materials = new();
        readonly List<List<int>> triangles = new();

        public Material[] Materials => materials.ToArray();

        List<int> Submesh(Material mat)
        {
            int sub = materials.IndexOf(mat);
            if (sub >= 0) return triangles[sub];
            materials.Add(mat);
            triangles.Add(new List<int>());
            return triangles[^1];
        }

        void Vertex(Vector3 p, Vector3 n, Vector2 uv)
        {
            vertices.Add(p);
            normals.Add(n);
            uvs.Add(uv);
        }

        /// <summary>
        /// A box standing on y = 0 in the frame of a line from <paramref name="origin"/> along
        /// <paramref name="dir"/>: <paramref name="t0"/>..<paramref name="t1"/> along it,
        /// <paramref name="c0"/>..<paramref name="c1"/> to its right, <paramref name="top"/> high.
        /// With <paramref name="topOnly"/> just the top face.
        /// </summary>
        public void Slab(Material mat, Vector3 origin, Vector3 dir, float t0, float t1, float c0, float c1, float top, bool topOnly = false)
        {
            Vector3 right = Vector3.Cross(Vector3.up, dir);
            Vector3 P(float t, float c, float y) => origin + dir * t + right * c + Vector3.up * y;
            Quad(mat, P(t0, c0, top), P(t1, c0, top), P(t1, c1, top), P(t0, c1, top));
            if (topOnly) return;
            Side(mat, P(t0, c1, 0f), P(t1, c1, 0f), top);
            Side(mat, P(t1, c1, 0f), P(t1, c0, 0f), top);
            Side(mat, P(t1, c0, 0f), P(t0, c0, 0f), top);
            Side(mat, P(t0, c0, 0f), P(t0, c1, 0f), top);
        }

        /// <summary>A vertical face from <paramref name="a"/> to <paramref name="b"/>, facing to the right of a→b.</summary>
        public void Side(Material mat, Vector3 a, Vector3 b, float height)
        {
            Vector3 up = Vector3.up * height;
            Quad(mat, a, a + up, b + up, b);
        }

        /// <summary>A flat quad, clockwise seen from the front. UVs: planar, in metres.</summary>
        public void Quad(Material mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            if (n.sqrMagnitude < 0.5f) return;
            Vector3 tangent = Mathf.Abs(n.y) > 0.5f ? Vector3.right : Vector3.Cross(Vector3.up, n).normalized;
            Vector2 Uv(Vector3 p) => Mathf.Abs(n.y) > 0.5f ? new Vector2(p.x, p.z) : new Vector2(Vector3.Dot(p, tangent), p.y);
            Quad(mat, a, b, c, d, n, n, Uv(a), Uv(b), Uv(c), Uv(d));
        }

        /// <summary>
        /// A quad, clockwise seen from the front, with its own UVs; <paramref name="n0"/> is the normal of
        /// a and b, <paramref name="n1"/> of c and d, so a run of quads can be shaded smooth along a curve.
        /// </summary>
        public void Quad(Material mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n0, Vector3 n1, Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD)
        {
            var tris = Submesh(mat);
            int i = vertices.Count;
            Vertex(a, n0, uvA);
            Vertex(b, n0, uvB);
            Vertex(c, n1, uvC);
            Vertex(d, n1, uvD);
            tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
        }

        /// <summary>A flat triangle turned to face <paramref name="facing"/>, whatever order its points come in. UVs: planar, in metres.</summary>
        public void Triangle(Material mat, Vector3 a, Vector3 b, Vector3 c, Vector3 facing)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-10f) return;
            if (Vector3.Dot(n, facing) < 0f) (b, c) = (c, b);
            var tris = Submesh(mat);
            foreach (Vector3 p in new[] { a, b, c })
            {
                Vertex(p, facing, new Vector2(p.x + p.y, p.z + p.y));
                tris.Add(vertices.Count - 1);
            }
        }

        /// <summary>Ready-made vertices with a list of triangles per submesh; <paramref name="submeshMaterials"/>[i] is that of <paramref name="indices"/>[i].</summary>
        public void Triangles(IReadOnlyList<Vector3> points, IReadOnlyList<Vector3> pointNormals, IReadOnlyList<Vector2> pointUvs, IReadOnlyList<Material> submeshMaterials, int[][] indices)
        {
            int start = vertices.Count;
            for (int i = 0; i < points.Count; i++) Vertex(points[i], pointNormals[i], pointUvs[i]);
            for (int s = 0; s < indices.Length; s++)
            {
                var tris = Submesh(submeshMaterials[s]);
                foreach (int index in indices[s]) tris.Add(start + index);
            }
        }

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = triangles.Count;
            for (int s = 0; s < triangles.Count; s++) mesh.SetTriangles(triangles[s], s);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }
    }
}
