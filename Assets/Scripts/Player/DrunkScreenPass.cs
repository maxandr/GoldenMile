using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace GoldenMile.Player
{
    /// <summary>
    /// Full-screen URP pass of the drunk view (shader Resources/DrunkScreen): the image swims and,
    /// very drunk, splits in two. The shader zooms in just enough never to sample outside the frame,
    /// so the edges stay clean (URP's Lens Distortion stretched them). Runs before post-processing,
    /// so bloom, blur etc. apply to the result. <see cref="DrunkVision"/> enqueues it on each game
    /// camera from code, so no renderer asset needs a renderer feature.
    /// </summary>
    public class DrunkScreenPass : ScriptableRenderPass
    {
        static readonly int WarpId = Shader.PropertyToID("_Warp");
        static readonly int TimeId = Shader.PropertyToID("_DrunkTime");
        static readonly int OffsetId = Shader.PropertyToID("_DoubleOffset");
        static readonly int AmountId = Shader.PropertyToID("_DoubleAmount");

        readonly Material material;

        public DrunkScreenPass(Material material)
        {
            this.material = material;
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            requiresIntermediateTexture = true;
        }

        /// <param name="warp">Largest swim displacement, in UV.</param>
        /// <param name="time">Animation time.</param>
        /// <param name="doubleOffset">Shift of each double-vision copy from the centre, in UV.</param>
        /// <param name="doubleAmount">0 = one image, 1 = only the two copies.</param>
        public void Set(float warp, float time, Vector2 doubleOffset, float doubleAmount)
        {
            material.SetFloat(WarpId, warp);
            material.SetFloat(TimeId, time);
            material.SetVector(OffsetId, doubleOffset);
            material.SetFloat(AmountId, doubleAmount);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resources = frameData.Get<UniversalResourceData>();
            if (resources.isActiveTargetBackBuffer) return;

            TextureHandle source = resources.activeColorTexture;
            var desc = renderGraph.GetTextureDesc(source);
            desc.name = "DrunkScreen";
            desc.clearBuffer = false;
            TextureHandle destination = renderGraph.CreateTexture(desc);

            renderGraph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(source, destination, material, 0),
                "Drunk Screen");
            resources.cameraColor = destination;
        }
    }
}
