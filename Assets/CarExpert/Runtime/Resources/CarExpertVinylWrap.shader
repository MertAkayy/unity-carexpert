// Vinyl wrap film over a body panel (see CarFilms). Layered by RendererOverlays on top of the car's own
// material, the rust patch and below the dirt / foam overlay (CarSurface hides its paint on wrapped panels).
// Finishes: gloss, matte, satin, carbon fibre, camo, brushed aluminium, chrome, colour shift.
// Patterns are projected tri-planar in car space (the Synty mesh UVs are atlas-collapsed).
// Trapped air bubbles bulge the film until a heat gun shrinks them.
Shader "CarExpert/VinylWrap"
{
    Properties { }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-105" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "VinylWrap"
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

            #define MAX_BUBBLES 32

            half4  _WrapColor;
            half4  _WrapColor2;
            float4 _WrapParams;      // x finish, y unused, z reveal radius (m), w mode (1 spreading, -1 peeling)
            float4 _WrapOrigin;      // object space
            float4x4 _WrapObjToCar;  // object -> car-local (closed pose)
            float4 _WrapCarMin;
            float4 _WrapCarSize;
            float  _WrapCabinTest;
            float4 _WrapCabinMin;    // car uvw
            float4 _WrapCabinMax;
            float4 _WrapBubbles[MAX_BUBBLES]; // xyz object pos, w radius (object units)
            float  _WrapBubbleCount;
            float  _WrapObjScale;
            float  _WrapAllSides;     // 1 = bumpers, fenders...: no inside to hide, skip the outer-skin test
            float4 _WrapBodyArea;     // x = 1: atlas car, film only on the body-colour area (uv.y >= y);
                                      // x = 2: only where the mesh's UV3.x is 1 (painted faces marked by the car builder)
            float4 _WrapLightMap_ST;  // the material's emission map: non-black = a light (never covered)
            TEXTURE2D(_WrapLightMap); SAMPLER(sampler_WrapLightMap);

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 paintMask : TEXCOORD3; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 positionOS : TEXCOORD2;
                float3 posCar     : TEXCOORD3;
                float3 normalCar  : TEXCOORD4;
                float2 uv         : TEXCOORD5;
                float  paintMask  : TEXCOORD6;
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS   = TransformObjectToWorldNormal(v.normalOS);
                o.positionOS = v.positionOS.xyz;
                o.posCar     = mul(_WrapObjToCar, float4(v.positionOS.xyz, 1)).xyz;
                o.normalCar  = mul((float3x3)_WrapObjToCar, v.normalOS);
                o.uv         = v.uv * _WrapLightMap_ST.xy + _WrapLightMap_ST.zw;
                o.paintMask  = v.paintMask.x;
                return o;
            }

            float Hash (float3 p) { return frac(sin(dot(p, float3(12.9898, 78.233, 37.719))) * 43758.5453); }
            float Noise (float3 p)
            {
                float3 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(Hash(i), Hash(i + float3(1,0,0)), f.x), lerp(Hash(i + float3(0,1,0)), Hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(Hash(i + float3(0,0,1)), Hash(i + float3(1,0,1)), f.x), lerp(Hash(i + float3(0,1,1)), Hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }

            // carbon fibre twill weave on a 2D coordinate (cells ~6 mm)
            float Weave (float2 uv)
            {
                float2 c = floor(uv), f = frac(uv);
                float dir = fmod(c.x + c.y, 2.0);
                float fibre = dir < 0.5 ? f.x : f.y;
                float shade = 0.55 + 0.45 * sin(fibre * 3.14159);
                return lerp(0.55, 1.0, shade) * (dir < 0.5 ? 1.0 : 0.82);
            }

            half4 frag (Varyings i) : SV_Target
            {
                // ---- exterior skin only (same test as the dirt / paint overlay)
                float3 uvw = (i.posCar - _WrapCarMin.xyz) / max(_WrapCarSize.xyz, 1e-3);
                float3 nCar = normalize(i.normalCar);
                float3 fromCenter = (uvw - 0.5) * 4.0 / max(_WrapCarSize.xyz, 1e-3);
                float exterior = _WrapAllSides > 0.5 ? 1.0 : smoothstep(-0.05, 0.2, dot(nCar, normalize(fromCenter + 1e-5)));
                if (_WrapCabinTest > 0.5 && all(uvw > _WrapCabinMin.xyz) && all(uvw < _WrapCabinMax.xyz))
                {
                    float side = uvw.x < 0.5 ? -1.0 : 1.0;
                    exterior *= smoothstep(0.3, 0.5, nCar.x * side);
                }
                // atlas cars: the body-colour area is the outside paintwork (door shuts, pillars, mirror tops
                // included), everything else in the atlas is trim / interior / lights
                if (_WrapBodyArea.x > 1.5)
                    exterior = step(0.5, i.paintMask);
                else if (_WrapBodyArea.x > 0.5)
                {
                    float vv = i.uv.y - floor(i.uv.y - 1e-4); // wrap tiling, keep v = 1 at the top
                    exterior = step(_WrapBodyArea.y, vv);
                }
                float3 glow = SAMPLE_TEXTURE2D(_WrapLightMap, sampler_WrapLightMap, i.uv).rgb;
                exterior *= 1.0 - saturate(max(glow.r, max(glow.g, glow.b)) * 4.0);
                if (exterior <= 0.001) return 0;

                // ---- how much of the film is on (laid from / peeled at the origin)
                float dist = length(i.positionOS - _WrapOrigin.xyz) * _WrapObjScale;
                float edge = 0.03;
                float on = _WrapParams.w > 0 ? 1.0 - smoothstep(_WrapParams.z - edge, _WrapParams.z, dist)
                                             : smoothstep(_WrapParams.z - edge, _WrapParams.z, dist);
                if (on <= 0.001) return 0;
                float lip = (1.0 - abs(dist - _WrapParams.z + edge * 0.5) / edge); // the lifted edge of the film
                lip = saturate(lip) * step(_WrapParams.z, 1e3);

                float3 n = normalize(i.normalWS);

                // ---- air bubbles: low, irregular blisters in the film
                // Each one is a little stretched and wobbly (no perfect circles), rises gently from a crisp crease
                // where the film leaves the paint, and the bigger ones have fine wrinkles running out to the edge.
                float bubbleLift = 0.0;   // 0..1 height of the film above the paint
                float bubbleRim = 0.0;    // the crease ring
                float3 rimDir = 0;        // outward direction at the rim (for the one-sided shadow)
                float3 nBase = n;
                float3 tilt = 0;
                int count = (int)_WrapBubbleCount;
                for (int b = 0; b < MAX_BUBBLES; b++)
                {
                    if (b >= count) break;
                    float4 bub = _WrapBubbles[b];
                    if (bub.w <= 1e-5) continue;
                    float3 off = i.positionOS - bub.xyz;
                    if (dot(off, off) > bub.w * bub.w * 6.0) continue;           // quick reject (max stretch + wobble)

                    float seed = Hash(bub.xyz * 37.13);
                    float seed2 = Hash(bub.xyz * 71.7 + 3.1);
                    // stretch along a random direction (the film was pulled that way)
                    float3 axis = normalize(float3(seed - 0.5, seed2 - 0.5, Hash(bub.xyz * 13.3) - 0.5) + 1e-4);
                    float stretch = lerp(1.0, 0.55, seed2);                       // < 1 = longer along the axis
                    float3 offS = off + axis * dot(off, axis) * (stretch - 1.0);
                    float len = length(offS);
                    float3 dir = off / max(length(off), 1e-6);
                    // wobbly outline
                    float wob = 1.0 + (Noise(dir * 2.3 + seed * 19.0) - 0.5) * 0.45 + (Noise(dir * 5.1 + seed2 * 11.0) - 0.5) * 0.18;
                    float d = len / (bub.w * wob);
                    if (d >= 1.0) continue;

                    // height profile (flat-ish top, soft rise) and its slope
                    float q = 1.0 - d * d;
                    float height = q * q * lerp(0.7, 1.0, seed);
                    float slope = 4.0 * d * q;
                    float3 dirWS = TransformObjectToWorldDir(dir);
                    float3 tangential = normalize(dirWS - nBase * dot(dirWS, nBase) + 1e-5);
                    tilt += tangential * slope * 0.45; // strong bend: the reflection visibly warps over the dome

                    // fine radial wrinkles towards the edge of the larger bubbles
                    float3 side = cross(nBase, tangential);
                    float ang = atan2(dot(dir, cross(axis, float3(0.577, 0.577, 0.577))), dot(dir, axis));
                    float wrinkle = sin(ang * (7.0 + floor(seed * 5.0)) + seed2 * 6.28);
                    float wrinkleZone = smoothstep(0.35, 0.8, d) * (1.0 - smoothstep(0.88, 1.0, d)) * saturate(bub.w * 40.0 - 0.4);
                    tilt += side * wrinkle * wrinkleZone * 0.22;

                    float rim = smoothstep(0.78, 0.93, d) * (1.0 - smoothstep(0.93, 1.0, d));
                    if (height > bubbleLift) bubbleLift = height;
                    if (rim > bubbleRim) { bubbleRim = rim; rimDir = tangential; }
                }
                n = normalize(nBase + tilt);

                // ---- finish
                int finish = (int)(_WrapParams.x + 0.5);
                float3 albedo = _WrapColor.rgb;
                float smooth = 0.85;   // 0..1
                float metallic = 0.0;
                float3 w3 = pow(abs(nCar), 4.0); w3 /= (w3.x + w3.y + w3.z + 1e-5);
                float3 p = i.posCar;

                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));

                if (finish == 1)      { smooth = 0.12; }                                   // matte
                else if (finish == 2) { smooth = 0.45; }                                   // satin
                else if (finish == 3)                                                     // carbon fibre
                {
                    float s = 160.0;
                    float weave = Weave(p.zy * s) * w3.x + Weave(p.xz * s) * w3.y + Weave(p.xy * s) * w3.z;
                    albedo = _WrapColor.rgb * weave * 1.4;
                    smooth = 0.8;
                }
                else if (finish == 4)                                                     // camo
                {
                    float c = Noise(p * 3.0) * 0.6 + Noise(p * 7.5) * 0.3 + Noise(p * 18.0) * 0.1;
                    float c2 = Noise(p * 4.0 + 17.3) * 0.7 + Noise(p * 11.0) * 0.3;
                    albedo = _WrapColor.rgb;
                    albedo = lerp(albedo, _WrapColor2.rgb, step(0.52, c));
                    albedo = lerp(albedo, float3(0.09, 0.09, 0.07), step(0.6, c2));
                    albedo = lerp(albedo, _WrapColor.rgb * 1.5, step(0.7, c) * step(c2, 0.45));
                    smooth = 0.15;
                }
                else if (finish == 5)                                                     // brushed aluminium (grain along the car)
                {
                    float grain = Noise(float3(p.x * 700.0, p.y * 700.0, p.z * 4.0)) * 0.6 + Noise(float3(p.x * 250.0, p.y * 250.0, p.z * 1.5)) * 0.4;
                    albedo = _WrapColor.rgb * lerp(0.82, 1.05, grain);
                    smooth = 0.6; metallic = 0.85;
                }
                else if (finish == 6) { smooth = 0.97; metallic = 1.0; }                  // chrome
                else if (finish == 7)                                                     // colour shift with angle
                {
                    float facing = saturate(dot(n, v));
                    albedo = lerp(_WrapColor2.rgb, _WrapColor.rgb, smoothstep(0.15, 0.85, facing));
                    smooth = 0.88; metallic = 0.35;
                }

                // film stretched over trapped air is glossier and a touch milky, whatever the finish
                float airy = saturate(bubbleLift * 1.6);
                smooth = lerp(smooth, max(smooth, 0.9), airy);
                albedo = lerp(albedo, albedo * 0.75 + 0.16, airy * 0.85);    // milky, lighter than the flat film

                // ---- lighting: diffuse + highlight + environment reflection
                Light light = GetMainLight();
                float ndl = saturate(dot(n, light.direction));
                float3 h = normalize(light.direction + v);
                float ndh = saturate(dot(n, h));
                float perceptualRoughness = 1.0 - smooth;
                float specPow = exp2(10.0 * smooth + 1.0);
                float fresnel = pow(1.0 - saturate(dot(n, v)), 5.0);

                float3 diffuse = albedo * (light.color * ndl + SampleSH(n)) * (1.0 - metallic);
                float3 f0 = lerp(float3(0.04, 0.04, 0.04), albedo, metallic);
                float3 specular = light.color * pow(ndh, specPow) * (specPow + 8.0) / 25.0 * f0 * smooth * 1.6;
                float3 env = GlossyEnvironmentReflection(reflect(-v, n), perceptualRoughness, 1.0);
                float3 reflection = env * lerp(f0, 1.0, fresnel * (1.0 - metallic)) * lerp(0.35, 1.0, smooth);

                float3 col = diffuse + specular + reflection;
                // crease ring: a thin shadow on the side away from the light, a faint bright line on the lit side
                float facingLight = dot(rimDir, light.direction);
                col *= 1.0 - bubbleRim * lerp(0.35, 0.7, saturate(-facingLight * 1.5 + 0.35)); // dark crease all round
                col += bubbleRim * saturate(facingLight) * 0.3 * light.color;
                col += bubbleLift * 0.07 * (light.color * 0.5 + SampleSH(nBase));                // soft sheen on the dome, any light
                col += lip * 0.25 * (light.color * 0.6 + 0.2);          // bright lifted edge while laying / peeling

                float a = on * exterior;
                return half4(col * a, a);
            }
            ENDHLSL
        }
    }
}
