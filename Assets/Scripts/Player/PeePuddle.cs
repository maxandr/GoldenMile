using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.Player
{
    /// <summary>
    /// A puddle left by <see cref="PlayerPee"/>: a flat soft-edged disc on the ground that grows while it is
    /// fed and dries away after a while. Local to each client (every client works out the same stream from
    /// the replicated pose), not networked. At most <see cref="MaxPuddles"/> exist; the oldest dries at once.
    /// </summary>
    public class PeePuddle : MonoBehaviour
    {
        const int MaxPuddles = 12;
        const float MaxRadius = 0.35f;
        const float DryAfter = 35f, DryTime = 6f;

        static readonly List<PeePuddle> All = new();

        Material material;
        Color color;
        float volume, age;

        /// <summary>A new puddle at <paramref name="point"/> on a surface facing <paramref name="normal"/>.</summary>
        public static PeePuddle Create(Vector3 point, Vector3 normal, Material template, Color color)
        {
            if (All.Count >= MaxPuddles && All[0] != null) Destroy(All[0].gameObject);

            var go = new GameObject("PeePuddle");
            // The quad faces -Z: point -Z along the normal, a few millimetres off the surface.
            go.transform.SetPositionAndRotation(point + normal * 0.006f,
                Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
            go.transform.localScale = Vector3.zero;
            go.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            var puddle = go.AddComponent<PeePuddle>();
            puddle.material = new Material(template);
            puddle.color = color;
            puddle.material.SetColor("_BaseColor", color);
            renderer.sharedMaterial = puddle.material;
            All.Add(puddle);
            return puddle;
        }

        /// <summary>The stream poured <paramref name="amount"/> more into it (any unit; the size follows its root).</summary>
        public void Feed(float amount)
        {
            volume += amount;
            age = 0f;
        }

        float Radius => Mathf.Min(MaxRadius, 0.08f + Mathf.Sqrt(volume) * 0.14f);

        void Update()
        {
            age += Time.deltaTime;
            float d = Radius * 2f;
            transform.localScale = Vector3.Lerp(transform.localScale, new Vector3(d, d, 1f), 1f - Mathf.Exp(-6f * Time.deltaTime));
            if (age > DryAfter)
            {
                float k = 1f - (age - DryAfter) / DryTime;
                if (k <= 0f) { Destroy(gameObject); return; }
                material.SetColor("_BaseColor", new Color(color.r, color.g, color.b, color.a * k));
            }
        }

        void OnDestroy()
        {
            All.Remove(this);
            if (material != null) Destroy(material);
        }
    }
}
