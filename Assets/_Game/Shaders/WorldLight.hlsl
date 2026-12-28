#ifndef ARCANUM_WORLD_LIGHT_INCLUDED
#define ARCANUM_WORLD_LIGHT_INCLUDED

// The colour the original multiplies a picture of the world by (arcanum-ce light.c). WorldLightMap.cs
// fills the map: one point for every 40x20 pixels of the ground, ten layers one above the other.
// Everything here is in the original's pixels: x to the right, y down, the centre of tile (0, 0) at zero.
// Colours are the bytes of the original over 255, never linear.

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/GlobalSamplers.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

TEXTURE2D(_ArcLightMap);
TEXTURE2D(_ArcTileTypes);     // 512x512 tiles, wrapped: 1 = outdoors
float4 _ArcLightGrid;         // the pixel of the first point (xy), the number of points (zw)
float4 _ArcLightTexel;        // 1 / size of the texture (xy)
float4 _ArcIndoorColor;
float4 _ArcOutdoorColor;
float _ArcPixelsPerUnit;

#define ARC_CELL float2(40.0, 20.0)
#define ARC_GROUND 0.0        // each layer is followed by the same one for outdoor tiles
#define ARC_OBJECTS 2.0
#define ARC_WALLS_X 4.0
#define ARC_WALLS_Y 6.0
#define ARC_PIXELS 8.0

float2 ArcPixel(float3 positionWS)
{
    return float2(positionWS.x * _ArcPixelsPerUnit + 40.0, -positionWS.y * _ArcPixelsPerUnit);
}

float2 ArcTileAt(float2 pixel)
{
    float across = pixel.x / 40.0, down = pixel.y / 20.0;
    return floor(float2(down - across, down + across) * 0.5 + 0.5);
}

float2 ArcTileCentre(float2 tile)
{
    return float2((tile.y - tile.x) * 40.0, (tile.y + tile.x) * 20.0);
}

float ArcOutdoors(float2 tile)
{
    return LOAD_TEXTURE2D_LOD(_ArcTileTypes, int2(tile) & 511, 0).r > 0.5 ? 1.0 : 0.0;
}

float3 ArcAmbient(float outdoors)
{
    return outdoors > 0.5 ? _ArcOutdoorColor.rgb : _ArcIndoorColor.rgb;
}

// Between the points the engine blends the colours of the corners (tile.c:tile_draw_iso), after each was
// cut at 255. The filter of the texture does the same.
float3 ArcLight(float2 pixel, float layer, float outdoors)
{
    float2 at = (pixel - _ArcLightGrid.xy) / ARC_CELL;
    float2 uv = (at + 0.5 + float2(0.0, (layer + outdoors) * _ArcLightGrid.w)) * _ArcLightTexel.xy;
    float3 light = SAMPLE_TEXTURE2D_LOD(_ArcLightMap, sampler_LinearClamp, uv, 0).rgb;
    bool covered = all(at >= 0.0) && all(at <= _ArcLightGrid.zw - 1.0);
    return covered ? light : ArcAmbient(outdoors);
}

// The light on a thing at its feet (sub_4D89E0). Some pixels have a colour of their own, apart from the points
// around them (WorldLightMap.KeepPixel).
float3 ArcFeetLight(float2 pixel, float outdoors)
{
    float3 light = ArcLight(pixel, ARC_OBJECTS, outdoors);
    float2 whole = floor(pixel + 0.5) - _ArcLightGrid.xy;
    float2 cell = floor(whole / ARC_CELL);
    if (all(cell >= 0.0) && all(cell < _ArcLightGrid.zw))
    {
        int2 at = int2(cell + float2(0.0, ARC_PIXELS * _ArcLightGrid.w));
        float4 indoor = LOAD_TEXTURE2D_LOD(_ArcLightMap, at, 0);
        float4 outdoor = LOAD_TEXTURE2D_LOD(_ArcLightMap, at + int2(0, (int)_ArcLightGrid.w), 0);
        float2 own = float2(indoor.a, outdoor.a) * 255.0 - 1.0;
        if (all(abs(own - (whole - cell * ARC_CELL)) < 0.5)) light = outdoors > 0.5 ? outdoor.rgb : indoor.rgb;
    }
    return light;
}

