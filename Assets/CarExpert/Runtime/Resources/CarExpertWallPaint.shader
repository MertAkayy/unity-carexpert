// Brush-painted paint on a wall (PaintableWall). Layered on the wall via RendererOverlays, so the wall's own material
// is untouched. One overlay per painted flat face: only pixels lying in that face's plane (_WallPaintN) are drawn.
// _WallPaintTex covers the face: rgb = paint colour (linear, premultiplied), a = coverage;
// _WallWetTex = how wet (fresh) the paint is: fresh paint is glossy.
// Premultiplied alpha: unpainted wall is fully transparent.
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
                // only this face: in its plane and facing the same way
                if (abs(dot(i.positionWS, _WallPaintN.xyz) + _WallPaintN.w) > 0.025) return 0;
                if (dot(normalize(i.normalWS), _WallPaintN.xyz) < 0.3) return 0;
                float2 uv = float2(dot(i.positionWS, _WallPaintU.xyz) + _WallPaintU.w, dot(i.positionWS, _WallPaintV.xyz) + _WallPaintV.w);
                if (any(uv < -0.001) || any(uv > 1.001)) return 0;

                half4 p = SAMPLE_TEXTURE2D(_WallPaintTex, sampler_WallPaintTex, uv);
                float cover = p.a;
                if (cover <= 0.003) return 0;
                float wet = SAMPLE_TEXTURE2D(_WallWetTex, sampler_WallWetTex, uv).r;

                // solid paint with a smooth, soft edge (bilinear coverage, gently sharpened: no grain, no dots)
                float a = smoothstep(0.02, 0.9, cover);
                float3 colour = p.rgb / max(cover, 1e-3);                // stored premultiplied (linear)

                // wet paint is glossy; dry emulsion is matt (same colour either way)
                float3 n = normalize(i.normalWS);
                float3 v3 = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light light = GetMainLight();
                float3 albedo = colour;                                  // wet paint only shines, it isn't darker
                float3 lit = albedo * (light.color * saturate(dot(n, light.direction)) + SampleSH(n));
                float3 h = normalize(light.direction + v3);
                float gloss = lerp(0.25, 0.85, wet);
                float specPow = exp2(10.0 * gloss + 1.0);
                lit += light.color * pow(saturate(dot(n, h)), specPow) * lerp(0.03, 0.45, wet);
                float fresnel = pow(1.0 - saturate(dot(n, v3)), 5.0);
                lit += GlossyEnvironmentReflection(reflect(-v3, n), 1.0 - gloss, 1.0) * lerp(0.02, 0.3, fresnel) * wet;

                return half4(lit * a, a);
            }
            ENDHLSL
        }
    }
}
