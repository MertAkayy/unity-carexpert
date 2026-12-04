// Rust repair patch, projected onto a body panel like a decal (see RustRepairSpot).
// Mask texture: r = rust left, g = new paint, b = affected area.
// Rust, sanded bare metal and the new paint (in the colour it was sprayed with, see _RustPaintTex)
// are drawn on top of the panel.
// Under the UV flashlight the restored paint fluoresces like any repaint.
Shader "CarExpert/RustRepair"
{
    Properties
    {
        _RustTex ("Mask (r rust, g paint, b area)", 2D) = "black" {}
        _RustPaintTex ("Paint colour", 2D) = "black" {}
    }

    SubShader
    {
        // Before the CarSurface overlay (Transparent-100), so dirt/foam still draw on top.
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-110" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "RustRepair"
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

            // per renderer (property block)
            float4x4 _RustObjToDecal;     // object -> decal box space ([-0.5, 0.5]^3)
            float4x4 _RustObjToDecalDir;  // object -> decal rotation only (normals)

            // UV flashlight globals (UVFlashlight)
            float4 _CE_UVLightPos;
            float4 _CE_UVLightDir;
            float4 _CE_UVLightParams;
            half4  _CE_UVRepaintColor;
            float  _CE_UVSprayedPaint;

            TEXTURE2D(_RustTex); SAMPLER(sampler_RustTex);
            TEXTURE2D(_RustPaintTex); SAMPLER(sampler_RustPaintTex);

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 decal      : TEXCOORD2;
                float3 normalDecal: TEXCOORD3;
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionWS  = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS  = TransformWorldToHClip(o.positionWS);
                o.normalWS    = TransformObjectToWorldNormal(v.normalOS);
                o.decal       = mul(_RustObjToDecal, float4(v.positionOS.xyz, 1)).xyz;
                o.normalDecal = mul((float3x3)_RustObjToDecalDir, v.normalOS);
                return o;
            }

            float Hash (float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
            float Noise (float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            void Over (inout float3 c, inout float a, float3 srcColor, float srcAlpha)
            {
                c = srcColor * srcAlpha + c * (1.0 - srcAlpha);
                a = srcAlpha + a * (1.0 - srcAlpha);
            }

            half4 frag (Varyings i) : SV_Target
            {
                // Inside the box, and only on faces looking out of the panel (decal +Z points into it).
                if (any(abs(i.decal) > 0.5)) return 0;
                float facing = saturate(-normalize(i.normalDecal).z * 2.5 - 0.25);
                if (facing <= 0.001) return 0;

                float2 uv = i.decal.xy + 0.5;
                float4 m = SAMPLE_TEXTURE2D(_RustTex, sampler_RustTex, uv);
                float rust = m.r, paint = m.g, area = m.b;
                if (area <= 0.002) return 0;

                float3 n = normalize(i.normalWS);
                Light mainLight = GetMainLight();
                float ndl = saturate(dot(n, mainLight.direction));
                float3 lighting = mainLight.color * ndl + SampleSH(n);
                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                float3 h = normalize(mainLight.direction + v);
                float ndh = saturate(dot(n, h));

                float3 c = 0;
                float a = 0;

                // The affected area is split between rust still there and metal the sander exposed.
                // Untouched rust shows only orange; bare metal appears only where it was sanded.
                rust = min(rust, area);
                float sanded = saturate(area - rust);

                // 1. bare metal (sanded part): bright steel with circular sanding swirls + sharp highlight
                float2 p = uv * 60.0;
                float swirl = Noise(float2(length(frac(p * 0.12) - 0.5) * 40.0, Noise(p * 0.3) * 6.0));
                float3 metal = lerp(float3(0.5, 0.51, 0.53), float3(0.72, 0.73, 0.75), swirl);
                float3 metalLit = metal * (lighting * 0.7 + 0.15) + mainLight.color * pow(ndh, 40.0) * 0.6;

                // 2. rust (unsanded part): bright orange, blotchy, with darker brown pitting
                float blotch = Noise(uv * 18.0) * 0.6 + Noise(uv * 70.0) * 0.4;
                float pits = smoothstep(0.7, 0.85, Noise(uv * 140.0));
                float3 rustCol = lerp(float3(0.78, 0.30, 0.05), float3(0.98, 0.52, 0.12), blotch); // orange range
                rustCol = lerp(rustCol, float3(0.42, 0.16, 0.05), pits * 0.7);                   // brown pits

                // 3. paint: the colour the gun sprayed (lit as a matte coat, like other sprayed paint),
                //    covering the painted share of the bare metal.
                float paintA = saturate(paint);
                float metalA = saturate(sanded - paintA);
                // bilinear filtering blends with unpainted (black, a = 0) texels at the paint's edge: undo that
                float4 pc = SAMPLE_TEXTURE2D(_RustPaintTex, sampler_RustPaintTex, uv);
                float3 paintCol = pc.rgb / max(pc.a, 1e-3);

                // Rust, metal and paint sit side by side (never overlap): premultiplied sum.
                // Rust keeps a minimum brightness so it still reads orange on panels in shade.
                float3 rustLit = rustCol * (lighting * 0.45 + 0.8);
                c = metalLit * metalA + rustLit * rust + paintCol * lighting * paintA;
                a = metalA + rust + paintA;

                // 4. UV light: fresh paint is a repaint and glows inside the beam
                if (_CE_UVLightPos.w > 0.5 && paintA > 0.001)
                {
                    float3 toSurface = i.positionWS - _CE_UVLightPos.xyz;
                    float dist = length(toSurface);
                    float3 dir = toSurface / max(dist, 1e-4);
                    float cone = smoothstep(_CE_UVLightParams.y, _CE_UVLightParams.z, dot(dir, _CE_UVLightDir.xyz));
                    float r = saturate(dist / max(_CE_UVLightParams.x, 1e-3));
                    float rangeAtt = (1.0 - r * r); rangeAtt *= rangeAtt;
                    float beam = cone * rangeAtt * (0.2 + 0.8 * saturate(dot(n, -dir))) * _CE_UVLightParams.w;
                    c += _CE_UVRepaintColor.rgb * (_CE_UVSprayedPaint * paintA * beam);
                }

                return half4(c * facing, a * facing);
            }
            ENDHLSL
        }
    }
}
