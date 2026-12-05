Shader "Custom/VRStudy/SunShaft"
{
    Properties
    {
        _Color ("Shaft Color", Color) = (1.0, 0.96, 0.82, 0.08)
        _EdgeFade ("Edge Fade Power", Range(0.5, 6.0)) = 2.2
        _ShimmerSpeed ("Shimmer Speed", Float) = 0.45
    }
    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "RenderType"="Transparent"
            "IgnoreProjector"="True"
        }
        Blend SrcAlpha One
        ZWrite Off
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _Color;
            float _EdgeFade;
            float _ShimmerSpeed;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float3 viewDir : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.viewDir = _WorldSpaceCameraPos - worldPos;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float vFade = smoothstep(0.0, 0.25, i.uv.y) * (1.0 - smoothstep(0.15, 1.0, i.uv.y));
                float ndotv = abs(dot(normalize(i.worldNormal), normalize(i.viewDir)));
                float fresnel = pow(saturate(ndotv), _EdgeFade);
                float shimmer = 0.9 + 0.1 * sin(_Time.y * _ShimmerSpeed + i.uv.x * 6.2831853);

                fixed4 col = _Color;
                col.a *= vFade * fresnel * shimmer;
                return col;
            }
            ENDCG
        }
    }
}
