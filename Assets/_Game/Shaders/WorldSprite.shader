Shader "Arcanum/WorldSprite"
{
    // A picture standing in the world: one colour for the whole of it, by the rule of its kind
    // (light.c:sub_4DC210). ArcanumSectorDemo.WorldLight.cs makes one material for each rule.
    Properties
    {
        _MainTex ("Sprite Texture", 2D) = "white" {}
        [HideInInspector] _Color ("Tint", Color) = (1,1,1,1)
        [HideInInspector] _RendererColor ("RendererColor", Color) = (1,1,1,1)
        // x: 0 its own colours, 1 the light at its feet, 2 outdoor light only (roofs), 3 a wall; y: the wall's rotation;
        // z: the shadows of the sun fall on it (an option): 0 not at all, 1 as it stands, 2 as it lies on the ground
        _Rule ("Rule", Vector) = (1,0,1,0)
        // The place a door takes its light from: pixels from the centre of its tile, and the tile (zw)
        _Place ("Place", Vector) = (0,0,0,0)
        [ToggleUI] _FromTile ("From the centre of the tile", Float) = 0
        // How much of the picture is left at its corners: top left, top right, bottom right, bottom left. Set for one
        // picture at a time, a roof or a wall in front of the player (CornerFade.cs), with the place of the picture
        // around its origin in units of the world: the bottom left corner (xy), 1 / size (zw)
        [HideInInspector] _Corners ("Corners", Vector) = (1,1,1,1)
        [HideInInspector] _Frame ("Frame", Vector) = (0,0,0,0)
        // In shallow water (ShallowWater.cs): how much lower it is drawn, in units of the world (x), how much of the
        // picture is under water, as a share of its height from below (y), and what is left of that part (z)
        [HideInInspector] _Sunk ("Sunk", Vector) = (0,0,0,0)
        [ToggleUI] _Grey ("Without colours", Float) = 0 // turned to stone
        // How it is laid over what is behind it: seen through (5, 10), added (5, 1) or multiplied (2, 10)
        [HideInInspector] _Over ("Over", Float) = 5
        [HideInInspector] _Behind ("Behind", Float) = 10
    }
    SubShader
    {
        // Joined into one mesh, pictures would lose their origins, which the light and _Frame are measured from.
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" "DisableBatching"="True" }
        Blend [_Over] [_Behind], One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include "WorldLight.hlsl"

            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ ARC_SUN_SHADOWS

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
                float3 light : TEXCOORD1;
                float2 at : TEXCOORD2; // in the picture, from the bottom left to the top right
                #if defined(ARC_SUN_SHADOWS)
                float4 stand : TEXCOORD3; // the pixel (xy), the line it stands at (z), whether the shade falls on it (w)
                #endif
                half4 color : COLOR;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _Rule;
                float4 _Place;
                float _FromTile;
                float4 _Corners;
                float4 _Frame;
                float4 _Sunk;
                float _Grey;
                float _Over;
                float _Behind;
            CBUFFER_END

            float3 LightOf(float3 vertexWS, float3 originWS)
            {
                if (_Rule.x < 0.5) return 1.0;
                if (_Rule.x > 1.5 && _Rule.x < 2.5) return ArcAmbient(1.0);
                float2 feet = ArcPixel(originWS);
                float2 tile = ArcTileAt(feet);
                if (_Rule.x > 2.5) return ArcWallLight(ArcPixel(vertexWS), tile, _Rule.y);
                if (_FromTile > 0.5) feet = ArcTileCentre(tile) + _Place.xy;
                return ArcFeetLight(feet, ArcOutdoors(tile + _Place.zw));
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 position = TransformObjectToWorld(UnityFlipSprite(input.positionOS, unity_SpriteProps.xy));
                float3 origin = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
                output.at = (position.xy - origin.xy - _Frame.xy) * _Frame.zw;
                position.y -= _Sunk.x;
                output.positionCS = TransformWorldToHClip(position);
                output.uv = input.uv;
                output.color = input.color * _Color * unity_SpriteColor;
                output.light = LightOf(position, origin);
                #if defined(ARC_SUN_SHADOWS)
                float2 feet = ArcPixel(origin);
                output.stand = float4(ArcPixel(position), _Rule.z > 1.5 ? -1e6 : feet.y, _Rule.z > 0.5 ? ArcOutdoors(ArcTileAt(feet)) : 0.0);
                #endif
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 light = input.light;
                #if defined(ARC_SUN_SHADOWS)
                UNITY_BRANCH
                if (input.stand.w > 0.5) light = ArcInShade(light, ArcSunShadeOn(input.stand.xy, input.stand.z));
                #endif
                half4 color = input.color;
                color.a *= lerp(lerp(_Corners.w, _Corners.z, input.at.x), lerp(_Corners.x, _Corners.y, input.at.x), input.at.y);
                if (input.at.y < _Sunk.y) color.a *= _Sunk.z;
                half4 texel = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                // tig_color_rgb_to_grayscale counts in bytes
                if (_Grey > 0.5) texel.rgb = SRGBToLinear(dot(LinearToSRGB(texel.rgb), float3(77.0, 150.0, 28.0) / 255.0).xxx);
                color = ArcTint(texel, color, light);
                if (_Over < 2.5) color.rgb *= color.a; // multiplied: there is no other factor left for what is not drawn
                return color;
            }
            ENDHLSL
        }
    }
}
