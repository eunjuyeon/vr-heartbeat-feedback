Shader "Custom/VRStudy/SunlitFoliage"
{
    Properties
    {
        _Color ("Tint Color", Color) = (1, 1, 1, 1)
        _MainTex ("Texture", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0.0, 1.0)) = 0.10
        _Metallic ("Metallic", Range(0.0, 1.0)) = 0.0
        _WindSpeed ("Wind Speed", Float) = 1.3
        _WindStrength ("Wind Strength", Float) = 0.06
        _TranslucencyColor ("Translucency Color", Color) = (0.55, 0.78, 0.28, 1.0)
        _TranslucencyStrength ("Translucency Strength", Range(0.0, 0.5)) = 0.14
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert addshadow
        #pragma multi_compile_instancing
        #pragma target 3.0

        sampler2D _MainTex;
        fixed4 _Color;
        half _Glossiness;
        half _Metallic;
        float _WindSpeed;
        float _WindStrength;
        fixed4 _TranslucencyColor;
        half _TranslucencyStrength;

        struct Input
        {
            float2 uv_MainTex;
            float4 color : COLOR;
        };

        void vert(inout appdata_full v)
        {
            float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
            float sway = v.color.a;
            float phase = _Time.y * _WindSpeed + worldPos.x * 0.4 + worldPos.z * 0.3;
            float primary = sin(phase);
            float secondary = sin(phase * 2.17 + worldPos.y * 0.65) * 0.35;
            float crossBreeze = cos(phase * 0.83 + 1.15) + sin(phase * 1.85 - worldPos.y * 0.5) * 0.30;

            v.vertex.x += (primary + secondary) * _WindStrength * sway;
            v.vertex.z += crossBreeze * _WindStrength * 0.75 * sway;
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed3 tex = tex2D(_MainTex, IN.uv_MainTex).rgb;
            fixed3 baseCol = IN.color.rgb * _Color.rgb * tex;
            o.Albedo = baseCol;
            o.Emission = IN.color.rgb * _TranslucencyColor.rgb * _TranslucencyStrength;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