// sub_4DC210: a wall takes the light along its foot, at the two ends of the picture. rotation is even:
// 0 runs from the top corner of its tile to the right one, 2 from the bottom to the right, 4 from the
// left to the bottom, 6 from the left to the top. 2 and 4 are the outer faces.
float3 ArcWallLight(float2 pixel, float2 tile, float rotation)
{
    bool falls = rotation < 1.0 || (rotation > 3.0 && rotation < 5.0);
    float2 start = rotation < 1.0 ? float2(0.0, -20.0) : rotation < 3.0 ? float2(0.0, 20.0) : float2(-40.0, 0.0);
    float2 edge = float2(40.0, falls ? 20.0 : -20.0);
    float outdoors = rotation > 1.0 && rotation < 5.0 ? 1.0 : ArcOutdoors(tile);
    float layer = falls ? ARC_WALLS_X : ARC_WALLS_Y;

    float2 foot = ArcTileCentre(tile) + start;
    float along = (pixel.x - foot.x) / 40.0;
    float whole = floor(along + 0.001);
    float2 corner = foot + whole * edge;
    return lerp(ArcLight(corner, layer, outdoors), ArcLight(corner + edge, layer, outdoors), saturate(along - whole));
}

// The option of shadows by the sun, which the original does not have. SunShadowMask.cs lays them on the ground
// in one texture. The shaders of the world ask it with the keyword ARC_SUN_SHADOWS only.

TEXTURE2D(_ArcSunMask);       // how much of the sun is taken away (r), and by how high a thing (g)
float4 _ArcSunArea;           // the first pixel of the mask (xy), 1 / its size (zw)
float4 _ArcSunShift;          // where the shadow of a point one pixel above the ground falls (xy)
float4 _ArcSunShade;          // what the shade leaves of the light of the sky (rgb)

#define ARC_TALLEST 512.0     // the height in green goes up to this

// On the ground. x: the shade, 0 to 1; y: the height of what throws it, in pixels.
float2 ArcSunMask(float2 pixel)
{
    float2 uv = (pixel - _ArcSunArea.xy) * _ArcSunArea.zw;
    float2 mask = SAMPLE_TEXTURE2D_LOD(_ArcSunMask, sampler_LinearClamp, uv, 0).rg;
    return all(uv == saturate(uv)) ? float2(mask.x, mask.y * ARC_TALLEST / max(mask.x, 0.01)) : 0.0;
}

// On a thing that stands at a line of the picture: the ray of the sun through this pixel of it goes on to the
// ground. In shade is what lies below the thing that stops the ray.
float ArcSunShadeOn(float2 pixel, float foot)
{
    float height = max(foot - pixel.y, 0.0);
    float2 mask = ArcSunMask(float2(pixel.x, pixel.y + height) + height * _ArcSunShift.xy);
    return mask.x * smoothstep(height, height + 12.0, mask.y);
}

// The shade takes from the light of the sky. A lamp beside it shines on.
float3 ArcInShade(float3 light, float shade)
{
    return light - min(light, _ArcOutdoorColor.rgb) * (1.0 - _ArcSunShade.rgb) * shade;
}

// How bright the ground behind a see-through picture is taken to be, before the light
#define ARC_BEHIND 0.15

// The engine multiplies bytes. In linear space the product of two dark colours comes out too dark.
// It blends bytes as well, and in linear space a see-through picture comes out too strong. The bytes, squared, are
// (part * colour + (1 - part) * ground)^2; the product of the two is laid along a straight line of ground^2, which
// the blending of the hardware can do. The line fits at ARC_BEHIND (documentation_unity/roofs-and-walls.md, "The picture").
half4 ArcTint(half4 texel, half4 tint, float3 light)
{
    float3 colour = LinearToSRGB(texel.rgb) * LinearToSRGB(tint.rgb);
    float part = tint.a;
    UNITY_BRANCH
    if (part < 1.0)
    {
        float bright = dot(colour, 1.0 / 3.0), behind = max(ARC_BEHIND, bright / 1.9), both = part * (1.0 - part);
        float ratio = bright / behind;
        float3 added = part * part * colour * colour + both * behind * max(2.0 * colour - ratio * behind, 0.0);
        part = 1.0 - (1.0 - part) * (1.0 - part) - both * ratio;
        colour = sqrt(added / max(part, 1e-3));
    }
    return half4(SRGBToLinear(colour * light), texel.a * part);
}

#endif
