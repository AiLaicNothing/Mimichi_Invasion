// Full-screen vision cone effect.
// Used by URP's "Full Screen Pass Renderer Feature" (Injection: Before Rendering Post Processing,
// Requirements: Color + Depth). Data comes from Player_VisionCone (global shader values).
//
// For every pixel: rebuild its world position from depth, then
//   - angle to the player's facing  -> clear cone / blurry periphery / hidden
//   - distance vs. the wall distance at that angle (1D texture) -> hidden behind walls
Shader "Mimichi/VisionCone"
{
    Properties
    {
        [Header(Periphery (sides))]
        _PeripheryBrightness ("Brightness", Range(0, 1)) = 0.8
        _PeripheryBlur ("Blur (pixels)", Range(0, 10)) = 3
        _PeripheryDesaturation ("Desaturation", Range(0, 1)) = 0.25

        [Header(Hidden (behind and behind walls))]
        _HiddenBrightness ("Brightness", Range(0, 1)) = 0.15
        _HiddenBlur ("Blur (pixels)", Range(0, 10)) = 5
        _HiddenDesaturation ("Desaturation", Range(0, 1)) = 0.8
        _HiddenTint ("Tint", Color) = (0.45, 0.5, 0.7, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass
        {
            Name "VisionCone"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            // Material
            half _PeripheryBrightness;
            half _PeripheryBlur;
            half _PeripheryDesaturation;
            half _HiddenBrightness;
            half _HiddenBlur;
            half _HiddenDesaturation;
            half4 _HiddenTint;

            // Globals (Player_VisionCone)
            float4 _VisionOrigin;    // xyz = player position, w = 1 effect on / 0 off
            float4 _VisionForward;   // xy = facing direction on the XZ plane
            float4 _VisionAngles;    // x = clear half-angle, y = visible half-angle, z = edge softness (deg)
            float4 _VisionDistances; // x = range, y = awareness radius, z = wall bleed
            TEXTURE2D(_VisionOcclusionTex);
            SAMPLER(sampler_VisionOcclusionTex);

            static const float2 kTaps[12] =
            {
                float2( 1.000,  0.000), float2( 0.500,  0.866), float2(-0.500,  0.866),
                float2(-1.000,  0.000), float2(-0.500, -0.866), float2( 0.500, -0.866),
                float2( 0.433,  0.250), float2( 0.000,  0.500), float2(-0.433,  0.250),
                float2(-0.433, -0.250), float2( 0.000, -0.500), float2( 0.433, -0.250)
            };

            half3 SampleColor(float2 uv)
            {
                return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb;
            }

            half3 Blur(float2 uv, half3 center, float radiusPx)
            {
                float2 texel = radiusPx / _ScaledScreenParams.xy;
                half3 sum = center;
                [unroll] for (int i = 0; i < 12; i++)
                    sum += SampleColor(uv + kTaps[i] * texel);
                return sum / 13.0;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half3 color = SampleColor(uv);

                if (_VisionOrigin.w < 0.5)
                    return half4(color, 1);

                // --- World position of this pixel ---
                #if UNITY_REVERSED_Z
                    float depth = SampleSceneDepth(uv);
                #else
                    float depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, SampleSceneDepth(uv));
                #endif
                float3 positionWS = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);

                float2 toPixel = positionWS.xz - _VisionOrigin.xz;
                float dist = length(toPixel);

                // --- Angle zones ---
                float2 dir = dist > 0.0001 ? toPixel / dist : _VisionForward.xy;
                float angleDeg = degrees(acos(clamp(dot(dir, _VisionForward.xy), -1.0, 1.0)));
                float soft = _VisionAngles.z;
                float clear = 1.0 - smoothstep(_VisionAngles.x - soft, _VisionAngles.x + soft, angleDeg);
                float seen  = 1.0 - smoothstep(_VisionAngles.y - soft, _VisionAngles.y + soft, angleDeg);

                // Awareness circle: always visible close to the player.
                float aware = 1.0 - smoothstep(_VisionDistances.y * 0.7, _VisionDistances.y, dist);
                clear = max(clear, aware);
                seen  = max(seen, aware);

                // Max range.
                float inRange = 1.0 - smoothstep(_VisionDistances.x * 0.85, _VisionDistances.x, dist);

                // Walls: compare with the distance to the first wall at this angle.
                float u = frac(atan2(toPixel.y, toPixel.x) / (2.0 * PI));
                float wallDist = SAMPLE_TEXTURE2D_LOD(_VisionOcclusionTex, sampler_VisionOcclusionTex, float2(u, 0.5), 0).r;
                float bleed = _VisionDistances.z;
                float notOccluded = 1.0 - smoothstep(wallDist + bleed, wallDist + bleed + 0.35, dist);

                seen *= inRange * notOccluded;
                clear = min(clear, seen);

                float hidden = 1.0 - seen;              // 0..1
                float periphery = saturate(seen - clear); // 0..1

                // --- Look ---
                float blurPx = _PeripheryBlur * periphery + _HiddenBlur * hidden;
                if (blurPx > 0.05)
                    color = Blur(uv, color, blurPx);

                half lum = dot(color, half3(0.2126, 0.7152, 0.0722));
                half desat = _PeripheryDesaturation * periphery + _HiddenDesaturation * hidden;
                color = lerp(color, lum.xxx, saturate(desat));

                half3 hiddenColor = color * _HiddenTint.rgb * _HiddenBrightness;
                half3 visibleColor = color * lerp(1.0, _PeripheryBrightness, periphery);
                color = lerp(visibleColor, hiddenColor, hidden);

                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
