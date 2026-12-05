Shader "Custom/VRStudy/RealisticFoliageCutout"
{
    Properties
    {
        _MainTex ("Leaf Sprig RGBA", 2D) = "white" {}
        _Color ("Tint Color", Color) = (1, 1, 1, 1)
        _Cutoff ("Alpha Cutoff", Range(0.0, 1.0)) = 0.42
        _Glossiness ("Smoothness", Range(0.0, 1.0)) = 0.08
        _Metallic ("Metallic", Range(0.0, 1.0)) = 0.0
        _WindSpeed ("Wind Speed", Float) = 1.3
        _WindStrength ("Wind Strength", Float) = 0.065
        _TranslucencyColor ("Translucency Color", Color) = (0.55, 0.76, 0.24, 1.0)
        _TranslucencyStrength ("Translucency Strength", Range(0.0, 0.4)) = 0.09
    }
    SubShader
    {
        Tags
        {
            "Queue"="AlphaTest"
            "RenderType"="TransparentCutout"
            "IgnoreProjector"="True"
        }
        LOD 200
        Cull Off

        CGPROGRAM
        #pragma surface surf Standard alphatest:_Cutoff fullforwardshadows vertex:vert addshadow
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
            float3 viewDir;
        };

        void vert(inout appdata_full v)
        {
            float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
            float sway = v.color.a;
            float phase = _Time.y * _WindSpeed + worldPos.x * 0.45 + worldPos.z * 0.35;
            float primary = sin(phase) + 0.35 * sin(phase * 2.15 + worldPos.y * 0.60);
            float crossBreeze = cos(phase * 0.85 + 1.1) + 0.25 * sin(phase * 1.9 - worldPos.y * 0.50);

            v.vertex.x += primary * _WindStrength * sway;
            v.vertex.z += crossBreeze * _WindStrength * 0.75 * sway;
        }

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 tex = tex2D(_MainTex, IN.uv_MainTex);
            fixed3 albedo = tex.rgb * IN.color.rgb * _Color.rgb;
            float backLight = pow(saturate(dot(-_WorldSpaceLightPos0.xyz, normalize(IN.viewDir))), 3.0);
            o.Albedo = albedo;
            o.Emission = albedo * _TranslucencyColor.rgb * (_TranslucencyStrength * (0.65 + 1.45 * backLight));
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = tex.a;
        }
        ENDCG
    }
    FallBack "Transparent/Cutout/Diffuse"
}
