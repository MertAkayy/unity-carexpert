// UV fluorescence overlay for paint inspection.
// Added on top of a panel's own materials (additive) only while the UV flashlight is on.
// Glow = beam (cone/range/facing, world space) x fluorescence (repaint / filler masks).
//
// Globals (set every frame by UVFlashlight):
//   _CE_UVLightPos    xyz = beam origin (world), w = 1 when on
//   _CE_UVLightDir    xyz = beam direction (world, normalized)
//   _CE_UVLightParams x = range, y = cos(outer half-angle), z = cos(inner half-angle), w = intensity
//   _CE_UVRepaintColor / _CE_UVFillerColor = glow colours
//
// Per renderer (MaterialPropertyBlock, set by PanelPaintInspection):
//   _RepaintFull, _RepaintLocal, _Filler   glow strength for each condition (0 = none)
//   _RegionCount, _Regions[8] (object -> region-unit-space), _RegionParams[8] (x kind 0=repaint 1=filler, y shape 0=ellipsoid 1=box, z softness)
//   _LocalMaskTex / _FillerMaskTex (+ _UseLocalTex / _UseFillerTex): optional UV0 texture masks
Shader "CarExpert/UVFluorescence"
{
    Properties
    {
        [NoScaleOffset] _LocalMaskTex  ("Local Repaint Mask (UV0, optional)", 2D) = "black" {}
        [NoScaleOffset] _FillerMaskTex ("Filler Mask (UV0, optional)", 2D) = "black" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "UVFluorescence"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #define MAX_REGIONS 8

            // globals
            float4 _CE_UVLightPos;
            float4 _CE_UVLightDir;
            float4 _CE_UVLightParams;
            half4  _CE_UVRepaintColor;
            half4  _CE_UVFillerColor;
            // per renderer (property block)
            float _RepaintFull;
            float _RepaintLocal;
            float _Filler;
            float _RegionCount;
            float4x4 _Regions[MAX_REGIONS];
            float4 _RegionParams[MAX_REGIONS];
            float _UseLocalTex;
            float _UseFillerTex;

            TEXTURE2D(_LocalMaskTex);  SAMPLER(sampler_LocalMaskTex);
            TEXTURE2D(_FillerMaskTex); SAMPLER(sampler_FillerMaskTex);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 positionOS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                float2 uv         : TEXCOORD3;
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.positionOS = v.positionOS.xyz;
                o.normalWS   = TransformObjectToWorldNormal(v.normalOS);
                o.uv         = v.uv;
                return o;
            }

            // 1 inside the region, fading to 0 at its boundary over 'softness'.
            float RegionMask (int i, float3 positionOS)
            {
                float3 p = mul(_Regions[i], float4(positionOS, 1)).xyz;
                float4 prm = _RegionParams[i];
                float d = prm.y < 0.5 ? length(p) : max(abs(p.x), max(abs(p.y), abs(p.z)));
                float soft = max(prm.z, 1e-3);
                return 1.0 - smoothstep(1.0 - soft, 1.0, d);
            }

            // Cheap value noise so fluorescence looks slightly blotchy, like real paint/filler under UV.
            float Hash (float3 p) { return frac(sin(dot(p, float3(12.9898, 78.233, 37.719))) * 43758.5453); }
            float Noise (float3 p)
            {
                float3 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float n000 = Hash(i), n100 = Hash(i + float3(1,0,0)), n010 = Hash(i + float3(0,1,0)), n110 = Hash(i + float3(1,1,0));
                float n001 = Hash(i + float3(0,0,1)), n101 = Hash(i + float3(1,0,1)), n011 = Hash(i + float3(0,1,1)), n111 = Hash(i + float3(1,1,1));
                return lerp(lerp(lerp(n000, n100, f.x), lerp(n010, n110, f.x), f.y),
                            lerp(lerp(n001, n101, f.x), lerp(n011, n111, f.x), f.y), f.z);
            }

            half4 frag (Varyings i) : SV_Target
            {
                if (_CE_UVLightPos.w < 0.5) return 0;

                // ---- beam
                float3 toSurface = i.positionWS - _CE_UVLightPos.xyz;
                float dist = length(toSurface);
                float3 dir = toSurface / max(dist, 1e-4);

                float range = _CE_UVLightParams.x;
                float cone = smoothstep(_CE_UVLightParams.y, _CE_UVLightParams.z, dot(dir, _CE_UVLightDir.xyz));
                float r = saturate(dist / max(range, 1e-3));
                float rangeAtt = (1.0 - r * r); rangeAtt *= rangeAtt;
                float facing = saturate(dot(normalize(i.normalWS), -dir));
                float beam = cone * rangeAtt * (0.2 + 0.8 * facing) * _CE_UVLightParams.w;
                if (beam <= 1e-4) return 0;

                // ---- masks
                float localMask = 0, fillerMask = 0;
                int count = (int)_RegionCount;
                [loop] for (int k = 0; k < MAX_REGIONS; k++)
                {
                    if (k >= count) break;
                    float m = RegionMask(k, i.positionOS);
                    if (_RegionParams[k].x < 0.5) localMask = max(localMask, m);
                    else                          fillerMask = max(fillerMask, m);
                }
                if (_UseLocalTex > 0.5)  localMask  = max(localMask,  SAMPLE_TEXTURE2D(_LocalMaskTex,  sampler_LocalMaskTex,  i.uv).r);
                if (_UseFillerTex > 0.5) fillerMask = max(fillerMask, SAMPLE_TEXTURE2D(_FillerMaskTex, sampler_FillerMaskTex, i.uv).r);

                float repaint = max(_RepaintFull, _RepaintLocal * localMask);

                // Filler shows its own colour: inside a filler area it replaces the repaint glow instead of mixing with it.
                float mottling = lerp(0.8, 1.0, Noise(i.positionOS * 18.0));
                half3 glow = lerp(_CE_UVRepaintColor.rgb * repaint, _CE_UVFillerColor.rgb * _Filler, fillerMask * step(1e-4, _Filler));
                return half4(glow * beam * mottling, 1);
            }
            ENDHLSL
        }
    }
}
