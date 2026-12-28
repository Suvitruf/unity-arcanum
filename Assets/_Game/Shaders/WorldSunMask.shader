Shader "Arcanum/WorldSunMask"
{
    // The shadows the sun throws on the ground (SunShadowMask.cs), in the pixels of the original. Red: how much of
    // the sun is taken away; green: the height of what takes it. The original has nothing of the kind.
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off
        ZTest Always

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "WorldLight.hlsl"

        // The mask is kept with the first line at the top, as the picture of the original.
        float4 MaskPosition(float2 uv)
        {
            float2 position = uv * 2.0 - 1.0;
            #if UNITY_UV_STARTS_AT_TOP
            position.y = -position.y;
            #endif
            return float4(position, 0.5, 1.0);
        }
        ENDHLSL

        Pass
        {
            // ShadowShapes.cs: what a picture covers, at half its size.
            Name "Copy"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            TEXTURE2D(_Picture);
            float4 _From, _To; // the first corner (xy) and the size (zw), in the picture and in the texture of the shapes
            float4 _Near;      // half a pixel of the picture to the left and down (xy), to the right and up (zw)
            float4 _Within;    // the middle of its first pixel (xy) and of its last (zw)

            Varyings Vert(uint id : SV_VertexID)
            {
                Varyings output;
                float2 corner = float2(id == 1 || id == 2 || id == 4, id == 2 || id == 4 || id == 5);
                output.uv = _From.xy + corner * _From.zw;
                output.positionCS = MaskPosition(_To.xy + corner * _To.zw);
                return output;
            }

            half Covered(float2 uv)
            {
                return SAMPLE_TEXTURE2D(_Picture, sampler_PointClamp, clamp(uv, _Within.xy, _Within.zw)).a;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return 0.25 * (Covered(input.uv + _Near.xy) + Covered(input.uv + _Near.zy)
                    + Covered(input.uv + _Near.xw) + Covered(input.uv + _Near.zw));
            }
            ENDHLSL
        }

        Pass
        {
            // SectorShadows.cs: the pictures of the things that stand, each pixel moved from the ground under it
            // away from the sun by its height.
            Name "Lay"
            BlendOp Max
            Blend One One

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            struct Attributes
            {
                float3 ground : POSITION; // z: the height
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 uv : TEXCOORD0;
            };

            TEXTURE2D(_ArcSunShapes);

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float2 fallen = input.ground.xy + input.ground.z * _ArcSunShift.xy;
                output.positionCS = MaskPosition((fallen - _ArcSunArea.xy) * _ArcSunArea.zw);
                output.uv = float3(input.uv, input.ground.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // What lies below the foot is the ground the thing takes up.
                float taken = SAMPLE_TEXTURE2D(_ArcSunShapes, sampler_LinearClamp, input.uv.xy).r * step(0.0, input.uv.z);
                return half4(taken, taken * input.uv.z / ARC_TALLEST, 0.0, 0.0);
            }
            ENDHLSL
        }

        Pass
        {
            // Each point with its neighbours, 1 2 1 across and down: four samples between the points do it.
            Name "Soften"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            TEXTURE2D(_ArcSunRaw);
            float4 _ArcSunNear; // half a point to the left and up (xy), to the right and down (zw)

            Varyings Vert(uint id : SV_VertexID)
            {
                Varyings output;
                output.uv = float2((id << 1) & 2, id & 2);
                output.positionCS = MaskPosition(output.uv);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                return 0.25 * (SAMPLE_TEXTURE2D(_ArcSunRaw, sampler_LinearClamp, input.uv + _ArcSunNear.xy)
                    + SAMPLE_TEXTURE2D(_ArcSunRaw, sampler_LinearClamp, input.uv + _ArcSunNear.zy)
                    + SAMPLE_TEXTURE2D(_ArcSunRaw, sampler_LinearClamp, input.uv + _ArcSunNear.xw)
                    + SAMPLE_TEXTURE2D(_ArcSunRaw, sampler_LinearClamp, input.uv + _ArcSunNear.zw));
            }
            ENDHLSL
        }
    }
}
