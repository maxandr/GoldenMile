using System.Collections.Generic;
using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// Street lamps and door lanterns: their glass (the M_LampGlow faces of the model) becomes the
    /// see-through <see cref="LampGlass"/> material, and the point light goes to the middle of the
    /// glass. The Blender LIGHT_* empties sit off-centre, right at a pane, where a point light's 1/d²
    /// falloff made a tiny blinding spot that Bloom made shimmer as the camera moved; from the middle
    /// the light only reaches the panes' inner sides, which face away from the viewer.
    /// </summary>
    static class LampLightPlacement
    {
        const string GlowMaterial = "M_LampGlow";
        /// <summary>Glass vertices further than this from the empty belong to some other lamp.</summary>
        const float SearchRadius = 0.7f;

        /// <summary>
        /// Where the light at <paramref name="light"/> (world) should be, given the renderers that may
        /// hold its glass: the middle of the glass; <paramref name="light"/> itself when none is near it.
        /// </summary>
        public static Vector3 Place(Vector3 light, IEnumerable<MeshRenderer> renderers) =>
            GlowBounds(light, renderers, out Bounds glass) ? glass.center : light;

        /// <summary>Gives the renderers' M_LampGlow slots the glass material instead.</summary>
        public static void UseGlass(IEnumerable<MeshRenderer> renderers, Material glass)
        {
            if (glass == null) return;
            foreach (MeshRenderer renderer in renderers)
            {
                Material[] materials = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < materials.Length; i++)
                    if (materials[i] != null && materials[i].name == GlowMaterial) { materials[i] = glass; changed = true; }
                if (changed) renderer.sharedMaterials = materials;
            }
        }

        /// <summary>The same swap on a material list (wall kit sections keep theirs in an array).</summary>
        public static Material[] WithGlass(Material[] materials, Material glass)
        {
            if (glass == null) return materials;
            var result = (Material[])materials.Clone();
            for (int i = 0; i < result.Length; i++)
                if (result[i] != null && result[i].name == GlowMaterial) result[i] = glass;
            return result;
        }

        /// <summary>World bounds of the glow-material vertices within <see cref="SearchRadius"/> of the point.</summary>
        static bool GlowBounds(Vector3 point, IEnumerable<MeshRenderer> renderers, out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            foreach (MeshRenderer renderer in renderers)
            {
                if (renderer == null || !renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                Mesh mesh = filter.sharedMesh;
                if (!mesh.isReadable) continue;
                // Every vertex, no Renderer.bounds shortcut: the wall kit is read from the model asset, never in a scene.
                Matrix4x4 toWorld = renderer.transform.localToWorldMatrix;
                Material[] materials = renderer.sharedMaterials;
                mesh.GetVertices(vertices);
                for (int s = 0; s < mesh.subMeshCount && s < materials.Length; s++)
                {
                    if (materials[s] == null || materials[s].name != GlowMaterial) continue;
                    mesh.GetIndices(indices, s);
                    foreach (int i in indices)
                    {
                        Vector3 v = toWorld.MultiplyPoint3x4(vertices[i]);
                        if ((v - point).sqrMagnitude > SearchRadius * SearchRadius) continue;
                        if (found) bounds.Encapsulate(v);
                        else { bounds = new Bounds(v, Vector3.zero); found = true; }
                    }
                }
            }
            return found;
        }
    }
}
