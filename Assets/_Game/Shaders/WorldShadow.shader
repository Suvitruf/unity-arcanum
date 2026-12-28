Shader "Arcanum/WorldShadow"
{
    // The shadow under a creature (light.c:shadow_apply, object.c:716): the art is subtracted, four tenths
    // as bright as the ambient colour of the tile. The engine subtracts bytes. The target here is linear,
    // so what is taken away is a line fitted to that: target * alpha - rgb, within 12 of 255 for a ground of
    // common brightness and 18 for a white one.
    Properties
    {
        _MainTex ("Sprite Texture", 2D) = "white" {}
        [HideInInspector] _Color ("Tint", Color) = (1,1,1,1)
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        _Strength ("Strength", Float) = 0.4
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        BlendOp RevSub, Add
        Blend One SrcAlpha, Zero One
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include "WorldLight.hlsl"

            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_vertex _ ARC_SUN_SHADOWS

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 taken : TEXCOORD1;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Strength;
            CBUFFER_END

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(UnityFlipSprite(input.positionOS, unity_SpriteProps.xy));
                output.uv = input.uv;
                float2 feet = ArcPixel(TransformObjectToWorld(float3(0.0, 0.0, 0.0)));
                float outdoors = ArcOutdoors(ArcTileAt(feet));
                float3 ambient = ArcAmbient(outdoors);
                #if defined(ARC_SUN_SHADOWS)
                ambient = ArcInShade(ambient, ArcSunMask(feet).x * outdoors); // the ground there is dark already
                #endif
                float grey = dot(ambient, float3(0.30, 0.59, 0.11));
                half4 tint = input.color * _Color * unity_SpriteColor;
                output.taken = LinearToSRGB(tint.rgb) * tint.a * grey * _Strength;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 texel = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                float taken = LinearToSRGB(texel.rgb).g * input.taken.g * texel.a;
                float kept = 1.0 - taken * (2.974 - taken * 3.163);
                float cut = taken * (0.140 - taken * 0.025);
                return half4(cut, cut, cut, kept);
            }
            ENDHLSL
        }
    }
}
