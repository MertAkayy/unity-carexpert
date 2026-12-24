// Dents in a body panel (see CarDents). Drawn over everything else on the panel (paint, rust, vinyl, dirt): it works out
// how the light would change if the surface were pushed in here, and darkens / brightens what is already there.
// The panel's mesh and material are never changed.
Shader "CarExpert/Dent"
{
    Properties { }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-95" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Dent"
            Tags { "LightMode" = "UniversalForward" }
            Blend One SrcAlpha, Zero One   // what's there * alpha (above 1 = brighter) + extra shine
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            #define MAX_DENTS 8

            float4 _DentPos[MAX_DENTS];   // xyz centre (object space), w radius (object units)
            float4 _DentDir[MAX_DENTS];   // xyz outward direction (object space), w how deep now (0..1, can swing below 0)
            float4 _DentFx[MAX_DENTS];    // x flash after a pop (1..0), y shape seed, z length / width, w direction (radians)
            float  _DentCount;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                float3 normalOS   : TEXCOORD3;
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS   = TransformObjectToWorldNormal(v.normalOS);
                o.positionOS = v.positionOS.xyz;
                o.normalOS   = v.normalOS;
                return o;
            }

            float Hash (float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Noise (float2 p)
            {
                float2 i = floor(p), f = p - i;
                f = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);   // smooth slopes, so the metal shows no grid
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + 1.0), f.x), f.y) - 0.5;
            }

            // Depth of the dent at a point of the panel: 0 = untouched, about 1 = deepest. It fades to exactly 0 at the
            // outline and never goes below, so the metal around it stays flat. Every seed gives another shape: a main hollow
            // whose deepest point is off to one side, one or two smaller hits run into it, sometimes a fold along the bottom.
            float DentDepth (float2 q, float seed)
            {
                float2 k = float2(seed * 91.7, seed * 57.3);
                float2 p = q + float2(Noise(q * 0.95 + k), Noise(q * 0.95 + k.yx + 7.7)) * 0.75
                             + float2(Noise(q * 2.2 + k + 3.1), Noise(q * 2.2 - k)) * 0.09;
                float r1 = Hash(k), r2 = Hash(k + 1.3), r3 = Hash(k + 2.7), r4 = Hash(k + 4.1), r5 = Hash(k + 5.9), r6 = Hash(k + 7.2);

                float bowl = pow(saturate(1.0 - dot(p, p)), lerp(1.8, 2.8, r1));
                float2 lean; sincos(r2 * 6.2832, lean.y, lean.x);
                bowl *= 1.0 + 0.75 * dot(p, lean);

                float2 c1, c2;
                sincos(r3 * 6.2832, c1.y, c1.x); sincos((r3 + 0.3 + r4 * 0.4) * 6.2832, c2.y, c2.x);
                float2 d1 = (p - c1 * lerp(0.45, 0.75, r5)) / lerp(0.5, 0.75, r4);
                float2 d2 = (p - c2 * lerp(0.4, 0.8, r6)) / lerp(0.4, 0.65, r2);
                float hit1 = pow(saturate(1.0 - dot(d1, d1)), 2.0) * lerp(0.2, 0.6, r6);
                float hit2 = pow(saturate(1.0 - dot(d2, d2)), 2.0) * lerp(0.0, 0.4, r1);
                float depth = 1.0 - (1.0 - bowl * 0.85) * (1.0 - hit1) * (1.0 - hit2);

                float across = dot(p, float2(-lean.y, lean.x)) + Noise(q * 0.9 - k) * 0.5;
                float fold = saturate(1.0 - sqrt(across * across + 0.012) * 1.7);
                return depth + fold * bowl * 0.4 * smoothstep(0.35, 0.8, r5);
            }

            float3 Diffuse (float3 n, Light light)
            {
                return light.color * light.shadowAttenuation * saturate(dot(n, light.direction)) + SampleSH(n);
            }

            float3 Shine (float3 n, float3 v, Light light)
            {
                float3 h = normalize(light.direction + v);
                float3 sun = light.color * light.shadowAttenuation * pow(saturate(dot(n, h)), 90.0) * 0.7;
                float fresnel = 0.05 + 0.5 * pow(1.0 - saturate(dot(n, v)), 5.0);
                return sun + GlossyEnvironmentReflection(reflect(-v, n), 0.25, 1.0) * fresnel;
            }

            half4 frag (Varyings i) : SV_Target
            {
                float3 nOS = normalize(i.normalOS);
                float3 bend = 0;     // how much the surface leans, object space
                float hollow = 0.0;  // light that doesn't reach the bottom
                float flash = 0.0;
                bool any = false;

                int count = (int)_DentCount;
                for (int d = 0; d < MAX_DENTS; d++)
                {
                    if (d >= count) break;
                    float3 dir = _DentDir[d].xyz;
                    float radius = _DentPos[d].w, deep = _DentDir[d].w;
                    float3 off = i.positionOS - _DentPos[d].xyz;
                    float along = dot(off, dir);
                    if (abs(along) > radius * 1.2 || dot(nOS, dir) < 0.3) continue;     // the inside of the panel, another face
                    float3 flatOff = off - dir * along;
                    float seed = _DentFx[d].y;

                    // two directions in the panel (CarDents.Axes does the same); the dent is longer along the first
                    float3 a = normalize(cross(dir, abs(dir.y) < 0.8 ? float3(0, 1, 0) : float3(1, 0, 0)));
                    float3 b = cross(dir, a);
                    float s, c; sincos(_DentFx[d].w, s, c);
                    float3 u = a * c + b * s, w = b * c - a * s;
                    float stretch = sqrt(max(_DentFx[d].z, 1.0));
                    float2 size = float2(stretch, 1.0 / stretch);            // half length and half width, in radii
                    float2 q = float2(dot(flatOff, u), dot(flatOff, w)) / (radius * size);
                    float r = length(q);
                    if (r > 1.8) continue;
                    any = true;

                    const float e = 0.04;
                    float depth = DentDepth(q, seed);
                    float2 slope = float2(DentDepth(q + float2(e, 0), seed) - DentDepth(q - float2(e, 0), seed),
                                          DentDepth(q + float2(0, e), seed) - DentDepth(q - float2(0, e), seed)) / (2.0 * e);
                    // the sides lean towards the deepest point; outside the outline the slope is 0
                    bend += (u * slope.x / size.x + w * slope.y / size.y) * 0.34 * deep;
                    hollow += depth * 0.2 * max(deep, 0.0);

                    // a ring of light runs outward when the metal pops back
                    float ring = 1.0 - _DentFx[d].x;
                    flash += _DentFx[d].x * exp(-pow((r + Noise(q * 1.5 + seed * 91.7) * 0.6 - ring * 1.4) * 6.0, 2.0)) * (1.0 - smoothstep(1.3, 1.7, r));
                }
                if (!any) return half4(0, 0, 0, 1);

                float3 n = normalize(i.normalWS);
                float3 bent = normalize(n + TransformObjectToWorldNormal(bend, false) * 1.0);
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));

                float3 grey = float3(0.2126, 0.7152, 0.0722);
                float before = dot(Diffuse(n, light), grey) + 0.02;
                float after = dot(Diffuse(bent, light), grey) + 0.02;
                float change = after / before;
                // in the shade the light comes from the sky: the lower half catches it, the upper half doesn't
                float skyward = bent.y - n.y;
                change *= exp2(1.8 * clamp(skyward, -0.8, 0.8));
                change *= 1.0 - saturate(hollow);
                float3 shine = max(Shine(bent, v, light) - Shine(n, v, light), 0.0);
                shine += SampleSH(float3(0, 1, 0)) * saturate(skyward) * 0.22; // black paint has nothing to brighten
                return half4(shine + flash * 0.5, clamp(change, 0.1, 3.0));
            }
            ENDHLSL
        }
    }
}
