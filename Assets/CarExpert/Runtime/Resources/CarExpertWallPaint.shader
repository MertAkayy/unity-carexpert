// Roller-painted paint on a wall (PaintableWall). Layered on the wall via RendererOverlays, so the wall's own material
// is untouched. One overlay per painted flat face: only pixels lying in that face's plane (_WallPaintN) are drawn.
// _WallPaintTex covers the face: rgb = paint colour (linear, premultiplied), a = coverage;
// _WallWetTex = how wet (fresh) the paint is: fresh paint is glossy.
// Premultiplied alpha: unpainted wall is fully transparent.
// Thick paint: the soft coverage ramp is cut with noise into blobby, uneven edges; the surface has a stippled roller
// texture and a raised rim along the edge (bump from screen-space derivatives), glossy while wet.
Shader "CarExpert/WallPaint"
{
    Properties
    {
        _WallPaintTex ("Paint (rgb colour, a coverage)", 2D) = "clear" {}
        _WallWetTex ("Wetness", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-130" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "WallPaint"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_WallPaintTex); SAMPLER(sampler_WallPaintTex);
            TEXTURE2D(_WallWetTex); SAMPLER(sampler_WallWetTex);
            float4 _WallPaintU;   // world pos -> 0..1 across the face: dot(p, xyz) + w
            float4 _WallPaintV;   // world pos -> 0..1 up the face
            float4 _WallPaintN;   // the face's plane in the world: xyz = normal, dot(p, xyz) + w = metres from it
            float4 _WallPaintSize; // xy = the face's size in metres (uv -> metres)

            float Hash21 (float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }
            float Noise2 (float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x), lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x), f.y);
            }

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS   = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                // only this face: in its plane, facing the same way, inside its texture. Everything is worked out
                // for every pixel and masked at the end (no early return): the bump below needs screen derivatives.
                float onFace = step(abs(dot(i.positionWS, _WallPaintN.xyz) + _WallPaintN.w), 0.025)
                             * step(0.3, dot(normalize(i.normalWS), _WallPaintN.xyz));
                float2 uv = float2(dot(i.positionWS, _WallPaintU.xyz) + _WallPaintU.w, dot(i.positionWS, _WallPaintV.xyz) + _WallPaintV.w);
                onFace *= step(-0.001, min(uv.x, uv.y)) * step(max(uv.x, uv.y), 1.001);

                half4 p = SAMPLE_TEXTURE2D(_WallPaintTex, sampler_WallPaintTex, uv);
                float cover = p.a * onFace;
                float wet = SAMPLE_TEXTURE2D(_WallWetTex, sampler_WallWetTex, uv).r;
                float2 m = uv * _WallPaintSize.xy;                          // metres on the face

                // blobby, uneven edge: the coverage ramp is cut at a level that wanders with noise (lobes of a few cm)
                float edgeNoise = Noise2(m * 14.0) * 0.6 + Noise2(m * 38.0 + 7.3) * 0.3 + Noise2(m * 90.0 + 3.1) * 0.1;
                float t = lerp(0.18, 0.82, edgeNoise);
                float a = smoothstep(t - 0.035, t + 0.035, cover) * step(0.01, cover);
                float3 colour = p.rgb / max(cover, 1e-3);                // stored premultiplied (linear)

                // thick paint relief (metres): a raised rim along the edge, plus the roller's stipple on top.
                // The fine stipple fades out where a pixel is bigger than its bumps (far away), so it doesn't shimmer.
                float pix = max(fwidth(m.x), fwidth(m.y));
                float fine = saturate(1.5 - pix * 600.0);
                float stipple = (Noise2(m * 260.0) * 0.65 + Noise2(m * 560.0 + 11.7) * 0.35) * fine;
                float inside = saturate((cover - t) / 0.35);
                float rim = smoothstep(0.0, 0.15, inside) * (1.0 - smoothstep(0.15, 0.6, inside));
                float h = inside * 0.0005 + rim * 0.0004 + stipple * lerp(0.00022, 0.00035, wet);

                float3 n = normalize(i.normalWS);
                float3 dpdx = ddx(i.positionWS), dpdy = ddy(i.positionWS);
                float3 r1 = cross(dpdy, n), r2 = cross(n, dpdx);
                float det = dot(dpdx, r1);
                float dhx = ddx(h), dhy = ddy(h);
                float3 grad = (dhx * r1 + dhy * r2) / (abs(det) > 1e-12 ? det : 1.0);
                n = normalize(n - grad * 1.6 * step(1e-12, abs(det)));
                colour *= lerp(0.94, 1.03, stipple);                        // a little uneven, like real roller paint

                // wet paint is glossy; dry emulsion is satin-matt (same colour either way)
                float3 v3 = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light light = GetMainLight();
                float3 lit = colour * (light.color * saturate(dot(n, light.direction)) + SampleSH(n));
                float3 hv = normalize(light.direction + v3);
                float gloss = lerp(0.3, 0.88, wet);
                float specPow = exp2(10.0 * gloss + 1.0);
                lit += light.color * pow(saturate(dot(n, hv)), specPow) * lerp(0.04, 0.55, wet);
                float fresnel = pow(1.0 - saturate(dot(n, v3)), 5.0);
                lit += GlossyEnvironmentReflection(reflect(-v3, n), 1.0 - gloss, 1.0) * lerp(0.03, 0.35, fresnel) * wet;

                if (a <= 0.003) return 0;
                return half4(lit * a, a);
            }
            ENDHLSL
        }
    }
}
