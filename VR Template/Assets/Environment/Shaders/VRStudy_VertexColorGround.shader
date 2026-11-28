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
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma multi_compile_instancing
        #pragma target 3.0

        sampler2D _MainTex;
        sampler2D _BumpMap;
        half _BumpScale;
        fixed4 _Color;
        half _DetailStrength;
        half _Glossiness;
        half _Metallic;

        struct Input
        {
            float2 uv_MainTex;
            float4 color : COLOR;
        };

        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            float2 macroUv = IN.uv_MainTex * 0.13 + float2(0.37, 0.21);
            fixed3 microTex = tex2D(_MainTex, IN.uv_MainTex).rgb;
            fixed3 macroTex = tex2D(_MainTex, macroUv).rgb;
            fixed3 combinedTex = microTex * 0.62 + macroTex * 0.38;
            fixed3 detail = lerp(fixed3(1.0, 1.0, 1.0), combinedTex * 2.0, _DetailStrength);

            half3 nMicro = UnpackNormal(tex2D(_BumpMap, IN.uv_MainTex));
            half3 nMacro = UnpackNormal(tex2D(_BumpMap, macroUv));
            half3 n = half3((nMicro.xy + nMacro.xy * 0.45) * _BumpScale, nMicro.z);
            o.Normal = normalize(n);

            o.Albedo = IN.color.rgb * _Color.rgb * detail;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
