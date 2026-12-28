// Dirt on the inside of the abandoned garage (Cleanup/AbandonedGarage). Layered on the building's own materials.
// It multiplies what is already on screen, so light, shadows and wall paint stay as they are, only dirtier.
// _GrimeTex is a box over the room: how dirty each spot still is. It is read a little in FRONT of the surface, so the
// two sides of a thin wall are separate and the outside of the building stays clean. r = dirt, g = how wet it still is
// after washing (darker). Read with a smooth (cubic) filter, so the grid's cells don't show.
Shader "CarExpert/Grime"
{
    Properties
    {
        _GrimeTex ("Dirt (r), wetness (g)", 3D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-125" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Grime"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE3D(_GrimeTex); SAMPLER(sampler_GrimeTex);
            float4 _GrimeMin;    // world corner of the box
            float4 _GrimeSize;   // its size (m), w = how far in front of the surface it is read
            float4 _GrimeCells;  // number of cells along each side
            float _GrimeStrength;

            // cubic B-spline in 8 filtered samples
            float2 GrimeAt (float3 q)
            {
                float3 c = q * _GrimeCells.xyz - 0.5, i = floor(c), f = c - i;
                float3 g = 1.0 - f;
                float3 w0 = g * g * g / 6.0, w1 = (4.0 - 3.0 * f * f * (2.0 - f)) / 6.0;
                float3 w3 = f * f * f / 6.0, w2 = 1.0 - w0 - w1 - w3;
                float3 s0 = w0 + w1, s1 = w2 + w3;
                float3 a = (i - 0.5 + w1 / s0) / _GrimeCells.xyz, b = (i + 1.5 + w3 / s1) / _GrimeCells.xyz;
                #define GRIME(x, y, z) SAMPLE_TEXTURE3D_LOD(_GrimeTex, sampler_GrimeTex, float3(x, y, z), 0).rg
                return s0.z * (s0.y * (s0.x * GRIME(a.x, a.y, a.z) + s1.x * GRIME(b.x, a.y, a.z))
                             + s1.y * (s0.x * GRIME(a.x, b.y, a.z) + s1.x * GRIME(b.x, b.y, a.z)))
                     + s1.z * (s0.y * (s0.x * GRIME(a.x, a.y, b.z) + s1.x * GRIME(b.x, a.y, b.z))
                             + s1.y * (s0.x * GRIME(a.x, b.y, b.z) + s1.x * GRIME(b.x, b.y, b.z)));
            }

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
            float Fbm (float2 p)
            {
                float v = 0.0, a = 0.5;
                for (int k = 0; k < 4; k++) { v += a * Noise2(p); p = p * 2.03 + 17.1; a *= 0.5; }
                return v / 0.9375;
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
                float3 n = normalize(i.normalWS), p = i.positionWS;
                float3 q = (p + n * _GrimeSize.w - _GrimeMin.xyz) / _GrimeSize.xyz;
                clip(min(min(q.x, min(q.y, q.z)), 1.0 - max(q.x, max(q.y, q.z))));

                float2 cell = GrimeAt(q);
                float d = cell.r;
                float up = p.y - _GrimeMin.y;                   // metres above the floor

                float3 dirt;
                float2 m;
                if (n.y > 0.6)
                {
                    // floor: a film of dried mud with worn patches, dark oil stains, grit
                    m = p.xz;
                    float film = lerp(0.45, 1.0, smoothstep(0.25, 0.7, Fbm(m * 0.9 + 3.7)));
                    float oil = smoothstep(0.60, 0.70, Fbm(m * 1.15 + 41.3)) * 0.85;
                    float grit = smoothstep(0.62, 0.8, Noise2(m * 38.0)) * 0.35;
                    dirt = lerp(1.0, float3(0.66, 0.53, 0.36), film);
                    dirt *= lerp(1.0, float3(0.26, 0.23, 0.20), oil);
                    dirt *= 1.0 - grit * film;
                }
                else if (n.y < -0.6)
                {
                    // ceiling: dust and brown water rings
                    m = p.xz;
                    float f = Fbm(m * 0.8 + 9.1);
                    float ring = smoothstep(0.05, 0.0, abs(f - 0.6)) * 0.4 + smoothstep(0.58, 0.64, f) * 0.25;
                    dirt = lerp(1.0, float3(0.74, 0.67, 0.55), 0.7);
                    dirt *= lerp(1.0, float3(0.60, 0.44, 0.26), ring);
                }
                else
                {
                    // wall: yellowed film, streaks running down from the top, damp and mould along the floor
                    m = float2(dot(p.xz, normalize(float2(-n.z, n.x))), p.y);
                    float film = lerp(0.35, 1.0, smoothstep(0.25, 0.75, Fbm(m * 0.8 + 5.3)));
                    float run = smoothstep(0.57, 0.80, Fbm(float2(m.x * 3.1 + Fbm(m * 1.7) * 0.5, m.y * 0.45 + 2.0)));
                    run *= smoothstep(0.1, 1.9, up + Noise2(float2(m.x * 5.0, 1.0)) * 0.9);
                    float damp = 1.0 - smoothstep(0.05, 0.75, up + (Fbm(m * 2.2) - 0.5) * 0.9);
                    float mould = smoothstep(0.56, 0.68, Fbm(m * 3.4 + 23.0)) * (1.0 - smoothstep(0.3, 1.3, up));
                    dirt = lerp(1.0, float3(0.72, 0.61, 0.43), film);
                    dirt *= lerp(1.0, float3(0.50, 0.40, 0.27), run * 0.6);
                    dirt *= lerp(1.0, float3(0.48, 0.39, 0.27), damp * 0.85);
                    dirt *= lerp(1.0, float3(0.30, 0.34, 0.24), mould * 0.8);
                }
                dirt *= lerp(0.88, 1.06, Fbm(m * 9.0));

                // the edge of a washed patch fades out softly and wanders a little
                float edge = (Fbm(m * 4.0 + 60.0) - 0.5) * 1.6 * d * (1.0 - d);
                float k = smoothstep(0.05, 0.9, d + edge) * _GrimeStrength;
                float3 c = lerp(1.0, dirt, k);

                c *= lerp(1.0, 0.8, smoothstep(0.0, 1.0, cell.g));
                return half4(c, 1.0);
            }
            ENDHLSL
        }
    }
}
