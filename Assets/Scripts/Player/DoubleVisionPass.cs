using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace GoldenMile.Player
{
    /// <summary>
    /// Full-screen URP pass that draws the frame as two shifted copies (shader
    /// Resources/DrunkDoubleVision). Runs before post-processing, so bloom, lens distortion etc.
    /// apply to both copies. <see cref="DrunkVision"/> enqueues it on each game camera from code,
    /// so no renderer asset needs a renderer feature.
    /// </summary>
    public class DoubleVisionPass : ScriptableRenderPass
    {
        static readonly int OffsetId = Shader.PropertyToID("_DoubleOffset");
        static readonly int AmountId = Shader.PropertyToID("_DoubleAmount");

        readonly Material material;

        public DoubleVisionPass(Material material)
        {
            this.material = material;
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            requiresIntermediateTexture = true;
        }

        /// <param name="offset">Shift of each copy from the centre, in UV.</param>
        /// <param name="amount">0 = untouched image, 1 = only the two copies.</param>
        public void Set(Vector2 offset, float amount)
        {
            material.SetVector(OffsetId, offset);
            material.SetFloat(AmountId, amount);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;

            TextureHandle source = resources.activeColorTexture;
            var desc = renderGraph.GetTextureDesc(source);
            desc.name = "DrunkDoubleVision";
            desc.clearBuffer = false;
            TextureHandle destination = renderGraph.CreateTexture(desc);

            renderGraph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, destination, material, 0),
                "Drunk Double Vision");
            resources.cameraColor = destination;
        }
    }
}
