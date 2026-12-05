Shader "Custom/VRStudy/GrassBlades"
{
    Properties
    {
        _Color ("Tint Color", Color) = (1, 1, 1, 1)
        _Glossiness ("Smoothness", Range(0.0, 1.0)) = 0.04
        _Metallic ("Metallic", Range(0.0, 1.0)) = 0.0
        _WindSpeed ("Wind Speed", Float) = 1.65
        _WindStrength ("Wind Strength", Float) = 0.085
        _SubsurfaceStrength ("Subsurface Warmth", Range(0.0, 0.3)) = 0.05
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200
        Cull Off

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert
        #pragma multi_compile_instancing
        #pragma target 3.0

        fixed4 _Color;
        half _Glossiness;
        half _Metallic;
        float _WindSpeed;
        float _WindStrength;
        half _SubsurfaceStrength;

        struct Input
        {
            float4 color : COLOR;
        };

        void vert(inout appdata_full v)
        {
            float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
            float sway = v.color.a;
            float phase = _Time.y * _WindSpeed + worldPos.x * 0.55 + worldPos.z * 0.45;
            float gust = sin(phase) + 0.35 * sin(phase * 2.1 + worldPos.z * 0.8);
            float crossGust = cos(phase * 0.85 + 1.1);

            v.vertex.x += gust * _WindStrength * sway;
            v.vertex.z += crossGust * _WindStrength * 0.7 * sway;
            v.normal = float3(0.0, 1.0, 0.0);
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed3 col = IN.color.rgb * _Color.rgb;
            o.Albedo = col;
            o.Emission = col * _SubsurfaceStrength;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
