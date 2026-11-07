// Double vision for DrunkVision / DoubleVisionPass: the frame mixed with two copies of itself
// shifted apart by _DoubleOffset (UV). _DoubleAmount 0 = untouched image, 1 = only the two copies.
// In Resources so the player build includes it (it is loaded by name, not referenced by a scene).
Shader "Hidden/GoldenMile/DrunkDoubleVision"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "DoubleVision"

            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            #pragma vertex Vert
            #pragma fragment Frag

            float2 _DoubleOffset;
            float _DoubleAmount;

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half4 centre = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);
                half4 left   = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - _DoubleOffset);
                half4 right  = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + _DoubleOffset);
                return lerp(centre, (left + right) * 0.5h, (half)_DoubleAmount);
            }
            ENDHLSL
        }
    }
}
