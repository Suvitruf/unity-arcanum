using Arcanum.Formats.Art;
using UnityEngine;

namespace Arcanum.Runtime.Art
{
    /// <summary>Uploads a decoded <see cref="BmpImage"/> (RGBA32, row 0 = bottom — matching Unity) into a Texture2D.</summary>
    public static class BmpTexture
    {
        public static Texture2D ToTexture(BmpImage img, string name = null)
        {
            var tex = new Texture2D(img.Width, img.Height, TextureFormat.RGBA32, mipChain: false)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            tex.LoadRawTextureData(img.Rgba); // RGBA32, bottom-up — identical to the texture's native layout
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return tex;
        }
    }
}
