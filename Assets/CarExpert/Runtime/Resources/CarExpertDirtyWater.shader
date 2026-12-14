// Dirty wash water on the floor (DirtyWaterFloor). Layered on the floor via RendererOverlays, so the floor's own material
// is untouched. _DirtyWaterTex covers a rectangle of the floor in world XZ (_DirtyWaterRect = min x, min z, 1/size x, 1/size z):
// r = water depth, g = dirt. Muddy water is brown and glossy, a thin clean film only darkens the floor (wet), dried mud
// stays as a matt brown stain. Premultiplied alpha: dry, clean floor is fully transparent.
Shader "CarExpert/DirtyWater"
{
    Properties
    {
        _DirtyWaterTex ("Water (r depth, g dirt)", 2D) = "black" {}
        _MudColor ("Mud", Color) = (0.36, 0.27, 0.17, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-140" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "DirtyWater"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_DirtyWaterTex); SAMPLER(sampler_DirtyWaterTex);
            float4 _DirtyWaterTex_TexelSize;
            float4 _DirtyWaterRect;
            float _DirtyWaterY;
            half4 _MudColor;

            static const float MaxWater = 3.0;
            static const float MaxDirt = 1.5;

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

            float2 SampleWater(float2 uv)
            {
                float2 s = SAMPLE_TEXTURE2D(_DirtyWaterTex, sampler_DirtyWaterTex, uv).rg;
                return float2(s.r * MaxWater, s.g * MaxDirt);
            }

            // cheap value noise for a little ripple in the reflections
            float WaterHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float WaterNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(WaterHash(i), WaterHash(i + float2(1, 0)), f.x), lerp(WaterHash(i + float2(0, 1)), WaterHash(i + 1), f.x), f.y);
            }

            half4 frag (Varyings i) : SV_Target
            {
                float3 nBase = normalize(i.normalWS);
                if (nBase.y < 0.5) return 0;                                 // floor's top only
                if (abs(i.positionWS.y - _DirtyWaterY) > 0.5) return 0;      // not on wall tops / a roof of the same mesh
                float2 uv = (i.positionWS.xz - _DirtyWaterRect.xy) * _DirtyWaterRect.zw;
                if (any(uv < 0.0) || any(uv > 1.0)) return 0;

                float2 s = SampleWater(uv);
                float h = s.x, d = s.y;
                if (h < 0.02 && d < 0.004) return 0;

                // fade out at the rectangle's border (never a hard line)
                float2 edge = min(uv, 1.0 - uv) / max(_DirtyWaterRect.zw, 1e-5);   // metres to the border
                float border = saturate(min(edge.x, edge.y) / 0.3);

                float wet    = smoothstep(0.05, 0.3, h);                     // floor darkened by water
                float puddle = smoothstep(0.38, 0.62, h);                    // standing water: mirror-like
                float muddy  = saturate(d / max(h, 0.06) * 2.2);             // how brown the water is
                float dried  = saturate(d * 2.5) * (1.0 - wet);              // mud left when the water is gone

                // surface normal from the water's slope (meniscus at the puddle edge) + a faint ripple
                float2 t = _DirtyWaterTex_TexelSize.xy;
                float hx = SampleWater(uv + float2(t.x, 0)).x - SampleWater(uv - float2(t.x, 0)).x;
                float hz = SampleWater(uv + float2(0, t.y)).x - SampleWater(uv - float2(0, t.y)).x;
                float2 rip = float2(WaterNoise(i.positionWS.xz * 9.0 + _Time.y * 0.3), WaterNoise(i.positionWS.zx * 9.0 - _Time.y * 0.25)) - 0.5;
                float3 n = normalize(float3(-hx * 0.35 + rip.x * 0.04 * puddle, 1.0, -hz * 0.35 + rip.y * 0.04 * puddle));

                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light light = GetMainLight(shadowCoord);
                float shadow = light.shadowAttenuation;
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                float3 ambient = SampleSH(n);
                float3 diffuseLight = light.color * saturate(dot(n, light.direction)) * shadow + ambient;

                // mud colour (suspended in the water, or dried on the floor)
                float mudA = max(wet * muddy * lerp(0.55, 0.88, puddle), dried * 0.6);
                float3 mudCol = _MudColor.rgb * lerp(1.0, 0.7, puddle * muddy);  // deeper water looks darker
                float3 rgb = mudCol * diffuseLight * mudA;

                // wet floor is darker: black layered under the mud
                float darkA = wet * lerp(0.32, 0.45, puddle);
                float a = 1.0 - (1.0 - mudA) * (1.0 - darkA);

                // shine: wet film a little, standing water a lot (muddy water a bit less)
                float gloss = lerp(0.55, 0.95, puddle) * lerp(1.0, 0.85, muddy);
                float specPow = exp2(10.0 * gloss + 1.0);
                float3 hv = normalize(light.direction + v);
                float shine = wet * lerp(0.15, 1.0, puddle);
                rgb += light.color * shadow * pow(saturate(dot(n, hv)), specPow) * lerp(0.2, 1.4, puddle) * shine;
                float fresnel = 0.02 + 0.98 * pow(1.0 - saturate(dot(n, v)), 5.0);
                rgb += GlossyEnvironmentReflection(reflect(-v, n), 1.0 - gloss, 1.0) * fresnel * shine * lerp(0.35, 0.8, 1.0 - muddy * 0.5);

                return half4(rgb * border, a * border);
            }
            ENDHLSL
        }
    }
}
