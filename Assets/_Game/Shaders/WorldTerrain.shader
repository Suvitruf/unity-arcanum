Shader "Arcanum/WorldTerrain"
{
    // The ground of a sector (tile.c:tile_draw_iso). The third texture coordinate is the kind of the
    // tile: 0 indoors, 1 outdoors.
    Properties
    {
        _MainTex ("Tiles", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "WorldLight.hlsl"

            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ ARC_SUN_SHADOWS

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 uv : TEXCOORD0;
                float2 pixel : TEXCOORD1;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 position = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(position);
                output.uv = input.uv;
                output.pixel = ArcPixel(position);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float outdoors = step(0.5, input.uv.z);
                float3 light = ArcLight(input.pixel, ARC_GROUND, outdoors);
                #if defined(ARC_SUN_SHADOWS)
                light = ArcInShade(light, ArcSunMask(input.pixel).x * outdoors);
                #endif
                return ArcTint(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv.xy), half4(1, 1, 1, 1), light);
            }
            ENDHLSL
        }
    }
}
