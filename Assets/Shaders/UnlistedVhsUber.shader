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

                // Fold 2 thin moving horizontal tracking lines directly into the single pass (zero loops, no gray wash)
                float bandA = abs(frac(baseUv.y - t * _TrackingSpeed) - 0.5);
                float lineA = 1.0 - smoothstep(0.0, 0.008, bandA);
                float bandB = abs(frac(baseUv.y - t * (_TrackingSpeed * 0.47) + 0.37) - 0.5);
                float lineB = (1.0 - smoothstep(0.0, 0.004, bandB)) * 0.65;
                float trackBand = lineA + lineB;

                // Subtle analog tape pull only inside the narrow tracking lines
                uv.x += trackBand * 0.0018 * (1.0 + tear * 2.5);
                trackingAdd = trackBand * _TrackingStrength * 0.35;

                // Authentic thin 1-3 px horizontal VHS tape tear slices & line-sync jitter (NO coarse square macroblocks!)
                if (tear > 0.005 || _LineJitter > 0.0002)
                {
                    float pxRow = floor(baseUv.y * max(_ScreenParams.y * 0.5, 180.0)); // ~2 px tall slices
                    float rowRand = VhsHashLite(float2(pxRow, frameT * 1.37));

                    // Sparse thin horizontal sync tears during Glitch Burst / Panic / FFWD
                    float tearMask = step(0.988 - tear * 0.20, rowRand);
                    float tearShift = (rowRand - 0.5) * (0.045 * tear + _LineJitter * 2.0) * tearMask;

                    // Global fine line-sync shimmer
                    float fineSync = (rowRand - 0.5) * _LineJitter * 0.35;
                    uv.x += tearShift + fineSync;

                    // Subtle white/tape dropout strictly inside torn horizontal slices
                    trackingAdd += tearMask * (0.06 + 0.10 * tear) * (0.4 + 0.6 * ffwd);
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
