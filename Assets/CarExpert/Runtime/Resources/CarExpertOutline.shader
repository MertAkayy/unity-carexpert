// Step 2 of the selection outline: draws a slightly enlarged copy of the object in a flat color,
// only where the mask did NOT mark the object -> a clean ring around the silhouette.
//
// Vertices are pushed away from the mesh center (not along normals), so low-poly / flat-shaded
// meshes with split normals don't get gaps at their corners. Width is in screen pixels.
Shader "CarExpert/Outline"
{
    Properties
    {
        _OutlineColor ("Outline Color", Color) = (1, 0.75, 0.1, 1)
        _OutlineWidth ("Outline Width (pixels)", Range(0.5, 20)) = 6
        _CenterOS     ("Mesh Center (object space, set by script)", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+101" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off
            ZTest Always
            Cull Off

            Stencil
            {
                Ref 128
                ReadMask 128
                Comp NotEqual
            }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4  _OutlineColor;
                float  _OutlineWidth;
                float4 _CenterOS;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings   { float4 positionCS : SV_POSITION; };

            Varyings vert (Attributes v)
            {
                Varyings o;
                float3 dirOS = v.positionOS.xyz - _CenterOS.xyz;
                if (dot(dirOS, dirOS) < 1e-8) dirOS = v.normalOS;

                float4 positionCS = TransformObjectToHClip(v.positionOS.xyz);
                float3 dirWS = TransformObjectToWorldDir(dirOS);
                float2 dirCS = TransformWorldToHClipDir(dirWS).xy;
                float len = length(dirCS);
                if (len > 1e-6)
                {
                    float2 pixelToClip = 2.0 / _ScreenParams.xy;
                    positionCS.xy += (dirCS / len) * _OutlineWidth * pixelToClip * positionCS.w;
                }
                o.positionCS = positionCS;
                return o;
            }

            half4 frag (Varyings i) : SV_Target { return _OutlineColor; }
            ENDHLSL
        }
    }
}
