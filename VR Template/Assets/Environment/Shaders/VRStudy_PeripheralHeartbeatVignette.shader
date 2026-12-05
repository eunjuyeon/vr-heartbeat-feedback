Shader "Custom/VRStudy/PeripheralHeartbeatVignette"
{
    Properties
    {
        _InnerColor ("Arterial Inner Pulse Color", Color) = (0.86, 0.12, 0.16, 1.0)
        _OuterColor ("Venous Outer Rim Color", Color) = (0.48, 0.04, 0.07, 1.0)
        _PulseAmount ("Current Normalized Pulse", Range(0.0, 1.0)) = 0.0
        _SystolicWave ("Outward Systolic Ripple Phase", Range(0.0, 1.0)) = 0.0
        _Visibility ("Master Fade Visibility", Range(0.0, 1.0)) = 0.0
        _BaseRestAlpha ("Diastolic Rest Rim Alpha", Range(0.0, 0.30)) = 0.045
        _PeakAlpha ("Systolic Peak Rim Alpha", Range(0.0, 0.85)) = 0.50
        _InnerRadius ("Clear Central FOV Radius", Range(0.40, 0.95)) = 0.65
        _OuterRadius ("Outer Vignette Radius", Range(0.85, 1.45)) = 1.12
        _PulseInwardReach ("Beat Inward Expansion", Range(0.0, 0.22)) = 0.105
        _OrganicNoiseAmount ("Organic Vascular Undulation", Range(0.0, 0.35)) = 0.14
        _AspectCompensation ("Elliptical FOV Shape", Range(0.6, 1.2)) = 0.86
    }
    SubShader
    {
        Tags
        {
            "Queue"="Overlay+10"
            "RenderType"="Transparent"
            "IgnoreProjector"="True"
        }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _InnerColor;
            fixed4 _OuterColor;
            float _PulseAmount;
            float _SystolicWave;
            float _Visibility;
            float _BaseRestAlpha;
            float _PeakAlpha;
            float _InnerRadius;
            float _OuterRadius;
            float _PulseInwardReach;
            float _OrganicNoiseAmount;
            float _AspectCompensation;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // Clip-space full-screen quad centered identically per VR eye (zero binocular rivalry)
                o.pos = float4(v.vertex.xy * 2.0, 0.0, 1.0);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                if (_Visibility <= 0.001)
                {
                    return fixed4(0.0, 0.0, 0.0, 0.0);
                }

                float2 p = i.uv * 2.0 - 1.0;
                float2 pScaled = float2(p.x * _AspectCompensation, p.y);
                float r = length(pScaled);

                // Subtle low-frequency organic vascular undulation around the periphery
                float theta = atan2(pScaled.y, pScaled.x);
                float tDrift = _Time.y * 0.35;
                float undulation =
                    0.50 * sin(theta * 3.0 + tDrift) +
                    0.32 * cos(theta * 5.0 - tDrift * 0.7) +
                    0.18 * sin(theta * 7.0 + tDrift * 1.3);
                float rEff = r + undulation * (_OrganicNoiseAmount * 0.045);

                // Dynamic inner boundary breathes gently inward during systolic ejection
                float dynInner = _InnerRadius - _PulseInwardReach * _PulseAmount;
                float rawMask = smoothstep(dynInner, max(dynInner + 0.08, _OuterRadius), rEff);
                float radialMask = pow(rawMask, 1.45);

                // Strict central clear-zone guarantee (zero tint inside dynInner)
                if (radialMask <= 0.0001)
                {
                    return fixed4(0.0, 0.0, 0.0, 0.0);
                }

                // Subtle systolic blood-flow shimmer near the feathered perimeter
                float waveRadius = lerp(dynInner + 0.14, _OuterRadius * 0.95, 1.0 - _SystolicWave);
                float waveRing = exp(-pow((rEff - waveRadius) / 0.18, 2.0)) * _SystolicWave * 0.24 * rawMask;

                float colorBlend = smoothstep(0.20, 0.95, radialMask);
                fixed3 rgb = lerp(_InnerColor.rgb, _OuterColor.rgb, colorBlend);
                rgb += _InnerColor.rgb * (waveRing * 0.55);

                float pulseAlpha = lerp(_BaseRestAlpha, _PeakAlpha, _PulseAmount);
                float alpha = saturate((radialMask * pulseAlpha + waveRing * 0.40) * _Visibility);
                alpha = min(alpha, 0.76);

                return fixed4(rgb, alpha);
            }
            ENDCG
        }
    }
}
