Shader "Arcanum/WorldSunShadow"
{
    // The shadow a creature throws by the sun (CritterShadow.cs, an option the original does not have): its
    // figure, laid on the ground by its transform. The ground under it takes the light of the sky as in the
    // shadow of a house, once: what lies in the shade already gets no darker.
    Properties
    {
        _MainTex ("Sprite Texture", 2D) = "white" {}
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Blend DstColor Zero, Zero One
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include "WorldLight.hlsl"

            #pragma vertex Vert
            #pragma fragment Frag

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 pixel : TEXCOORD1;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 position = TransformObjectToWorld(UnityFlipSprite(input.positionOS, unity_SpriteProps.xy));
                output.positionCS = TransformWorldToHClip(position);
                output.uv = input.uv;
                output.pixel = ArcPixel(position);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float figure = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).a * ArcOutdoors(ArcTileAt(input.pixel));
                float shade = ArcSunMask(input.pixel).x;
                float3 left = lerp(1.0, _ArcSunShade.rgb, max(shade, figure)) / lerp(1.0, _ArcSunShade.rgb, shade);
                return half4(SRGBToLinear(left), 1.0);
            }
            ENDHLSL
        }
    }
}
