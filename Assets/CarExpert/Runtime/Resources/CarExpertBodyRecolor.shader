// Copies a car texture atlas with its body-colour area replaced (CarBodyColor).
// Polygon Street Racer atlases: the whole top half (v >= _BodyStart) is the flat body colour; lights, trim,
// interiors and plates are all in the bottom half, so they are copied unchanged.
Shader "Hidden/CarExpert/BodyRecolor"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
    }

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _BodyColor;   // linear
            float _BodyStart;

            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            v2f vert (appdata_img v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float4 c = tex2Dlod(_MainTex, float4(i.uv, 0, 0));
                if (i.uv.y >= _BodyStart) c.rgb = _BodyColor.rgb;
                return c;
            }
            ENDHLSL
        }
    }
}
