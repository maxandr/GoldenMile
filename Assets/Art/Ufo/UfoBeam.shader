// The flying saucer's tractor beam: additive light, no texture. Two shapes use it:
// the cone (UV.y 0 at the saucer .. 1 at the ground; brightest where it faces the eye, with rings
// of light running up it) and, with _Disc 1, the pool of light on the ground (UV 0..1 across).
// _Color and _Intensity are set per renderer by GoldenMile.Ufo.UfoVisuals.
Shader "GoldenMile/UfoBeam"
{
    Properties
    {
        _Color("Color", Color) = (0.3, 1, 0.45, 1)
        _Intensity("Intensity", Float) = 1
        _Rings("Rings", Float) = 7
        _RingSpeed("Ring speed", Float) = 0.8
        [Toggle] _Disc("Pool of light", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Beam"
            Blend One One
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Intensity;
                float _Rings;
                float _RingSpeed;
                float _Disc;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 normalWS : TEXCOORD1; float3 viewWS : TEXCOORD2; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.uv = v.uv;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(positionWS);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float light;
                if (_Disc > 0.5)
                {
                    float r = saturate(length(i.uv - 0.5) * 2.0);
                    light = pow(1.0 - r, 1.6) * 0.9;
                }
                else
                {
                    // Soft at the silhouette, so the cone reads as a volume of light, not a shell.
                    float facing = abs(dot(normalize(i.normalWS), normalize(i.viewWS)));
                    float along = i.uv.y;
                    float rings = 0.78 + 0.22 * sin((along * _Rings + _Time.y * _RingSpeed) * 6.2832);
                    float ends = smoothstep(0.0, 0.05, along) * (1.0 - 0.55 * along);
                    light = pow(facing, 1.4) * rings * ends * 0.5;
                }
                return half4(_Color.rgb * (_Intensity * light), 1.0);
            }
            ENDHLSL
        }
    }
}
