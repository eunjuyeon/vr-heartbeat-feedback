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
        Tags { "RenderType"="Opaque" "IgnoreProjector"="True" }
        LOD 200
        Cull Off

        CGPROGRAM
        // Mobile VR (Quest 3S): Pure diffuse Lambert with single directional sun eliminates PBR GGX/IBL cost on grass blades.
        #pragma surface surf Lambert vertex:vert noforwardadd nolightmap nodynlightmap nodirlightmap novertexlights
        #pragma multi_compile_instancing
        #pragma target 3.0

        fixed4 _Color;
        half _WindSpeed;
        half _WindStrength;
        half _SubsurfaceStrength;

        struct Input
        {
            fixed4 color : COLOR;
        };

        void vert(inout appdata_full v)
        {
            float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
            half sway = v.color.a;
            float phase = _Time.y * _WindSpeed + worldPos.x * 0.55 + worldPos.z * 0.45;
            half gust = sin(phase) + 0.35h * sin(phase * 2.1 + worldPos.z * 0.8);
            half crossGust = cos(phase * 0.85 + 1.1);

            v.vertex.x += gust * _WindStrength * sway;
            v.vertex.z += crossGust * _WindStrength * 0.7h * sway;
            v.normal = float3(0.0, 1.0, 0.0);
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            fixed3 col = IN.color.rgb * _Color.rgb;
            o.Albedo = col;
            o.Emission = col * _SubsurfaceStrength;
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Mobile/Diffuse"
}
