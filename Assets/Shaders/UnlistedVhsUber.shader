Shader "Hidden/Unlisted/VhsUber"
{
    Properties
    {
        _GrainStrength ("Tape Grain Strength", Range(0, 0.15)) = 0.036
        _ScanlineStrength ("Scanline Strength", Range(0, 0.25)) = 0.048
        _ScanlineCount ("Scanline Count", Float) = 360.0
        _Grayscale ("Desaturation Tint", Range(0, 1)) = 0.08
        _ChromaAmount ("Horizontal Chroma Fringe", Range(0, 0.008)) = 0.0012

        _TrackingStrength ("Tracking Line Strength", Range(0, 0.5)) = 0.06
        _TrackingSpeed ("Tracking Speed", Float) = 0.16
        _TearIntensity ("Horizontal Tear Intensity", Range(0, 1)) = 0.0
        _LineJitter ("Horizontal Line Sync Jitter", Range(0, 0.04)) = 0.0
        _FfwdIntensity ("FFWD Intensity", Range(0, 1)) = 0.0

        _VHSTime ("VHS Time", Float) = 0.0
        _PosterizeLevel ("Posterize Level", Range(2, 255)) = 255.0
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            Name "UnlistedVhsUberPass"

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/GlobalSamplers.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _GrainStrength;
            float _ScanlineStrength;
            float _ScanlineCount;
            float _Grayscale;
            float _ChromaAmount;

            float _TrackingStrength;
            float _TrackingSpeed;
            float _TearIntensity;
            float _LineJitter;
            float _FfwdIntensity;

            float _VHSTime;
            float _PosterizeLevel;

            // Fast sin-free hash for Adreno 618 ALU efficiency
            float VhsHashLite(float2 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yx + 33.33);
                return frac((p.x + p.y) * p.x);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float t = _VHSTime;
                float frameT = floor(t * 24.0);
                float2 baseUv = input.texcoord;
                float2 uv = baseUv;

                float ffwd = saturate(_FfwdIntensity);
                float tear = saturate(max(_TearIntensity, ffwd * 0.75));
                float trackingAdd = 0.0;

                // Baseline VHS tracking roll stays whisper-subtle during normal play (zero bright horizontal streak)
                float bandA = abs(frac(baseUv.y - t * _TrackingSpeed) - 0.5);
                float lineA = 1.0 - smoothstep(0.0, 0.005, bandA);
                uv.x += lineA * 0.0006;
                trackingAdd = lineA * _TrackingStrength * 0.06;

                // T-105b FFWD / Glitch Burst: 1-2 localized uneven drifting tracking bands + snow strictly INSIDE band (zero repetitive white prison bars!)
                if (tear > 0.005 || _LineJitter > 0.0002)
                {
                    float pxRow = floor(baseUv.y * max(_ScreenParams.y * 0.5, 180.0));
                    float rowRand = VhsHashLite(float2(pxRow, frameT * 1.37));

                    // Organic uneven drift frequencies (not evenly spaced across screen)
                    float posA = frac(t * (_TrackingSpeed * 0.90 + 0.13) + sin(t * 1.7) * 0.08);
                    float posB = frac(t * (_TrackingSpeed * -0.43) + 0.58 + sin(t * 2.9 + 1.3) * 0.11);
                    float halfWA = 0.014 + 0.018 * tear;
                    float halfWB = 0.008 + 0.012 * tear;

                    float maskA = 1.0 - smoothstep(halfWA * 0.25, halfWA, abs(frac(baseUv.y - posA + 0.5) - 0.5));
                    float maskB = (1.0 - smoothstep(halfWB * 0.20, halfWB, abs(frac(baseUv.y - posB + 0.5) - 0.5))) * 0.70;
                    float bandMask = saturate(maskA + maskB);

                    // Micro horizontal jitter strictly inside the drifting tracking band(s)
                    float bandJitter = (rowRand - 0.5) * (0.036 * tear + _LineJitter * 1.5) * bandMask;
                    // Rare isolated UV-only sync slip (< 0.8% of rows, zero white fill!)
                    float slipMask = step(0.992, rowRand);
                    float slipShift = (rowRand - 0.5) * (0.045 * tear + _LineJitter * 2.0) * slipMask;
                    uv.x += bandJitter + slipShift;

                    // Broken organic tape-dropout speckles strictly inside the narrow tracking band(s)
                    float speckX = VhsHashLite(float2(floor(baseUv.x * 320.0), pxRow) + float2(frameT * 7.3, frameT * 11.1));
                    float dropout = bandMask * smoothstep(0.55, 0.98, speckX) * tear * 0.22;
                    trackingAdd += dropout;
                }

                // Max 3 _BlitTexture samples (horizontal NTSC/PAL chroma fringe; 1 tap when chroma is tiny!)
                float2 sampleUv = float2(saturate(uv.x), saturate(uv.y));
                half3 col = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, sampleUv).rgb;

                float effChroma = min(_ChromaAmount, 0.0042);
                if (effChroma > 0.00025)
                {
                    col.r = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, float2(saturate(sampleUv.x + effChroma), sampleUv.y)).r;
                    col.b = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, float2(saturate(sampleUv.x - effChroma), sampleUv.y)).b;
                }

                // Gentle multiplicative scanlines (blacks stay rich 0.0, never lifted gray bars!)
                half scanWave = (half)(0.5 + 0.5 * sin(baseUv.y * _ScanlineCount * 6.2831853));
                half scanMult = 1.0h - (half)_ScanlineStrength * scanWave;
                col *= scanMult;

                // Subtle zero-centered tape grain attenuated in deep shadows so dark corners stay truly dark
                half luma = dot(col, half3(0.299h, 0.587h, 0.114h));
                float gHash = VhsHashLite(floor(baseUv * float2(640.0, 360.0)) + float2(frameT * 19.7, frameT * 31.3));
                half shadowAtten = lerp(0.18h, 1.0h, saturate(luma * 2.5h));
                half grain = (half)(gHash - 0.5) * (half)_GrainStrength * shadowAtten;
                col += grain.xxx + ((half)trackingAdd).xxx;

                // Light desaturation tint (0.06-0.12) keeps Backrooms yellow eerie yellow-green
                half desat = (half)saturate(_Grayscale + ffwd * 0.06);
                luma = dot(col, half3(0.299h, 0.587h, 0.114h));
                col = lerp(col, luma.xxx, desat);

                // Optional posterize
                if (_PosterizeLevel < 254.5)
                {
                    half levels = (half)max(_PosterizeLevel, 2.0);
                    col = floor(col * levels) / levels;
                }

                return half4(saturate(col), 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
