// Tint laid over an item while the player moves it (PlayerPlacer): green = fits, red = doesn't.
// Added as an extra material slot via RendererOverlays; _GhostColor comes from a MaterialPropertyBlock.
// A soft fill plus a brighter rim, and a faint copy through anything in front so the item isn't lost behind things.
Shader "CarExpert/PlacementGhost"
{
    Properties
    {
        _GhostColor ("Color", Color) = (0.25, 1, 0.35, 0.4)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+30" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _GhostColor;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 normalWS   : TEXCOORD0;
            float3 viewWS     : TEXCOORD1;
        };

        Varyings vert (Attributes v)
        {
            Varyings o;
            float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
            o.positionCS = TransformWorldToHClip(positionWS);
            o.normalWS = TransformObjectToWorldNormal(v.normalOS);
            o.viewWS = GetWorldSpaceViewDir(positionWS);
            return o;
        }

        half Rim (Varyings i)
        {
            float3 n = normalize(i.normalWS);
            float3 v = normalize(i.viewWS);
            return pow(1.0 - saturate(abs(dot(n, v))), 2.0);
        }
        ENDHLSL

        // hidden behind something: faint
        Pass
        {
            Name "GhostHidden"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Greater
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag (Varyings i) : SV_Target
            {
                return half4(_GhostColor.rgb, _GhostColor.a * (0.25 + 0.35 * Rim(i)));
            }
            ENDHLSL
        }

        // visible: tint + rim
        Pass
        {
            Name "Ghost"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            half4 frag (Varyings i) : SV_Target
            {
                half rim = Rim(i);
                half a = saturate(_GhostColor.a * (0.7 + 1.2 * rim));
                return half4(lerp(_GhostColor.rgb, 1.0.xxx, rim * 0.35), a);
            }
            ENDHLSL
        }
    }
}
