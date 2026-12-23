// Shows a car's surface state (sanded bare metal, sprayed paint, dirt, wetness, foam) on top of its own materials.
// Layered by CarSurface via RendererOverlays; data comes from per-car 3D textures (see CarSurfaceBrush.compute).
// Output is premultiplied alpha: clean, dry, unpainted areas are fully transparent (car looks unchanged).
Shader "CarExpert/CarSurface"
{
    Properties
    {
        _SurfState ("State (dirt, foam, wet, bare metal)", 3D) = "" {}
        _SurfPaint ("Paint (rgb, coverage)", 3D) = "" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-100" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "CarSurface"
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
            float4x4 _SurfObjToVol;
            float _SurfPaintable;
            half4 _SurfDirtColor;   // rgb colour, a = opacity
            half4 _SurfFoamColor;
            float4 _SurfCells;
            float4x4 _SurfObjToCar;  // object -> car-local (closed pose), for normals
            float4 _SurfVolSize;     // car-local size of the volume (xyz)
            float  _SurfCabinTest;   // 1 = this renderer contains cabin interior (body shell)
            float4 _SurfCabinMin;    // cabin box, volume uvw space
            float4 _SurfCabinMax;
            float4 _SurfLightMap_ST; // the material's emission map: non-black = a light (never painted)
            float4 _SurfBodyArea;    // x = 1: atlas car, paint only on the body-colour area (uv.y >= y);
                                     // x = 2: paint only where the mesh's UV3.x is 1 (painted faces marked by the car builder)
            float  _SurfAllSides;    // 1 = bumpers, fenders...: no inside to hide, skip the outer-skin test
            float  _SurfWrapped;     // 1 = a vinyl film covers this part: no paint / bare metal (CarFilms)

            // UV flashlight globals (set by UVFlashlight, shared with CarExpertUVFluorescence)
            float4 _CE_UVLightPos;      // xyz pos, w = 1 when on
            float4 _CE_UVLightDir;
            float4 _CE_UVLightParams;   // range, cos outer, cos inner, intensity
            half4  _CE_UVRepaintColor;
            float  _CE_UVSprayedPaint;  // fluorescence of sprayed (fresh) paint

            TEXTURE3D(_SurfState); SAMPLER(sampler_SurfState);
            TEXTURE3D(_SurfPaint); SAMPLER(sampler_SurfPaint);
            TEXTURE2D(_SurfLightMap); SAMPLER(sampler_SurfLightMap);

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 paintMask : TEXCOORD3; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 uvw        : TEXCOORD2;
                float3 positionOS : TEXCOORD3;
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
                o.uvw        = mul(_SurfObjToVol, float4(v.positionOS.xyz, 1)).xyz;
                o.normalCar  = mul((float3x3)_SurfObjToCar, v.normalOS);
                o.positionOS = v.positionOS.xyz;
                o.uv         = v.uv * _SurfLightMap_ST.xy + _SurfLightMap_ST.zw;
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

            // layer 'src' (straight colour, alpha) over premultiplied 'dst'
            void Over (inout float3 c, inout float a, float3 srcColor, float srcAlpha)
            {
                c = srcColor * srcAlpha + c * (1.0 - srcAlpha);
                a = srcAlpha + a * (1.0 - srcAlpha);
            }

            half4 frag (Varyings i) : SV_Target
            {
                float4 s = SAMPLE_TEXTURE3D(_SurfState, sampler_SurfState, i.uvw);
                float4 p = SAMPLE_TEXTURE3D(_SurfPaint, sampler_SurfPaint, i.uvw);

                // Exterior only: keep surfaces that face away from the car's centre (outer skin).
                // Interior faces (door cards, roof lining, floor) face inward and get nothing.
                float3 fromCenter = (i.uvw - 0.5) * 4.0 / max(_SurfVolSize.xyz, 1e-3); // ellipsoid gradient
                float outward = dot(normalize(i.normalCar), normalize(fromCenter + 1e-5));
                float exterior = _SurfAllSides > 0.5 ? 1.0 : smoothstep(-0.05, 0.2, outward);

                // ...and nothing inside the cabin box (dashboard, trim seen through the windows),
                // EXCEPT surfaces facing sideways out of the car: pillars, window frames, roof rails.
                if (_SurfCabinTest > 0.5 && all(i.uvw > _SurfCabinMin.xyz) && all(i.uvw < _SurfCabinMax.xyz))
                {
                    float side = i.uvw.x < 0.5 ? -1.0 : 1.0;            // which side of the car this point is on
                    float sideOut = normalize(i.normalCar).x * side;      // > 0 = facing out of that side
                    exterior *= smoothstep(0.3, 0.5, sideOut);
                }

                // Where paint can show. Atlas cars: exactly the body-colour area of the texture (outer skin, door edges,
                // pillars, mirror caps, under the bonnet edge); interior, glass, lights and trim use other areas.
                // Other cars: the outer-skin test above.
                float paintVis = exterior;
                if (_SurfBodyArea.x > 1.5)
                {
                    paintVis = step(0.5, i.paintMask);
                    exterior = max(exterior, paintVis); // the whole body-colour skin also takes dirt, foam and water
                }
                else if (_SurfBodyArea.x > 0.5)
                {
                    float vv = i.uv.y - floor(i.uv.y - 1e-4); // wrap tiling, keep v = 1 at the top
                    paintVis = step(_SurfBodyArea.y, vv);
                }
                if (exterior <= 0.001 && paintVis <= 0.001) return 0;

                float3 n = normalize(i.normalWS);
                Light mainLight = GetMainLight();
                float3 lighting = mainLight.color * saturate(dot(n, mainLight.direction)) + SampleSH(n);

                float3 c = 0;
                float a = 0;

                float3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                float3 h = normalize(mainLight.direction + v);

                // 0. bare metal where the sander went through the factory paint: steel grey, sanding swirls,
                //    a sharp highlight, and a slightly feathered edge where the paint layers were cut.
                float uncovered = 1.0 - saturate(_SurfWrapped);

                // lights (headlights, tail lights, indicators) share the panel's mesh: no paint, no bare metal on them
                float3 glow = SAMPLE_TEXTURE2D(_SurfLightMap, sampler_SurfLightMap, i.uv).rgb;
                float paintable = _SurfPaintable * paintVis * (1.0 - saturate(max(glow.r, max(glow.g, glow.b)) * 4.0));
                float metal = saturate(s.a * 1.6 - 0.15) * paintable * uncovered;
                if (metal > 0.001)
                {
                    float swirl = Noise(i.positionOS * 160.0) * 0.6 + Noise(i.positionOS * 45.0) * 0.4;
                    float3 steel = lerp(float3(0.48, 0.49, 0.51), float3(0.7, 0.71, 0.73), swirl);
                    float3 metalLit = steel * (lighting * 0.7 + 0.15) + mainLight.color * pow(saturate(dot(n, h)), 40.0) * 0.6;
                    // feathered rim: primer-grey ring around the metal (paint layers cut through)
                    float rim = saturate(s.a * 4.0) * (1.0 - metal);
                    Over(c, a, float3(0.36, 0.36, 0.35) * lighting, rim * 0.85 * paintable * uncovered);
                    Over(c, a, metalLit, metal);
                }

                // 1. sprayed paint (opaque-ish, lit like a matte coat)
                float paintA = saturate(p.a) * paintable * (1.0 - saturate(_SurfWrapped));
                Over(c, a, p.rgb * lighting, paintA);

                // 2. dirt: blotchy grime
                float grime = Noise(i.positionOS * 22.0) * 0.6 + Noise(i.positionOS * 70.0) * 0.4;
                float dirtA = saturate(s.r * 1.2 * (0.55 + 0.6 * grime)) * _SurfDirtColor.a * exterior;
                dirtA *= 1.0 - paintA;   // fresh paint covers the grime (painted parts only)
                Over(c, a, _SurfDirtColor.rgb * lighting, dirtA);

                // 3. wet: darkens what's under it + a glossy highlight
                float wet = saturate(s.b) * exterior;
                Over(c, a, float3(0, 0, 0), wet * 0.22);
                c += mainLight.color * pow(saturate(dot(n, h)), 80.0) * wet * 0.6;

                // 4. foam: thick white bubbles
                float bubbles = Noise(i.positionOS * 55.0) * 0.65 + Noise(i.positionOS * 150.0) * 0.35;
                float foamA = saturate(s.g * 1.6 - (1.0 - bubbles) * 0.5) * exterior;
                Over(c, a, _SurfFoamColor.rgb * (lighting * 0.75 + 0.25), foamA);

                // 5. UV light: sprayed paint is a repaint, so it fluoresces inside the beam
                //    (same beam maths as CarExpertUVFluorescence). Dirt and foam on top block it.
                if (_CE_UVLightPos.w > 0.5 && paintA > 0.001)
                {
                    float3 toSurface = i.positionWS - _CE_UVLightPos.xyz;
                    float dist = length(toSurface);
                    float3 dir = toSurface / max(dist, 1e-4);
                    float cone = smoothstep(_CE_UVLightParams.y, _CE_UVLightParams.z, dot(dir, _CE_UVLightDir.xyz));
                    float r = saturate(dist / max(_CE_UVLightParams.x, 1e-3));
                    float rangeAtt = (1.0 - r * r); rangeAtt *= rangeAtt;
                    float facing = saturate(dot(n, -dir));
                    float beam = cone * rangeAtt * (0.2 + 0.8 * facing) * _CE_UVLightParams.w;

                    float mottling = lerp(0.8, 1.0, Noise(i.positionOS * 18.0));
                    float covered = (1.0 - dirtA) * (1.0 - foamA);
                    c += _CE_UVRepaintColor.rgb * (_CE_UVSprayedPaint * paintA * covered * beam * mottling);
                }

                return half4(c, a); // dirt, wet and foam are already limited to the outer skin
            }
            ENDHLSL
        }
    }
}
