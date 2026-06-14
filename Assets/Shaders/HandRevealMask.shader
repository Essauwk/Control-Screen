Shader "Custom/HandRevealMask"
{
    // Photo layer shader.
    // Samples _MaskTex (the baked hand-shape RT):
    //   bright pixels  → photo becomes transparent → video shows through
    //   dark pixels    → photo is fully opaque
    Properties
    {
        _MainTex     ("Photo Texture", 2D)    = "white" {}
        _MaskTex     ("Mask RT",       2D)    = "black" {}
        _EdgeSoftness("Edge Softness", Range(0.001, 0.15)) = 0.03
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex   vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv     : TEXCOORD0;
                float4 color  : COLOR;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv     : TEXCOORD0;
                float4 color  : COLOR;
            };

            sampler2D _MainTex;
            float4    _MainTex_ST;
            sampler2D _MaskTex;
            float     _EdgeSoftness;

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv     = TRANSFORM_TEX(v.uv, _MainTex);
                o.color  = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 col = tex2D(_MainTex, i.uv) * i.color;

                // Sample the mask RT (white = reveal video, black = show photo)
                float maskVal = tex2D(_MaskTex, i.uv).r;

                // Smooth the edge slightly
                float reveal = smoothstep(0.3 - _EdgeSoftness, 0.3 + _EdgeSoftness, maskVal);

                // Where reveal=1 → photo transparent → video shows through
                col.a = col.a * (1.0 - reveal);

                return col;
            }
            ENDCG
        }
    }

    FallBack "Transparent/VertexLit"
}
