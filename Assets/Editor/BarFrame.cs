using UnityEngine;

namespace GoldenMile.EditorTools
{
    /// <summary>
    /// A renderer's box in a bar's own axes. Bars of a generated town stand at any angle, where a
    /// renderer's world bounds are larger than the thing and say nothing about which way it lies.
    /// </summary>
    static class BarFrame
    {
        public static Bounds Bounds(Renderer renderer, Transform frame)
        {
            Bounds local = renderer.localBounds;
            Matrix4x4 toFrame = frame.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            var result = new Bounds(toFrame.MultiplyPoint3x4(local.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                result.Encapsulate(toFrame.MultiplyPoint3x4(local.center + new Vector3(
                    (i & 1) == 0 ? -local.extents.x : local.extents.x,
                    (i & 2) == 0 ? -local.extents.y : local.extents.y,
                    (i & 4) == 0 ? -local.extents.z : local.extents.z)));
            }
            return result;
        }
    }
}
