Shader "Custom/VRStudy/CrispFont"
{
    Properties
    {
        _MainTex ("Font Texture", 2D) = "white" {}
        _Color ("Text Color", Color) = (1, 1, 1, 1)
        _ContrastGamma ("Edge Weight", Range(0.6, 1.2)) = 0.86
    }

    SubShader
    {
        Tags
        {
            "Queue"="Transparent+50"
            "IgnoreProjector"="True"
            "RenderType"="Transparent"
            "PreviewType"="Plane"
        }

        Lighting Off
        Cull Off
        ZTest LEqual
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata_t
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _MainTex_TexelSize;
            fixed4 _Color;
            float _ContrastGamma;

            v2f vert(appdata_t v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.vertex = UnityObjectToClipPos(v.vertex);
                o.color = v.color * _Color;
                o.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float2 uv = i.texcoord;
                float2 dx = ddx(uv);
                float2 dy = ddy(uv);

                // Clamp footprint if upscaling so native-res text stays razor-sharp,
                // while downscaled text integrates across the full pixel footprint (zero dropped stems).
                float2 texelsPerPixel = float2(
                    length(float2(dx.x, dy.x)) * _MainTex_TexelSize.z,
                    length(float2(dx.y, dy.y)) * _MainTex_TexelSize.w
                );
                float maxScale = max(texelsPerPixel.x, texelsPerPixel.y);
                float spread = maxScale > 1.05 ? 1.15 : 0.30;

                float2 sx = dx * spread;
                float2 sy = dy * spread;

                // 4x4 stratified supersampling across the screen-space pixel footprint
                float alphaSum = 0.0;
                const float offsets[4] = { -0.375, -0.125, 0.125, 0.375 };

                [unroll]
                for (int yIdx = 0; yIdx < 4; yIdx++)
                {
                    float oy = offsets[yIdx];
                    [unroll]
                    for (int xIdx = 0; xIdx < 4; xIdx++)
                    {
                        float ox = offsets[xIdx];
                        alphaSum += tex2D(_MainTex, uv + sx * ox + sy * oy).a;
                    }
                }

                float alpha = saturate(alphaSum * (1.0 / 16.0));
                alpha = pow(saturate(alpha * 1.04), _ContrastGamma);

                fixed4 col = i.color;
                col.a *= alpha;
                return col;
            }
            ENDCG
        }
    }
}
