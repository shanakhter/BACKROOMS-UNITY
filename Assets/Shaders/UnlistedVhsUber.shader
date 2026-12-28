Shader "Hidden/Unlisted/VhsUber"
{
    Properties
    {
        _ScanlineNoise ("Scanline Noise Mix", Range(0, 1)) = 0.22
        _ScanlineAmount ("Scanline Amount", Float) = 800.0
        _ScanlineStrength ("Scanline Strength", Range(0, 2)) = 0.28
        _ScanlineSpeed ("Scanline Speed", Float) = 1.5
        _Grayscale ("Grayscale", Range(0, 1)) = 0.0

        _ChromaAmount ("Chroma Amount", Range(0, 0.02)) = 0.0018
        _ChromaSpeed ("Chroma Speed", Float) = 0.0
        _PosterizeLevel ("Posterize Level", Range(2, 255)) = 255.0

        _LightVhsIntensity ("Light VHS Intensity", Range(0, 1)) = 0.14

        _AnalogActive ("Analog Active", Range(0, 1)) = 0.0
        _ScanLineJitter ("ScanLine Jitter", Vector) = (0, 1, 0, 0)
        _VerticalJump ("Vertical Jump", Vector) = (0, 0, 0, 0)
        _HorizontalShake ("Horizontal Shake", Float) = 0.0
        _ColorDrift ("Color Drift", Vector) = (0, 0, 0, 0)

        _FfwdIntensity ("FFWD Intensity", Range(0, 1)) = 0.0
        _HorizontalTear ("FFWD Horizontal Tear", Float) = 0.01
        _TrackingStrength ("FFWD Tracking Strength", Float) = 0.75
        _TrackingSpeed ("FFWD Tracking Speed", Float) = 1.6
        _FfwdScanlineStrength ("FFWD Scanline Strength", Float) = 0.025
        _DropoutAmount ("FFWD Dropout Amount", Float) = 0.22
        _DropoutStrength ("FFWD Dropout Strength", Float) = 0.12
        _NoiseFPS ("FFWD Noise FPS", Float) = 24.0
        _VHSTime ("VHS Time", Float) = 0.0

        _RippleStrength ("Ripple Strength", Float) = 0.0
        _RippleAmount ("Ripple Amount", Float) = 1.0
        _RippleSpeed ("Ripple Speed", Float) = 0.0

        _DigitalIntensity ("Digital Block Intensity", Range(0, 1)) = 0.0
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

            float _ScanlineNoise;
            float _ScanlineAmount;
            float _ScanlineStrength;
            float _ScanlineSpeed;
            float _Grayscale;

            float _ChromaAmount;
            float _ChromaSpeed;
            float _PosterizeLevel;

            float _LightVhsIntensity;

            float _AnalogActive;
            float2 _ScanLineJitter;
            float2 _VerticalJump;
            float _HorizontalShake;
            float2 _ColorDrift;

            float _FfwdIntensity;
            float _HorizontalTear;
            float _TrackingStrength;
            float _TrackingSpeed;
            float _FfwdScanlineStrength;
            float _DropoutAmount;
            float _DropoutStrength;
            float _NoiseFPS;
            float _VHSTime;

            float _RippleStrength;
            float _RippleAmount;
            float _RippleSpeed;

            float _DigitalIntensity;

            float VhsHash12(float2 p)
            {
                return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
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
                float2 baseUv = input.texcoord;
                float2 uv = baseUv;

                // 1) Event-only radial ripple warp (Custom_Shader_103)
                if (_RippleStrength > 0.0005)
                {
                    float2 centered = (uv * 2.0 - 1.0) * _RippleAmount;
                    float phase = t * _RippleSpeed + length(centered);
                    uv += float2(cos(phase), sin(phase)) * _RippleStrength;
                }

                // 2) Analog glitch UV warping (Hidden_Kino_Glitch_Analog)
                float analogActive = _AnalogActive;
                if (analogActive > 0.001)
                {
                    float rowNoise = VhsHash12(float2(uv.y, t)) * 2.0 - 1.0;
                    float jMask = step(_ScanLineJitter.y, abs(rowNoise));
                    uv.x += rowNoise * jMask * _ScanLineJitter.x;

                    float hShake = (VhsHash12(float2(t, 2.0)) - 0.5) * _HorizontalShake;
                    uv.x += hShake;

                    float jumpY = frac(uv.y + _VerticalJump.y);
                    uv.y = lerp(uv.y, jumpY, _VerticalJump.x);
                }

                // 3) Procedural hash digital macroblock displacement (zero _TrashTex RT)
                half digInvert = 0.0h;
                if (_DigitalIntensity > 0.001)
                {
                    float2 blockUv = floor(uv * float2(24.0, 14.0));
                    float frameSeed = floor(t * 20.0);
                    float rnd = VhsHash12(blockUv + frameSeed * 0.37);
                    float thresh = 1.001 - _DigitalIntensity * 1.001;
                    if (pow(max(rnd, 0.0001), 2.5) >= thresh)
                    {
                        uv.x += (VhsHash12(blockUv * 1.7 + frameSeed) - 0.5) * 0.16 * _DigitalIntensity;
                        uv.y += (VhsHash12(blockUv * 2.3 - frameSeed) - 0.5) * 0.04 * _DigitalIntensity;
                    }
                    if (pow(max(rnd, 0.0001), 3.5) >= thresh)
                    {
                        digInvert = (half)saturate(_DigitalIntensity);
                    }
                }

                // 4) Light VHS tracking roll bar + quantized row tear (Hidden_LightVHSGlitch)
                float vhsInt = saturate(_LightVhsIntensity);
                float rollBar = 0.0;
                if (vhsInt > 0.001)
                {
                    float barPos = frac(t * 0.18);
                    rollBar = max(0.0, 1.0 - abs(baseUv.y - barPos) * 10.0) * vhsInt;
                    float rowQ = floor(baseUv.y * 220.0);
                    float tear = (VhsHash12(float2(rowQ, floor(t * 14.0))) - 0.5) * vhsInt;
                    uv.x += rollBar * 0.04 + tear * 0.018;
                }

                // 5) Fast-Forward Mobile Lite UV tear (Hidden_VHSFastForwardMobileLite)
                float ffwd = saturate(_FfwdIntensity);
                float ffwdMask = 0.0;
                float ffwdRand = 0.0;
                float ffwdTrackDim = 0.0;
                if (ffwd > 0.001)
                {
                    float fFrame = floor(_NoiseFPS * t);
                    float row220 = floor(baseUv.y * 220.0);
                    float row24 = floor(baseUv.y * 24.0);
                    float rA = VhsHashLite(float2(fFrame * 17.0 + row220, fFrame * 0.73 + row24 + 19.0));
                    ffwdRand = VhsHashLite(float2(rA, row24 + fFrame * 3.1));

                    float tBar = frac(baseUv.y - frac(_TrackingSpeed * t) + 0.5) - 0.5;
                    ffwdMask = 1.0 - smoothstep(0.0, 0.006, abs(tBar));
                    float bandSoft = 1.0 - smoothstep(0.01, 0.055, abs(tBar));
                    float tearGate = step(0.82, rA);
                    float tearOff = ((rA - 0.5) * _HorizontalTear * tearGate + (ffwdRand - 0.5) * _HorizontalTear * bandSoft * 1.8 * _TrackingStrength) * ffwd;
                    uv.x = clamp(uv.x + tearOff, 0.001, 0.999);
                    ffwdTrackDim = bandSoft * 0.035 * _TrackingStrength * ffwd;
                }

                // Wrap/clamp UVs safely for single-pass color sampling
                float2 sampleUv = saturate(uv);
                half3 col = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, sampleUv).rgb;

                // Combine Analog color drift + circular RGB chroma shift into minimal fetches
                if (analogActive > 0.001 && _ColorDrift.x > 0.0001)
                {
                    float driftX = sin(sampleUv.y + _ColorDrift.y) * _ColorDrift.x;
                    float2 gUv = float2(saturate(sampleUv.x + driftX), sampleUv.y);
                    col.g = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, gUv).g;
                }

                if (_ChromaAmount > 0.0001)
                {
                    float ang = t * _ChromaSpeed * 0.5;
                    float2 dir = float2(cos(ang), sin(ang)) * _ChromaAmount;
                    col.r = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(sampleUv + dir)).r;
                    col.b = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, saturate(sampleUv - dir)).b;
                }

                // 6) Light VHS static snow + dropout dark dip / bright line
                if (vhsInt > 0.001)
                {
                    float n1 = VhsHash12(float2(sampleUv.x * 900.0, baseUv.y * 650.0) + float2(t * 23.0, t * 17.0));
                    float n2 = VhsHash12(float2(sampleUv.x * 1600.0, baseUv.y * 1100.0) + float2(-t * 31.0, t * 27.0));
                    float n3 = VhsHash12(float2(sampleUv.x * 2600.0, baseUv.y * 1800.0) + float2(t * 41.0, -t * 19.0));
                    half snow = (half)(n1 * 0.5 + n2 * 0.35 + n3 * 0.15);

                    half scanMod = (half)(sin(baseUv.y * 900.0) * 0.09 + 0.91);
                    float darkRnd = VhsHash12(float2(floor(baseUv.y * 120.0), floor(t * 8.0)));
                    half darkDip = (half)(1.0 - step(0.985, darkRnd) * vhsInt * 0.55);
                    float whiteRnd = VhsHash12(float2(floor(baseUv.y * 260.0), floor(t * 26.0)));
                    half whiteLine = (half)(step(0.996, whiteRnd) * 0.65);

                    half3 baseScaled = col * (half)(1.0 - vhsInt * 0.97);
                    half3 vhsLayer = (snow * scanMod + whiteLine).xxx * darkDip;
                    col = lerp(baseScaled, vhsLayer, (half)vhsInt);
                }

                // 7) Fast-Forward Mobile Lite scanlines + dropouts + tracking sheen
                if (ffwd > 0.001)
                {
                    half altLine = (half)(step(0.5, frac(floor(baseUv.y * _ScreenParams.y) * 0.5)));
                    col *= (1.0h - altLine * (half)(_FfwdScanlineStrength * ffwd));

                    float dropThresh = 0.999 - _DropoutAmount * 0.054;
                    half dropAdd = (half)(step(dropThresh, ffwdRand) * _DropoutStrength * ffwd);
                    half trackAdd = (half)((ffwdRand * 0.055 + 0.025) * ffwdMask * _TrackingStrength * ffwd);
                    col = (col + dropAdd.xxx + trackAdd.xxx) * (half)(1.0 - ffwdTrackDim);
                }

                // 8) Base Bodycam scanlines + fine grain + optional grayscale (Custom_Shader_110)
                half noiseMix = (half)saturate(_ScanlineNoise);
                if (noiseMix > 0.001h || _Grayscale > 0.5)
                {
                    float gSeed = baseUv.y * baseUv.x * t;
                    float gRaw = gSeed * 1000.0;
                    float gMod = (gRaw - floor(gSeed * 76.923) * 13.0) * (gRaw - floor(gSeed * 8.130) * 123.0);
                    half grain = (half)saturate((gMod - floor(gMod * 100.0) * 0.01) * 100.0 + 0.1);

                    float sp = (baseUv.y + _ScanlineSpeed) * _ScanlineAmount;
                    half3 scanBand = half3((half)cos(sp), (half)sin(sp), (half)cos(sp));
                    half3 combined = col + col * grain + col * scanBand * (half)_ScanlineStrength;
                    col = lerp(col, combined, noiseMix);

                    if (_Grayscale > 0.5)
                    {
                        half luma = dot(col, half3(0.30h, 0.59h, 0.11h));
                        col = luma.xxx;
                    }
                }

                // 9) Optional digital color inversion flash
                if (digInvert > 0.001h)
                {
                    half sum = col.r + col.g + col.b;
                    half3 inv = saturate(col.grb + ((1.0h - sum) * 0.5h).xxx);
                    col = lerp(col, inv, digInvert);
                }

                // 10) Optional posterize (Custom_Shader)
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
