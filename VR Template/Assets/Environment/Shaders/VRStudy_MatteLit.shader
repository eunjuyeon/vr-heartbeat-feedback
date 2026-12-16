Shader "Custom/VRStudy/MatteLit"
{
    Properties
    {
        _Color ("Tint Color", Color) = (1, 1, 1, 1)
        _MainTex ("Albedo (RGB)", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0.0, 2.0)) = 0.85
        _Glossiness ("Smoothness", Range(0.0, 1.0)) = 0.10
        _Metallic ("Metallic", Range(0.0, 1.0)) = 0.0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "IgnoreProjector"="True" }
        LOD 200

        CGPROGRAM
        // Mobile VR (Quest 3S): Lightweight instanced Lambert + optional normal map for matte bark, rocks, wood & avatar.
        // Replaces Unity's heavy Standard PBR shader on 320+ opaque renderers (eliminating GGX specular & reflection probe fetches).
        #pragma surface surf Lambert noforwardadd nolightmap nodynlightmap nodirlightmap novertexlights
        #pragma shader_feature_local _NORMALMAP
        #pragma multi_compile_instancing
        #pragma target 3.0

        sampler2D _MainTex;
        #ifdef _NORMALMAP
        sampler2D _BumpMap;
        half _BumpScale;
        #endif
        fixed4 _Color;

        struct Input
        {
            float2 uv_MainTex;
        };

        void surf(Input IN, inout SurfaceOutput o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            #ifdef _NORMALMAP
            half3 n = UnpackNormal(tex2D(_BumpMap, IN.uv_MainTex));
            n.xy *= _BumpScale;
            o.Normal = normalize(n);
            #endif
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Mobile/Diffuse"
}
