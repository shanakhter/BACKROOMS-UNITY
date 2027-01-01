Shader "Unlisted/LiminalWorldMap"
{
    Properties
    {
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Range(0, 2)) = 0.40
        _MetallicGlossMap ("Metallic (R) Smoothness (A)", 2D) = "black" {}
        _Metallic ("Metallic", Range(0, 1)) = 0.0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.10
        _WallHeightRef ("Wall AO Height Ref", Float) = 4.65
        _UseVerticalAO ("Enable Contact AO", Range(0, 1)) = 1.0
        _CeilingLift ("Ceiling Diffuse Lift", Range(0, 0.5)) = 0.08
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull Mode", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull [_Cull]
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma multi_compile _ _NORMALMAP
            #pragma multi_compile _ _METALLICGLOSSMAP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MetallicGlossMap);
            SAMPLER(sampler_MetallicGlossMap);

            // Global continuous world-space 2-bounce lightmap generated per mapSeed (linear RGBA32, packed *0.5)
            TEXTURE2D(_LiminalLightMap);
            SAMPLER(sampler_LiminalLightMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _BumpScale;
                half _Metallic;
                half _Smoothness;
                float _WallHeightRef;
                half _UseVerticalAO;
                half _CeilingLift;
            CBUFFER_END

            // Globals driven by A24WorldGenerator (0 ms dynamic BLACKOUT waves!)
            float4 _LiminalMapBounds;    // xy = minXZ (-64, -64), zw = invSizeXZ (1/128, 1/128)
            half _LiminalLightScale;     // Global exposure tuning (~1.15)
            float4 _BlackoutBandsA;      // Z-row multipliers 0..3
            float4 _BlackoutBandsB;      // Z-row multipliers 4..7
            float4 _LoneLightParams;     // xyz = exit lone square world pos, w = loneOnlyMode (0..1)
            float4 _LoneLightStrength;   // xyz = color * flicker, w = radius (m)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float4 tangentWS : TEXCOORD2;
                float2 uv : TEXCOORD3;
            };

            half SampleBlackoutRowMask(float worldZ)
            {
                float z01 = saturate((worldZ - _LiminalMapBounds.y) * _LiminalMapBounds.w);
                float rowF = clamp(z01 * 6.0 - 0.5, 0.0, 5.0);
                int r0 = (int)floor(rowF);
                int r1 = min(r0 + 1, 5);
                half t = (half)(rowF - r0);

                half b0 = (r0 == 0) ? _BlackoutBandsA.x : (r0 == 1 ? _BlackoutBandsA.y : (r0 == 2 ? _BlackoutBandsA.z : (r0 == 3 ? _BlackoutBandsA.w : (r0 == 4 ? _BlackoutBandsB.x : _BlackoutBandsB.y))));
                half b1 = (r1 == 0) ? _BlackoutBandsA.x : (r1 == 1 ? _BlackoutBandsA.y : (r1 == 2 ? _BlackoutBandsA.z : (r1 == 3 ? _BlackoutBandsA.w : (r1 == 4 ? _BlackoutBandsB.x : _BlackoutBandsB.y))));
                return lerp(b0, b1, t);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = normInputs.normalWS;
                real sign = input.tangentOS.w * GetOddNegativeScale();
                output.tangentWS = float4(normInputs.tangentWS.xyz, sign);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 albedo = baseSample.rgb * _BaseColor.rgb;

                float3 geomN = normalize(input.normalWS);
                float3 N = geomN;

                #ifdef _NORMALMAP
                    half3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                    float3 T = normalize(input.tangentWS.xyz);
                    float3 B = cross(geomN, T) * input.tangentWS.w;
                    N = normalize(normalTS.x * T + normalTS.y * B + normalTS.z * geomN);
                #endif

                // Critical studio trick: offset horizontal sample slightly along outward face normal so
                // thin 0.34m walls NEVER leak bright hallway light onto their dark back side!
                float2 horizN = geomN.xz;
                float horizLen = length(horizN);
                float2 sampleOffset = (horizLen > 0.2) ? (horizN / horizLen) * 0.44 : float2(0.0, 0.0);
                float2 lmUv = (input.positionWS.xz + sampleOffset - _LiminalMapBounds.xy) * _LiminalMapBounds.zw;
                lmUv = clamp(lmUv, 0.002, 0.998);

                // Unpack linear RGBA32 (* 2.0f restores HDR radiance up to 2.0 with guaranteed GLES3/Vulkan bilinear filtering)
                half3 gi = SAMPLE_TEXTURE2D(_LiminalLightMap, sampler_LiminalLightMap, lmUv).rgb * 2.0h;

                // Subtle ceiling diffuse lift so tiled ceilings read naturally lit without clipping brighter than diffusers
                half isCeiling = smoothstep(0.5h, 0.95h, (half)(-geomN.y));
                half isWall = (half)smoothstep(0.2, 0.8, horizLen);
                gi *= lerp(1.0h, (1.0h + _CeilingLift), isCeiling);

                // Subtle height-based architectural grounding contact AO on walls/pillars/props
                half contactAo = 1.0h;
                if (_UseVerticalAO > 0.5h && isWall > 0.1h)
                {
                    half floorAo = lerp(0.74h, 1.0h, (half)smoothstep(0.0, 0.42, input.positionWS.y));
                    half ceilAo = lerp(1.0h, 0.85h, (half)smoothstep(max(1.0, _WallHeightRef - 0.55), _WallHeightRef, input.positionWS.y));
                    // Gentle upper-wall luminance lift reflecting overhead fluorescent scatter
                    half heightGrad = lerp(0.90h, 1.06h, (half)saturate(input.positionWS.y / max(1.0, _WallHeightRef)));
                    contactAo = floorAo * ceilAo * heightGrad;
                }
                else if (geomN.y > 0.7 && input.positionWS.y < 0.05)
                {
                    // Floor carpet stays purely flat & seamless (zero doorway lines!)
                    contactAo = 1.0h;
                }

                // Dynamic BLACKOUT rolling bands (0 ms GPU cost!)
                // Warm minimum bounce floor kills dead #000000 corner voids in lit halls while keeping BLACKOUT bands & Wave 5 pitch-black!
                half rowMask = SampleBlackoutRowMask(input.positionWS.z);
                half loneMode = (half)_LoneLightParams.w;
                half3 giFloor = half3(0.11h, 0.105h, 0.082h);
                half3 bakedIrradiance = max(gi * max(0.0h, _LiminalLightScale), giFloor) * contactAo * rowMask * (1.0h - loneMode);

                // Wave 5 climax / lone flickering exit square light over concrete Old_white_wooden_door
                float3 toExitL = _LoneLightParams.xyz - input.positionWS;
                float exitDistSq = dot(toExitL, toExitL);
                float exitRadius = max(1.0, _LoneLightStrength.w);
                if (exitDistSq < exitRadius * exitRadius)
                {
                    float d = sqrt(exitDistSq);
                    float fall = saturate(1.0 - d / exitRadius);
                    float atten = (fall * fall) / (1.0 + d * d * 0.14);
                    half ndl = (half)saturate(dot(N, toExitL / max(0.05, d)) * 0.65 + 0.35);
                    bakedIrradiance += (half3)_LoneLightStrength.rgb * (half)atten * ndl * max(loneMode, 0.55h);
                }

                half metallic = _Metallic;
                half smoothness = _Smoothness;
                #ifdef _METALLICGLOSSMAP
                    half4 msSample = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, input.uv);
                    metallic = saturate(msSample.r);
                    smoothness = saturate(msSample.a);
                #endif

                half3 diffuseAlbedo = albedo * (1.0h - metallic * 0.72h);
                half3 specTint = lerp(half3(0.04h, 0.04h, 0.04h), albedo, metallic);
                half3 color = diffuseAlbedo * bakedIrradiance;

                // Dynamic BodyCam Flashlight + any real-time additional lights (per-pixel with normal + MetallicSmooth!)
                float3 viewDirWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                #ifdef _METALLICGLOSSMAP
                    half ndotv = (half)saturate(dot(N, viewDirWS));
                    half fresnel = pow(max(0.0001h, 1.0h - ndotv), 4.0h);
                    color += specTint * bakedIrradiance * (smoothness * (0.28h + 0.55h * fresnel) + metallic * 0.35h);
                #endif
                #if defined(_ADDITIONAL_LIGHTS)
                    uint lightCount = GetAdditionalLightsCount();
                    for (uint li = 0u; li < lightCount; ++li)
                    {
                        Light light = GetAdditionalLight(li, input.positionWS);
                        half3 lightColor = light.color * light.distanceAttenuation * light.shadowAttenuation;
                        half ndl = (half)saturate(dot(N, light.direction));
                        half3 diffuse = diffuseAlbedo * lightColor * ndl;

                        half specPow = exp2(10.0h * smoothness + 1.0h);
                        half3 H = normalize(light.direction + viewDirWS);
                        half spec = pow(max(0.0001h, (half)saturate(dot(N, H))), specPow) * (smoothness * (0.35h + 0.65h * metallic));
                        color += diffuse + lightColor * lerp(half3(1.0h, 1.0h, 1.0h), specTint * 3.0h, metallic) * spec;
                    }
                #endif

                // Soft SDR shoulder roll-off prevents blown-out bright yellow walls under square panels
                color = color / (1.0h + color * 0.42h);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }

        // DepthOnly pass kept clean in case future effects ever query depth
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex VertDepth
            #pragma fragment FragDepth
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attr { float4 pos : POSITION; };
            struct Vary { float4 pos : SV_POSITION; };

            Vary VertDepth(Attr a)
            {
                Vary o;
                o.pos = TransformObjectToHClip(a.pos.xyz);
                return o;
            }

            half FragDepth(Vary v) : SV_Target { return 0.0h; }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Simple Lit"
}
