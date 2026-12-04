Shader "Custom/VRStudy/PeripheralHeartbeatVignette"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _PulseAmount ("Current Normalized Pulse", Range(0.0, 1.0)) = 0.0
        _SystolicWave ("Outward Systolic Ripple Phase", Range(0.0, 1.0)) = 0.0
        _Visibility ("Master Fade Visibility", Range(0.0, 1.0)) = 0.0

        _RestBlurStrength ("Diastolic Rest Blur", Range(0.0, 0.35)) = 0.06
        _PeakBlurStrength ("Systolic Peak Blur", Range(0.0, 1.0)) = 0.90
        _BlurSpreadScale ("Optical Blur Spread Scale", Range(0.5, 1.8)) = 1.0

        _RestDarkening ("Diastolic Rest Darkening", Range(0.0, 0.20)) = 0.02
        _PeakDarkening ("Systolic Peak Darkening", Range(0.0, 0.60)) = 0.22

        _RestDesaturation ("Diastolic Rest Desaturation", Range(0.0, 0.20)) = 0.01
        _PeakDesaturation ("Systolic Peak Desaturation", Range(0.0, 0.60)) = 0.18

        _InnerRadius ("Clear Central FOV Radius", Range(0.40, 0.90)) = 0.62
        _OuterRadius ("Outer Periphery Radius", Range(0.85, 1.45)) = 1.16
        _PulseInwardReach ("Beat Inward Expansion", Range(0.0, 0.22)) = 0.09
        _OrganicNoiseAmount ("Organic Contour Undulation", Range(0.0, 0.35)) = 0.14
        _AspectCompensation ("Elliptical FOV Shape", Range(0.6, 1.2)) = 0.86
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    UNITY_DECLARE_SCREENSPACE_TEXTURE(_MainTex);
    UNITY_DECLARE_SCREENSPACE_TEXTURE(_BlurTexNear);
    UNITY_DECLARE_SCREENSPACE_TEXTURE(_BlurTexMid);
    UNITY_DECLARE_SCREENSPACE_TEXTURE(_BlurTexFar);

    float4 _MainTex_TexelSize;

    float _PulseAmount;
    float _SystolicWave;
    float _Visibility;

    float _RestBlurStrength;
    float _PeakBlurStrength;
    float _BlurSpreadScale;

    float _RestDarkening;
    float _PeakDarkening;

    float _RestDesaturation;
    float _PeakDesaturation;

    float _InnerRadius;
    float _OuterRadius;
    float _PulseInwardReach;
    float _OrganicNoiseAmount;
    float _AspectCompensation;

    // Clamp UV before stereo eye transform so blur taps never bleed across eye splits or texture wrap edges.
    #define SAMPLE_EYE(tex, uv) UNITY_SAMPLE_SCREENSPACE_TEXTURE(tex, UnityStereoTransformScreenSpaceTex(saturate(uv)))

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
        o.pos = UnityObjectToClipPos(v.vertex);
        o.uv = v.uv;
        return o;
    }

    fixed4 SampleKawase4(float2 uv, float offsetMult)
    {
        float2 d = _MainTex_TexelSize.xy * (offsetMult * _BlurSpreadScale);
        fixed4 c = 0;
        c += SAMPLE_EYE(_MainTex, uv + float2( d.x,  d.y));
        c += SAMPLE_EYE(_MainTex, uv + float2(-d.x,  d.y));
        c += SAMPLE_EYE(_MainTex, uv + float2( d.x, -d.y));
        c += SAMPLE_EYE(_MainTex, uv + float2(-d.x, -d.y));
        return c * 0.25;
    }

    fixed4 SampleSoftTent9(float2 uv, float cardinalMult, float diagMult)
    {
        float2 t = _MainTex_TexelSize.xy * _BlurSpreadScale;
        float2 cOff = t * cardinalMult;
        float2 dOff = t * diagMult;

        fixed4 sum = SAMPLE_EYE(_MainTex, uv) * 0.20;

        sum += SAMPLE_EYE(_MainTex, uv + float2( cOff.x, 0.0)) * 0.12;
        sum += SAMPLE_EYE(_MainTex, uv + float2(-cOff.x, 0.0)) * 0.12;
        sum += SAMPLE_EYE(_MainTex, uv + float2(0.0,  cOff.y)) * 0.12;
        sum += SAMPLE_EYE(_MainTex, uv + float2(0.0, -cOff.y)) * 0.12;

        sum += SAMPLE_EYE(_MainTex, uv + float2( dOff.x,  dOff.y)) * 0.08;
        sum += SAMPLE_EYE(_MainTex, uv + float2(-dOff.x,  dOff.y)) * 0.08;
        sum += SAMPLE_EYE(_MainTex, uv + float2( dOff.x, -dOff.y)) * 0.08;
        sum += SAMPLE_EYE(_MainTex, uv + float2(-dOff.x, -dOff.y)) * 0.08;

        return sum;
    }

    fixed4 fragKawase1(v2f i) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
        return SampleKawase4(i.uv, 1.0);
    }

    fixed4 fragKawase2(v2f i) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
        return SampleKawase4(i.uv, 1.5);
    }

    fixed4 fragTentQuarter(v2f i) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
        return SampleSoftTent9(i.uv, 1.5, 2.1);
    }

    fixed4 fragTentEighth(v2f i) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
        return SampleSoftTent9(i.uv, 1.8, 2.5);
    }

    fixed4 fragComposite(v2f i) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

        fixed4 sharp = SAMPLE_EYE(_MainTex, i.uv);
        if (_Visibility <= 0.001)
        {
            return sharp;
        }

        float2 p = i.uv * 2.0 - 1.0;
        float2 pScaled = float2(p.x * _AspectCompensation, p.y);
        float r = length(pScaled);

        float theta = atan2(pScaled.y, pScaled.x);
        float tDrift = _Time.y * 0.35;
        float undulation =
            0.50 * sin(theta * 3.0 + tDrift) +
            0.32 * cos(theta * 5.0 - tDrift * 0.7) +
            0.18 * sin(theta * 7.0 + tDrift * 1.3);
        float rEff = r + undulation * (_OrganicNoiseAmount * 0.045);

        float dynInner = _InnerRadius - _PulseInwardReach * _PulseAmount;
        float rawMask = smoothstep(dynInner, max(dynInner + 0.12, _OuterRadius), rEff);

        // Strict central clear-zone guarantee (100% sharp pass-through inside dynInner)
        if (rawMask <= 0.0001)
        {
            return sharp;
        }

        float waveMod = 1.0 + _SystolicWave * 0.06 * rawMask;
        float blurStrength = lerp(_RestBlurStrength, _PeakBlurStrength, _PulseAmount) * _Visibility;
        float blurLevel = saturate(pow(rawMask, 0.90) * blurStrength * waveMod);

        float3 rgb = sharp.rgb;
        if (blurLevel > 0.001)
        {
            float3 cNear = SAMPLE_EYE(_BlurTexNear, i.uv).rgb;
            if (blurLevel < 0.3333)
            {
                rgb = lerp(sharp.rgb, cNear, blurLevel * 3.0);
            }
            else
            {
                float3 cMid = SAMPLE_EYE(_BlurTexMid, i.uv).rgb;
                if (blurLevel < 0.6667)
                {
                    rgb = lerp(cNear, cMid, (blurLevel - 0.3333) * 3.0);
                }
                else
                {
                    float3 cFar = SAMPLE_EYE(_BlurTexFar, i.uv).rgb;
                    rgb = lerp(cMid, cFar, (blurLevel - 0.6667) * 3.0);
                }
            }
        }

        // 100% color-neutral physiological retinal desaturation & darkening (zero red / zero tint)
        float desat = saturate(pow(rawMask, 1.20) * lerp(_RestDesaturation, _PeakDesaturation, _PulseAmount) * _Visibility);
        float luma = dot(rgb, float3(0.2126, 0.7152, 0.0722));
        rgb = lerp(rgb, luma.xxx, desat);

        float dark = saturate(pow(rawMask, 1.22) * lerp(_RestDarkening, _PeakDarkening, _PulseAmount) * _Visibility);
        rgb *= (1.0 - dark);

        return fixed4(rgb, sharp.a);
    }
    ENDCG

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        // Pass 0: KawaseDownsample1 (Full -> 1/2)
        Pass
        {
            Name "KawaseDownsample1"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragKawase1
            ENDCG
        }

        // Pass 1: KawaseDownsample2 (1/2 -> 1/4)
        Pass
        {
            Name "KawaseDownsample2"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragKawase2
            ENDCG
        }

        // Pass 2: SoftTentBlurQuarter (1/4 -> 1/4)
        Pass
        {
            Name "SoftTentBlurQuarter"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragTentQuarter
            ENDCG
        }

        // Pass 3: SoftTentDownsampleEighth (1/4 -> 1/8)
        Pass
        {
            Name "SoftTentDownsampleEighth"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragTentEighth
            ENDCG
        }

        // Pass 4: OpticalPeripheralComposite (Source + 1/2 + 1/4 + 1/8 -> Dest)
        Pass
        {
            Name "OpticalPeripheralComposite"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragComposite
            ENDCG
        }
    }
}
