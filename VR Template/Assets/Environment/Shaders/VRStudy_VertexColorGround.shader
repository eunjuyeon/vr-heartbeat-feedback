Shader "Custom/VRStudy/VertexColorGround"
{
    Properties
    {
        _MainTex ("Detail Texture", 2D) = "gray" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0.0, 2.0)) = 0.7
        _Color ("Tint Color", Color) = (1, 1, 1, 1)
        _DetailStrength ("Detail Strength", Range(0.0, 1.0)) = 0.35
        _Glossiness ("Smoothness", Range(0.0, 1.0)) = 0.05
        _Metallic ("Metallic", Range(0.0, 1.0)) = 0.0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "IgnoreProjector"="True" }
        LOD 200

        CGPROGRAM
        // Mobile VR (Quest 3S): Lambert + single normal tap (keeps dual-frequency albedo detail to avoid tiling).
        #pragma surface surf Lambert noforwardadd nolightmap nodynlightmap nodirlightmap novertexlights
        #pragma multi_compile_instancing
        #pragma target 3.0

        sampler2D _MainTex;
        sampler2D _BumpMap;
        half _BumpScale;
        fixed4 _Color;
        half _DetailStrength;

        struct Input
        {
            float2 uv_MainTex;
            fixed4 color : COLOR;
        };

        void surf(Input IN, inout SurfaceOutput o)
        {
            float2 macroUv = IN.uv_MainTex * 0.13 + float2(0.37, 0.21);
            fixed3 microTex = tex2D(_MainTex, IN.uv_MainTex).rgb;
            fixed3 macroTex = tex2D(_MainTex, macroUv).rgb;
            fixed3 combinedTex = microTex * 0.62h + macroTex * 0.38h;
            fixed3 detail = lerp(fixed3(1.0, 1.0, 1.0), combinedTex * 2.0h, _DetailStrength);

            half3 nMicro = UnpackNormal(tex2D(_BumpMap, IN.uv_MainTex));
            nMicro.xy *= _BumpScale;
            o.Normal = normalize(nMicro);

            o.Albedo = IN.color.rgb * _Color.rgb * detail;
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Mobile/Diffuse"
}
