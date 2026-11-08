// The bar TV's football match, drawn procedurally: pitch, players, ball, crowd, score bug, a GOAL banner.
// The clock, score and goal flash are globals set by GoldenMile.Gameplay.FootballBroadcast. Mesh UVs 0..1.
Shader "GoldenMile/FootballTv"
{
    Properties
    {
        _Brightness("Brightness", Float) = 1.25
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Picture"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Brightness;
            CBUFFER_END
            // x: seconds into the match; y: goals of the home side; z: of the away side;
            // w: the goal banner, 1 right after a goal down to 0.
            float4 _FootballState;

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }

            static const float Horizon = 0.72;
            static const float3 HomeShirt = float3(0.85, 0.08, 0.08), HomeShorts = float3(0.95, 0.95, 0.95);
            static const float3 AwayShirt = float3(0.12, 0.3, 0.9), AwayShorts = float3(0.05, 0.08, 0.3);

            float Hash(float n) { return frac(sin(n * 12.9898) * 43758.5453); }
            float Hash2(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Box(float2 p, float2 lo, float2 hi) { return step(lo.x, p.x) * step(p.x, hi.x) * step(lo.y, p.y) * step(p.y, hi.y); }

            // Segments of a display in a unit box, as bits: 1 top, 2 top right, 4 bottom right, 8 bottom,
            // 16 bottom left, 32 top left, 64 middle.
            float Segments(float2 p, int mask)
            {
                const float t = 0.14;
                float on = 0.0;
                if (mask & 1) on += Box(p, float2(0, 1 - t), float2(1, 1));
                if (mask & 2) on += Box(p, float2(1 - t, 0.5), float2(1, 1));
                if (mask & 4) on += Box(p, float2(1 - t, 0), float2(1, 0.5));
                if (mask & 8) on += Box(p, float2(0, 0), float2(1, t));
                if (mask & 16) on += Box(p, float2(0, 0), float2(t, 0.5));
                if (mask & 32) on += Box(p, float2(0, 0.5), float2(t, 1));
                if (mask & 64) on += Box(p, float2(0, 0.5 - t / 2), float2(1, 0.5 + t / 2));
                return saturate(on);
            }

            float Digit(float2 uv, float2 lo, float2 size, int d)
            {
                static const int Masks[10] = { 63, 6, 91, 79, 102, 109, 125, 7, 127, 111 };
                float2 p = (uv - lo) / size;
                if (p.x < 0 || p.x > 1 || p.y < 0 || p.y > 1) return 0;
                return Segments(p, Masks[clamp(d, 0, 9)]);
            }

            float Glyph(float2 uv, float2 lo, float2 size, int mask)
            {
                float2 p = (uv - lo) / size;
                if (p.x < 0 || p.x > 1 || p.y < 0 || p.y > 1) return 0;
                return Segments(p, mask);
            }

            // Screen position of a point of the pitch: x along the touchline (m), d from the near touchline (0) to the far one (1).
            float2 Project(float x, float d, float cam, out float scale)
            {
                scale = lerp(1.0, 0.55, d);
                return float2(0.5 + (x - cam) * scale / 46.0, 0.03 + d * (Horizon - 0.06));
            }

            float3 Pitch(float2 uv, float cam)
            {
                float d = saturate((uv.y - 0.03) / (Horizon - 0.06));
                float scale = lerp(1.0, 0.55, d);
                float x = cam + (uv.x - 0.5) * 46.0 / scale;
                float stripe = fmod(floor((x + 200.0) / 8.0), 2.0);
                float3 col = lerp(float3(0.13, 0.5, 0.14), float3(0.17, 0.6, 0.17), stripe);
                col *= lerp(0.85, 1.05, d);

                float w = 0.0035 / scale * 46.0; // a line's half width along the pitch
                float marking = 0.0;
                marking += step(abs(uv.y - 0.03), 0.004) + step(abs(uv.y - (Horizon - 0.03)), 0.003); // touchlines
                marking += step(abs(x), w); // halfway
                marking += step(abs(abs(x) - 52.0), w); // goal lines
                float boxLine = step(abs(abs(x) - 36.0), w) * step(0.2, d) * step(d, 0.8);
                boxLine += step(36.0, abs(x)) * step(abs(x), 52.0) * (step(abs(d - 0.2), 0.006) + step(abs(d - 0.8), 0.006));
                marking += boxLine;
                float dx = x / 9.0, dd = (d - 0.5) / 0.14; // the centre circle
                marking += step(abs(sqrt(dx * dx + dd * dd) - 1.0), 0.06);
                col = lerp(col, float3(0.92, 0.95, 0.9), saturate(marking) * step(0.0, d) * step(d, 1.0));
                return col;
            }

            float3 Stands(float2 uv, float cam, float excitement, float t)
            {
                float2 p = float2(uv.x * 110.0 + cam * 1.6, uv.y * 90.0);
                float2 cell = floor(p);
                float h = Hash2(cell);
                // People bounce when there is something to shout about.
                float jump = excitement * step(0.5, frac(t * 3.0 + h));
                float3 person = lerp(float3(0.2, 0.2, 0.32), float3(0.85, 0.75, 0.6), h);
                if (h > 0.8) person = HomeShirt; else if (h < 0.15) person = AwayShirt;
                float3 col = person * lerp(0.55, 1.0 + jump, Hash2(cell + 3.1));
                // Advertising boards along the far touchline.
                if (uv.y < Horizon + 0.035)
                {
                    float board = floor((uv.x * 46.0 + cam) / 9.0);
                    float c = Hash(board);
                    col = c > 0.66 ? float3(0.9, 0.75, 0.1) : c > 0.33 ? float3(0.85, 0.15, 0.1) : float3(0.1, 0.3, 0.7);
                    col += 0.5 * step(abs(frac((uv.x * 46.0 + cam) / 9.0) - 0.5), 0.3) * step(abs(uv.y - Horizon - 0.018), 0.005);
                }
                return col;
            }

            float3 Players(float2 uv, float3 col, float ballX, float cam, float t)
            {
                for (int i = 0; i < 16; i++)
                {
                    float a = Hash(i + 1.0), b = Hash(i + 21.0), c = Hash(i + 41.0);
                    bool home = i < 8;
                    // Spread over the pitch in a shape that follows the ball, each with his own drift.
                    float side = home ? -1.0 : 1.0;
                    float x = ballX * (0.55 + 0.4 * a) + side * (b - 0.25) * 34.0 + sin(t * (0.3 + a) + i) * 6.0;
                    float d = 0.1 + 0.8 * frac(b * 3.7 + 0.13 * i) + sin(t * (0.25 + c) + i * 1.7) * 0.07;
                    d = saturate(d);
                    float scale;
                    float2 s = Project(x, d, cam, scale);
                    float h = 0.075 * scale, w = 0.008 * scale;
                    float2 q = (uv - s) / float2(w, h); // q.y 0 at the feet, 1 at the head
                    if (abs(q.x) > 3.0 || q.y < -0.3 || q.y > 1.2) continue;

                    float ground = 1.0 - saturate(length(float2(q.x / 2.2, (q.y + 0.04) / 0.1)));
                    col = lerp(col, col * 0.45, ground);

                    // Running: the legs swing with the drift.
                    float swing = sin(t * (7.0 + 3.0 * a) + i * 2.0) * 0.45;
                    float legs = step(abs(q.x - swing * (0.32 - q.y) * 2.5), 0.32) * step(0.0, q.y) * step(q.y, 0.32)
                               + step(abs(q.x + swing * (0.32 - q.y) * 2.5), 0.32) * step(0.0, q.y) * step(q.y, 0.32);
                    col = lerp(col, float3(0.75, 0.55, 0.42), saturate(legs));
                    col = lerp(col, home ? HomeShorts : AwayShorts, step(abs(q.x), 0.85) * step(0.3, q.y) * step(q.y, 0.45));
                    col = lerp(col, home ? HomeShirt : AwayShirt, step(abs(q.x), 1.0) * step(0.43, q.y) * step(q.y, 0.82));
                    float head = 1.0 - step(0.75, length(float2(q.x, (q.y - 0.92) * h / w * 0.9)));
                    col = lerp(col, float3(0.8, 0.6, 0.45), head);
                }
                return col;
            }

            float3 ScoreBug(float2 uv, float3 col, int home, int away, float t)
            {
                float2 lo = float2(0.03, 0.86), hi = float2(0.40, 0.965);
                if (Box(uv, lo, hi) < 0.5) return col;
                col = float3(0.03, 0.04, 0.08);
                col = lerp(col, HomeShirt, Box(uv, float2(0.035, 0.875), float2(0.06, 0.95)));
                col = lerp(col, AwayShirt, Box(uv, float2(0.18, 0.875), float2(0.205, 0.95)));
                float2 size = float2(0.034, 0.066);
                float text = Digit(uv, float2(0.075, 0.879), size, home) + Digit(uv, float2(0.135, 0.879), size, away);
                text += Box(uv, float2(0.118, 0.905), float2(0.128, 0.918)); // the dash
                // The match clock, one screen minute for every real one, up to 90.
                int minutes = (int)(t / 6.667);
                int seconds = (int)fmod(t * 9.0, 60.0);
                float2 clockSize = float2(0.022, 0.05);
                text += Digit(uv, float2(0.222, 0.887), clockSize, minutes / 10 % 10);
                text += Digit(uv, float2(0.25, 0.887), clockSize, minutes % 10);
                text += Box(uv, float2(0.277, 0.915), float2(0.282, 0.925)) + Box(uv, float2(0.277, 0.897), float2(0.282, 0.907));
                text += Digit(uv, float2(0.289, 0.887), clockSize, seconds / 10);
                text += Digit(uv, float2(0.317, 0.887), clockSize, seconds % 10);
                return lerp(col, float3(0.95, 0.95, 0.9), saturate(text));
            }

            float3 GoalBanner(float2 uv, float3 col, float banner)
            {
                if (banner <= 0.0) return col;
                // Slides in from the left in the first moment.
                float slide = saturate((1.0 - banner) * 12.0);
                float2 p = float2(uv.x + (1.0 - slide), uv.y);
                if (Box(p, float2(0.0, 0.34), float2(1.0, 0.66)) < 0.5) return col;
                col = lerp(float3(0.95, 0.15, 0.05), float3(1.0, 0.7, 0.05), step(0.5, frac(banner * 20.0)));
                const int G = 61, O = 63, A = 119, L = 56;
                float2 size = float2(0.14, 0.24);
                float text = Glyph(p, float2(0.16, 0.38), size, G) + Glyph(p, float2(0.33, 0.38), size, O)
                           + Glyph(p, float2(0.5, 0.38), size, A) + Glyph(p, float2(0.67, 0.38), size, L);
                return lerp(col, float3(1, 1, 1), saturate(text));
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv;
                float t = _FootballState.x;
                float banner = saturate(_FootballState.w);

                float ballX = sin(t * 0.23) * 34.0 + sin(t * 0.61 + 1.0) * 12.0;
                float ballD = 0.5 + sin(t * 0.37) * 0.28 + sin(t * 0.83) * 0.12;
                float cam = clamp(ballX * 0.9, -30.0, 30.0);

                float3 col = uv.y > Horizon ? Stands(uv, cam, banner, t) : Pitch(uv, cam);
                if (uv.y <= Horizon) col = Players(uv, col, ballX, cam, t);

                // The ball, with its little hops and its shadow.
                float scale;
                float2 b = Project(ballX, ballD, cam, scale);
                float hop = abs(sin(t * 2.3)) * 0.018 * scale;
                float radius = 0.0075 * scale;
                float2 aspect = float2(1.7, 1.0);
                col = lerp(col, col * 0.5, 1.0 - step(radius * 1.1, length((uv - b) * aspect)));
                col = lerp(col, float3(1, 1, 1), 1.0 - step(radius, length((uv - b - float2(0, hop)) * aspect)));

                col = ScoreBug(uv, col, (int)_FootballState.y, (int)_FootballState.z, t);
                col = GoalBanner(uv, col, banner);

                // A touch of the screen's pixels and of its edge falling off.
                col *= 0.94 + 0.06 * sin(uv.y * 900.0);
                float2 e = abs(uv - 0.5) * 2.0;
                col *= 1.0 - 0.18 * pow(max(e.x, e.y), 6.0);
                return half4(col * _Brightness, 1.0);
            }
            ENDHLSL
        }
    }
}
