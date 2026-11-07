// Drunk view for DrunkVision / DrunkScreenPass: the image swims (slow sway plus a wave across the
// screen) and splits into two copies shifted by _DoubleOffset.
// Never samples outside the frame: the image is zoomed in by exactly as much as the warp and the
// double-vision shift can move it, so the edges are never stretched or clamped.
// In Resources so the player build includes it (it is loaded by name, not referenced by a scene).
Shader "Hidden/GoldenMile/DrunkScreen"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "DrunkScreen"

            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            #pragma vertex Vert
            #pragma fragment Frag

            float _Warp;          // largest warp displacement, UV
            float _DrunkTime;     // animation time, s (scaled by how drunk)
            float2 _DoubleOffset; // shift of each double-vision copy, UV
            float _DoubleAmount;  // 0 = one image, 1 = only the two copies

            half4 Sample(float2 uv) { return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv); }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float t = _DrunkTime;

                // Each term is bounded, so the displacement per axis is at most _Warp.
                float2 sway = float2(sin(t * 0.53), sin(t * 0.71 + 1.0)) * 0.6;
                float2 wave = float2(sin(uv.y * 5.0 + t * 1.3), sin(uv.x * 4.0 + t * 1.1)) * 0.4;
                float2 warped = uv + _Warp * (sway + wave);

                // Zoom so that |warped - 0.5| <= 0.5 + _Warp maps inside 0.5 - shift.
                float shift = max(abs(_DoubleOffset.x), abs(_DoubleOffset.y));
                float zoom = (0.5 - shift) / (0.5 + _Warp);
                // Slow "breathing": only ever zooms further in, which stays inside the frame.
                zoom *= 1.0 - 0.6 * _Warp * (1.0 + sin(t * 0.9));
                float2 p = 0.5 + (warped - 0.5) * zoom;

                half4 centre = Sample(p);
                if (_DoubleAmount <= 0.0) return centre;
                half4 copies = (Sample(p - _DoubleOffset) + Sample(p + _DoubleOffset)) * 0.5h;
                return lerp(centre, copies, (half)_DoubleAmount);
            }
            ENDHLSL
        }
    }
}
