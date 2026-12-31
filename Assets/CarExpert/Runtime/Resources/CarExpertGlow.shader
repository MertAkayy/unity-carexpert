// Adds light on top of what is behind it: stars, the moon and the lamps of vehicles (DayCycle, TownLights).
Shader "Hidden/CarExpert/Glow"
{
    Properties
    {
        [HDR] _Color ("Color", Color) = (1,1,1,1)
        _Edge ("Soft edge", Range(0.01, 1)) = 0.3
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Blend One One
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Edge;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.uv * 2.0 - 1.0;
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                half a = 1.0 - smoothstep(1.0 - _Edge, 1.0, length(i.uv));
                return half4(_Color.rgb * i.color.rgb * a, 1);
            }
            ENDHLSL
        }
    }
}
