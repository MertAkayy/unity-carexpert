// Window tint film (see CarFilms): multiplies what is seen through the glass, from outside and from inside.
// _TintAmount.x = light transmission at full tint (0.05 limo .. 0.7 light), y = how much is applied (fade in / out).
Shader "CarExpert/WindowTint"
{
    Properties { }

    SubShader
    {
        // After the glass and the UV glow, so it darkens everything seen through the window.
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+40" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "WindowTint"
            Tags { "LightMode" = "UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float4 _TintAmount;

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                // slightly cool smoked film
                float3 film = _TintAmount.x * float3(0.9, 0.95, 1.0);
                return half4(lerp(float3(1, 1, 1), film, saturate(_TintAmount.y)), 1);
            }
            ENDHLSL
        }
    }
}
