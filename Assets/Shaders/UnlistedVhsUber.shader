Shader "Hidden/Unlisted/VhsUber"
{
    Properties
    {
        _GrainStrength ("Tape Grain Strength", Range(0, 0.15)) = 0.024
        _ScanlineStrength ("Scanline Strength", Range(0, 0.25)) = 0.038
        _ScanlineCount ("Scanline Count", Float) = 360.0
        _Grayscale ("Desaturation Tint", Range(0, 1)) = 0.06
        _ChromaAmount ("Horizontal Chroma Fringe", Range(0, 0.008)) = 0.0007

        _TrackingStrength ("Tracking Line Strength", Range(0, 0.5)) = 0.0
        _TrackingSpeed ("Tracking Speed", Float) = 0.22
        _TearIntensity ("Horizontal Tear Intensity", Range(0, 1)) = 0.0
        _LineJitter ("Horizontal Line Sync Jitter", Range(0, 0.04)) = 0.0
        _FfwdIntensity ("FFWD Intensity", Range(0, 1)) = 0.0
        _PauseMode ("Pause Mode", Range(0, 1)) = 0.0

        _MotionBlurDir ("Camera Motion Blur UV Dir", Vector) = (0, 0, 0, 0)
        _FocusBlurAmount ("Autofocus Hunt Blur", Range(0, 1)) = 0.0
        _CcdSmearStrength ("CCD Vertical Smear Strength", Range(0, 0.2)) = 0.035
        _SmearThreshold ("CCD Smear Threshold", Range(0.5, 1.0)) = 0.90
        _AwbTint ("Auto White Balance Tint", Color) = (1, 1, 1, 1)
        _ExposureGain ("Stress Exposure Gain", Range(0.7, 1.3)) = 1.0

        _VHSTime ("VHS Time", Float) = 0.0
        _PosterizeLevel ("Posterize Level", Range(2, 255)) = 255.0
        _FrostRectUV ("Frost Panel Rect UV", Vector) = (0, 0, 0, 0)
        _FrostParams ("Frost Radius, TintAlpha, Blur, Enabled", Vector) = (0, 0.55, 0, 0)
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
            float _PauseMode;

            float2 _MotionBlurDir;
            float _FocusBlurAmount;
            half _CcdSmearStrength;
            half _SmearThreshold;
            half4 _AwbTint;
            half _ExposureGain;

            float _VHSTime;
            float _PosterizeLevel;
            float4 _FrostRectUV;
            float4 _FrostParams;

            float FrostRoundRectSdf(float2 p, float2 bMin, float2 bMax, float r, float aspect)
            {
                float2 center = (bMin + bMax) * 0.5;
                float2 halfSz = (bMax - bMin) * 0.5;
                float2 d = (p - center);
                d.x *= aspect;
                float2 hs = float2(halfSz.x * aspect, halfSz.y);
                float cr = min(r, min(hs.x, hs.y));
                float2 q = abs(d) - hs + cr;
                return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - cr;
            }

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
                float pauseM = saturate(_PauseMode);
                float tear = saturate(max(_TearIntensity, ffwd * 0.75));
                float trackingAdd = 0.0;

                // 1) Ultra-thin head-switching noise hairline strictly at bottom edge (~2-3 px, 99.6% of frame clean)
                if (baseUv.y < 0.0035)
                {
                    float hsNoise = VhsHashLite(float2(floor(baseUv.y * 720.0), frameT * 3.1));
                    float hsEdge = 1.0 - smoothstep(0.0, 0.0035, baseUv.y);
                    uv.x += (hsNoise - 0.5) * 0.015 * hsEdge;
                    float hsSpeck = VhsHashLite(float2(floor(baseUv.x * 280.0), floor(baseUv.y * 760.0) + frameT * 9.0));
                    trackingAdd += smoothstep(0.55, 0.98, hsSpeck) * 0.14 * hsEdge;
                }

                // 2) Tracking bands ONLY during PAUSE (2 upward-crawling bands), FFWD, Glitch Burst, or Panic (0.0 when idle!)
                if (pauseM > 0.01)
                {
                    float pxRow = floor(baseUv.y * max(_ScreenParams.y * 0.5, 180.0));
                    float rowRand = VhsHashLite(float2(pxRow, frameT * 1.1));
                    float pPosA = frac(t * 0.11 + sin(t * 0.6) * 0.03);
                    float pPosB = frac(t * 0.075 + 0.52 + cos(t * 0.45) * 0.04);
                    float mA = 1.0 - smoothstep(0.004, 0.022, abs(frac(baseUv.y - pPosA + 0.5) - 0.5));
                    float mB = (1.0 - smoothstep(0.003, 0.016, abs(frac(baseUv.y - pPosB + 0.5) - 0.5))) * 0.78;
                    float pBand = saturate(mA + mB) * pauseM;
                    uv.x += (rowRand - 0.5) * 0.005 * pBand;
                    float pSpeck = VhsHashLite(float2(floor(baseUv.x * 320.0), pxRow) + float2(frameT * 5.7, frameT * 13.1));
                    trackingAdd += pBand * smoothstep(0.62, 0.99, pSpeck) * 0.045;
                }
                else if (tear > 0.005 || _LineJitter > 0.0002 || _TrackingStrength > 0.005)
                {
                    float pxRow = floor(baseUv.y * max(_ScreenParams.y * 0.5, 180.0));
                    float rowRand = VhsHashLite(float2(pxRow, frameT * 1.37));

                    float posA = frac(t * (_TrackingSpeed * 0.90 + 0.13) + sin(t * 1.7) * 0.08);
                    float posB = frac(t * (_TrackingSpeed * -0.43) + 0.58 + sin(t * 2.9 + 1.3) * 0.11);
                    float halfWA = 0.014 + 0.018 * tear;
                    float halfWB = 0.008 + 0.012 * tear;

                    float maskA = 1.0 - smoothstep(halfWA * 0.25, halfWA, abs(frac(baseUv.y - posA + 0.5) - 0.5));
                    float maskB = (1.0 - smoothstep(halfWB * 0.20, halfWB, abs(frac(baseUv.y - posB + 0.5) - 0.5))) * 0.70;
                    float bandMask = saturate(maskA + maskB);

                    float activeAmt = saturate(max(tear, _TrackingStrength));
                    uv.x += (rowRand - 0.5) * (0.032 * tear + _LineJitter * 1.4) * bandMask;
                    float slipMask = step(0.993, rowRand) * step(0.05, tear);
                    uv.x += (rowRand - 0.5) * (0.042 * tear + _LineJitter * 1.8) * slipMask;

                    float speckX = VhsHashLite(float2(floor(baseUv.x * 320.0), pxRow) + float2(frameT * 7.3, frameT * 11.1));
                    trackingAdd += bandMask * smoothstep(0.55, 0.98, speckX) * activeAmt * 0.20;
                }

                // 3) Center sample + horizontal NTSC/PAL chroma fringe (max 3 taps baseline, 1 tap if chroma tiny)
                float2 sampleUv = float2(saturate(uv.x), saturate(uv.y));
                half3 col = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, sampleUv).rgb;

                float effChroma = min(_ChromaAmount, 0.0038);
                if (effChroma > 0.00025)
                {
                    col.r = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, float2(saturate(sampleUv.x + effChroma), sampleUv.y)).r;
                    col.b = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, float2(saturate(sampleUv.x - effChroma), sampleUv.y)).b;
                }

                // 4) Camera-velocity directional motion blur (+2 taps ONLY when turning & Motion Blur ON; 0 ms idle!)
                if (dot(_MotionBlurDir, _MotionBlurDir) > 1e-7)
                {
                    half3 mbA = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(sampleUv - _MotionBlurDir)).rgb;
                    half3 mbB = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(sampleUv + _MotionBlurDir)).rgb;
                    col = col * 0.50h + (mbA + mbB) * 0.25h;
                }

                // 5) Full-frame contrast-detect autofocus hunting (+4 diagonal taps ONLY during pulse; 0 ms idle!)
                if (_FocusBlurAmount > 0.001)
                {
                    float2 texel = _ScreenParams.zw - 1.0;
                    float2 r = texel * (_FocusBlurAmount * 2.2);
                    half3 f0 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(sampleUv + float2( r.x,  r.y))).rgb;
                    half3 f1 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(sampleUv + float2(-r.x,  r.y))).rgb;
                    half3 f2 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(sampleUv + float2( r.x, -r.y))).rgb;
                    half3 f3 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(sampleUv + float2(-r.x, -r.y))).rgb;
                    half3 blurCol = (f0 + f1 + f2 + f3) * 0.25h;
                    col = lerp(col, blurCol, (half)saturate(_FocusBlurAmount));
                }

                // 6) Faint CCD vertical smear below bright overhead fluorescent panels (+2 taps when enabled)
                if (_CcdSmearStrength > 0.001h)
                {
                    half3 up1 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, float2(sampleUv.x, saturate(sampleUv.y + 0.025))).rgb;
                    half3 up2 = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, float2(sampleUv.x, saturate(sampleUv.y + 0.065))).rgb;
                    half lum1 = dot(up1, half3(0.299h, 0.587h, 0.114h));
                    half lum2 = dot(up2, half3(0.299h, 0.587h, 0.114h));
                    half excess = max(0.0h, lum1 - _SmearThreshold) * 0.65h + max(0.0h, lum2 - _SmearThreshold) * 0.35h;
                    col += (excess * _CcdSmearStrength).xxx;
                }

                // 7) Fluorescent green auto-WB drift & stress exposure pump
                col *= _AwbTint.rgb * _ExposureGain;

                // 8) Gentle multiplicative scanlines (blacks stay true 0.0)
                half scanWave = (half)(0.5 + 0.5 * sin(baseUv.y * _ScanlineCount * 6.2831853));
                col *= (1.0h - (half)_ScanlineStrength * scanWave);

                // 9) Zero-centered tape grain tightly attenuated in deep shadows so dark zones stay rich pitch black
                half luma = dot(col, half3(0.299h, 0.587h, 0.114h));
                float gHash = VhsHashLite(floor(baseUv * float2(640.0, 360.0)) + float2(frameT * 19.7, frameT * 31.3));
                half shadowAtten = lerp(0.10h, 1.0h, saturate(luma * 2.5h));
                half grain = (half)(gHash - 0.5) * (half)_GrainStrength * shadowAtten;
                col += grain.xxx + ((half)trackingAdd).xxx;

                // 10) Light desaturation keeping yellow eerie yellow-green
                half desat = (half)saturate(_Grayscale + ffwd * 0.06);
                luma = dot(col, half3(0.299h, 0.587h, 0.114h));
                col = lerp(col, luma.xxx, desat);

                if (_PosterizeLevel < 254.5)
                {
                    half levels = (half)max(_PosterizeLevel, 2.0);
                    col = floor(col * levels) / levels;
                }

                // 11) Zero-pass Liquid-Glass Frosted Blur strictly inside active menu/lobby/settings card (0 taps during gameplay!)
                if (_FrostParams.w > 0.5)
                {
                    float aspect = _ScreenParams.x / max(_ScreenParams.y, 1.0);
                    float sdf = FrostRoundRectSdf(baseUv, _FrostRectUV.xy, _FrostRectUV.zw, _FrostParams.x, aspect);
                    if (sdf < 0.002)
                    {
                        float mask = 1.0 - smoothstep(-0.002, 0.002, sdf);
                        float blurR = _FrostParams.z * 0.0075;
                        half3 acc = col * 0.14h;
                        float2 offs[8] = {
                            float2( 1.0,  0.0), float2(-1.0,  0.0),
                            float2( 0.0,  1.0), float2( 0.0, -1.0),
                            float2( 0.707,  0.707), float2(-0.707,  0.707),
                            float2( 0.707, -0.707), float2(-0.707, -0.707)
                        };
                        [unroll]
                        for (int k = 0; k < 8; k++)
                        {
                            float2 o = float2(offs[k].x / aspect, offs[k].y);
                            acc += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(baseUv + o * blurR)).rgb * 0.062h;
                            acc += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(baseUv + o * blurR * 1.95)).rgb * 0.0455h;
                        }
                        half3 frosted = acc * half3(0.95h, 0.94h, 0.90h);
                        frosted = lerp(frosted, half3(0.055h, 0.052h, 0.042h), (half)_FrostParams.y);
                        col = lerp(col, frosted, (half)mask);
                    }
                }

                return half4(saturate(col), 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
