// Brush-painted paint on a wall (PaintableWall). Layered on the wall via RendererOverlays, so the wall's own material
// is untouched. _WallPaintTex holds both big faces side by side (front | back): rgb = paint colour (linear, premultiplied), a = coverage;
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
            float4 _WallPaintTex_TexelSize;
            TEXTURE2D(_WallWetTex); SAMPLER(sampler_WallWetTex);
            float4 _WallPaintU;   // object pos -> 0..1 across the wall: dot(p, xyz) + w
            float4 _WallPaintV;   // object pos -> 0..1 up the wall
            float4 _WallPaintN;   // object-space axis out of the front face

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

            half4 frag (Varyings i) : SV_Target
            {
                // only the two big faces carry paint
                float facing = dot(normalize(i.normalOS), _WallPaintN.xyz);
                if (abs(facing) < 0.5) return 0;
                float u = saturate(dot(i.positionOS, _WallPaintU.xyz) + _WallPaintU.w);
                float v = saturate(dot(i.positionOS, _WallPaintV.xyz) + _WallPaintV.w);
                float2 uv = float2(u * 0.5 + (facing < 0 ? 0.5 : 0.0), v);
                // keep the two halves from bleeding into each other
                float half_px = _WallPaintTex_TexelSize.x * 0.5;
                uv.x = facing < 0 ? clamp(uv.x, 0.5 + half_px, 1.0 - half_px) : clamp(uv.x, half_px, 0.5 - half_px);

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
