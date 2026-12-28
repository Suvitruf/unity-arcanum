using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Arcanum.Runtime.World
{
    /// <summary>The shadows the sun throws on the visible ground, in one texture: how much of the sun is taken away,
    /// and by how high a thing. Where two shadows meet the greater one stays, so they never add up. The shaders of
    /// the world read it (<c>Shaders/WorldLight.hlsl</c>). It lies on the ground, not on the screen: while the view
    /// moves inside it, and the sun has not moved, it is kept.</summary>
    internal sealed class SunShadowMask : IDisposable
    {
        private const int Spare = 160;         // pixels around the view, so that a walk does not need a new one at every step
        private const int Ahead = 24;          // the view of the next frame has to be on it too
        private const int Finest = 2;          // pixels of the original to one of the mask
        private const int Largest = 2560;      // pixels of the mask a side
        private const int Block = 16;          // its size goes by so many
        private const int Copy = 0, Lay = 1, Soften = 2; // the passes of the shader

        // The sun goes this far before the shadows follow: two pixels at the top of the highest trees.
        private const float Step = 0.0055f;

        private static readonly int MaskId = Shader.PropertyToID("_ArcSunMask"), RawId = Shader.PropertyToID("_ArcSunRaw");
        private static readonly int AreaId = Shader.PropertyToID("_ArcSunArea"), ShiftId = Shader.PropertyToID("_ArcSunShift"), NearId = Shader.PropertyToID("_ArcSunNear");
        private static readonly int ShapesId = Shader.PropertyToID("_ArcSunShapes");

        private readonly Material _material = new Material(Shader.Find("Arcanum/WorldSunMask")) { name = "World: shadows by the sun" };
        private readonly CommandBuffer _commands = new CommandBuffer { name = "Shadows by the sun" };
        private readonly GraphicsFormat _format = SystemInfo.IsFormatSupported(GraphicsFormat.R8G8_UNorm, GraphicsFormatUsage.Blend)
            ? GraphicsFormat.R8G8_UNorm : GraphicsFormat.R8G8B8A8_UNorm;

        private RenderTexture _mask;
        private int _texel; // pixels of the original to one of the mask: 2, more for a view from afar

        /// <summary>The part of the picture it covers, in pixels of the original.</summary>
        public RectInt Area { get; private set; }

        /// <summary><see cref="SunShadow.Shift"/> as it was laid.</summary>
        public Vector2 Shift { get; private set; }

        public RenderTexture Texture => _mask;

        public ShadowShapes Shapes { get; } = new ShadowShapes();

        /// <summary>Whether a view can be covered without loss.</summary>
        public static bool IsFine(RectInt view) => TexelOf(view) == Finest;

        public bool Covers(RectInt view)
            => _mask && _mask.IsCreated() && _texel == TexelOf(view) && view.xMin - Ahead >= Area.xMin && view.yMin - Ahead >= Area.yMin
                && view.xMax + Ahead <= Area.xMax && view.yMax + Ahead <= Area.yMax;

        public bool IsLaidFor(Vector2 shift) => (shift - Shift).sqrMagnitude < Step * Step;

        /// <summary>Moves the mask to a view. Its corner stays on a grid of whole texels: the edges of the shadows do
        /// not crawl while the view moves.</summary>
        public void Cover(RectInt view)
        {
            int texel = TexelOf(view), block = texel * Block;
            int width = SizeFor(view.width, Area.width), height = SizeFor(view.height, Area.height);
            _texel = texel;
            Area = new RectInt(WorldLightMap.FloorDiv(view.xMin - Spare, block) * block, WorldLightMap.FloorDiv(view.yMin - Spare, block) * block, width, height);
            width /= texel;
            height /= texel;
            if (_mask && _mask.width == width && _mask.height == height) return;
            Release();
            _mask = new RenderTexture(width, height, 0, _format)
            {
                name = "SunShadows",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };

            // The edges of a view are rounded, and it may be a pixel wider in the next frame: that is no reason for a new texture.
            int SizeFor(int seen, int now)
            {
                int needed = (WorldLightMap.CeilDiv(seen + 2 * Spare, block) + 1) * block;
                return texel == _texel && now == needed + block ? now : needed;
            }
        }

        public void Draw(Vector2 shift, List<SectorShadows> sectors)
        {
            Shift = shift;
            _commands.Clear();
            Shapes.Draw(_commands, _material, Copy);
            _commands.SetGlobalVector(AreaId, new Vector4(Area.xMin, Area.yMin, 1f / Area.width, 1f / Area.height));
            _commands.SetGlobalVector(ShiftId, shift);
            _commands.GetTemporaryRT(RawId, _mask.width, _mask.height, 0, FilterMode.Bilinear, _format);
            _commands.SetRenderTarget(RawId, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            _commands.ClearRenderTarget(false, true, Color.clear);
            _commands.SetGlobalTexture(ShapesId, Shapes.Texture);
            foreach (SectorShadows sector in sectors) sector.Draw(_commands, _material, Lay);
            float across = 0.5f / _mask.width, down = 0.5f / _mask.height;
            _commands.SetGlobalVector(NearId, new Vector4(-across, -down, across, down));
            _commands.SetRenderTarget(_mask, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            _commands.DrawProcedural(Matrix4x4.identity, _material, Soften, MeshTopology.Triangles, 3);
            _commands.ReleaseTemporaryRT(RawId);
            _commands.SetGlobalTexture(MaskId, _mask);
            Graphics.ExecuteCommandBuffer(_commands);
        }

        public void Dispose()
        {
            Release();
            Shapes.Dispose();
            _commands.Dispose();
            UnityEngine.Object.Destroy(_material);
        }

        private static int TexelOf(RectInt view)
        {
            int texel = Finest;
            while ((Mathf.Max(view.width, view.height) + 2 * Spare) / texel > Largest) texel *= 2;
            return texel;
        }

        private void Release()
        {
            if (!_mask) return;
            _mask.Release();
            UnityEngine.Object.Destroy(_mask);
        }
    }
}
