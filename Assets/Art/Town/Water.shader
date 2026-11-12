// The island bar's pond: translucent water with ripples that scroll as procedural noise (no textures),
// a fresnel blend from the depth colour to a lighter sky tint, glints of the main light and of the lanterns,
// faint foam on the wave crests and fog. Flat mesh, so no vertex waves. World-space ripples: tiling is seamless.
Shader "GoldenMile/Water"
{
    Properties
    {
        _DeepColor("Deep colour", Color) = (0.02, 0.12, 0.17, 1)
        _ShallowColor("Shallow colour", Color) = (0.06, 0.32, 0.36, 1)
        _SkyColor("Sky tint", Color) = (0.45, 0.62, 0.78, 1)
        _Opacity("Opacity facing down", Range(0, 1)) = 0.72
        _RippleScale("Ripple scale", Float) = 0.55
        _RippleSpeed("Ripple speed", Float) = 0.6
        _NormalStrength("Ripple steepness", Float) = 0.22
        _Gloss("Glint tightness", Float) = 110
        _GlintStrength("Glint strength", Float) = 1.2
        _FoamStrength("Crest foam", Range(0, 1)) = 0.18
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Water"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _DeepColor;
                half4 _ShallowColor;
                half4 _SkyColor;
                half _Opacity;
                float _RippleScale;
                float _RippleSpeed;
                float _NormalStrength;
                float _Gloss;
                half _GlintStrength;
                half _FoamStrength;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half fogFactor : TEXCOORD1;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            // Ripple height at a point of the surface: three scrolling octaves of noise and a slow swell.
            float Height(float2 p, float t)
            {
                float2 q = p * _RippleScale;
                float h = Noise(q + float2(t * 0.6, t * 0.3));
                h += 0.5 * Noise(q * 2.1 + float2(-t * 0.5, t * 0.7) + 17.0);
                h += 0.25 * Noise(q * 4.3 + float2(t * 0.9, -t * 0.4) + 31.0);
                h += 0.35 * sin(dot(p, float2(0.8, 0.6)) * 0.9 + t * 1.4);
                return h;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float t = _Time.y * _RippleSpeed;
                float2 p = i.positionWS.xz;
                const float e = 0.06;
                float h = Height(p, t);
                float hx = Height(p + float2(e, 0), t);
                float hz = Height(p + float2(0, e), t);
                float3 n = normalize(float3(-(hx - h) / e * _NormalStrength, 1.0, -(hz - h) / e * _NormalStrength));

                float3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                float facing = saturate(dot(n, viewDir));
                float fresnel = 0.04 + 0.96 * pow(1.0 - facing, 4.0);

                // Colour: deep when looked at straight down, shallower at a slant, sky tint at grazing angles.
                half3 body = lerp(_DeepColor.rgb, _ShallowColor.rgb, saturate(1.0 - facing) * 0.8 + saturate(h - 0.9) * 0.3);

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.normalWS = n;
                inputData.viewDirectionWS = viewDir;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);

                Light mainLight = GetMainLight();
                half3 lit = SampleSH(n) + mainLight.color * saturate(dot(n, mainLight.direction)) * 0.5;
                half3 glint = 0;
                half3 hv = SafeNormalize(mainLight.direction + viewDir);
                glint += mainLight.color * pow(saturate(dot(n, hv)), _Gloss);

                #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(lightCount)
                    Light light = GetAdditionalLight(lightIndex, i.positionWS);
                    half3 lc = light.color * light.distanceAttenuation;
                    lit += lc * saturate(dot(n, light.direction)) * 0.35;
                    half3 lh = SafeNormalize(light.direction + viewDir);
                    glint += lc * pow(saturate(dot(n, lh)), _Gloss * 0.5);
                LIGHT_LOOP_END
                #endif

                half3 col = body * (0.55 + lit);
                col = lerp(col, _SkyColor.rgb * (0.35 + saturate(lit)), fresnel);
                col += glint * _GlintStrength;
                col += smoothstep(1.35, 1.9, h) * _FoamStrength * (0.5 + saturate(lit));

                half alpha = saturate(lerp(_Opacity, 1.0, fresnel) + dot(glint, half3(0.33, 0.33, 0.33)));
                col = MixFog(col, i.fogFactor);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
