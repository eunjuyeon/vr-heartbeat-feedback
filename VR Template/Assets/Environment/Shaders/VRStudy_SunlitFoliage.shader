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
        Tags { "RenderType"="Opaque" "IgnoreProjector"="True" }
        LOD 200

        CGPROGRAM
        // Mobile VR (Quest 3S): Lightweight Lambert diffuse + translucency emission for shrubs.
        #pragma surface surf Lambert vertex:vert addshadow noforwardadd nolightmap nodynlightmap nodirlightmap novertexlights
        #pragma multi_compile_instancing
        #pragma target 3.0

        sampler2D _MainTex;
        fixed4 _Color;
        half _WindSpeed;
        half _WindStrength;
        fixed4 _TranslucencyColor;
        half _TranslucencyStrength;

        struct Input
        {
            float2 uv_MainTex;
            fixed4 color : COLOR;
        };

        void vert(inout appdata_full v)
        {
            float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
            half sway = v.color.a;
            float phase = _Time.y * _WindSpeed + worldPos.x * 0.4 + worldPos.z * 0.3;
            half primary = sin(phase) + 0.35h * sin(phase * 2.17 + worldPos.y * 0.65);
            half crossBreeze = cos(phase * 0.83 + 1.15);

            v.vertex.x += primary * _WindStrength * sway;
            v.vertex.z += crossBreeze * _WindStrength * 0.75h * sway;
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            fixed3 tex = tex2D(_MainTex, IN.uv_MainTex).rgb;
            o.Albedo = IN.color.rgb * _Color.rgb * tex;
            o.Emission = IN.color.rgb * _TranslucencyColor.rgb * _TranslucencyStrength;
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Mobile/Diffuse"
}
