using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Arcanum.Runtime.World
{
    /// <summary>The shapes of the pictures that throw a shadow, at half their size, in one texture. A picture of the
    /// game is a texture of its own, and the shadows of a street would be 800 draw calls; with this a sector is one.
    /// A shape is copied by the GPU when it is first asked for.</summary>
    internal sealed class ShadowShapes : IDisposable
    {
        /// <summary>The most crowded town takes two thirds of it, seen from twice as far.</summary>
        internal const int Side = 2048;

        private const int Gap = 2; // room for the rim of two neighbours

        private static readonly int PictureId = Shader.PropertyToID("_Picture"), FromId = Shader.PropertyToID("_From");
        private static readonly int ToId = Shader.PropertyToID("_To"), NearId = Shader.PropertyToID("_Near");
        private static readonly int WithinId = Shader.PropertyToID("_Within");

        private readonly Dictionary<Sprite, Rect> _places = new Dictionary<Sprite, Rect>();
        private readonly List<(Sprite Sprite, Rect Place)> _new = new List<(Sprite, Rect)>();
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private int _x, _y, _rowHeight;
        private bool _isEmpty = true;

        public RenderTexture Texture { get; } = new RenderTexture(Side, Side, 0, GraphicsFormat.R8_UNorm)
        {
            name = "ShadowShapes",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };

        /// <summary>A shape has found no room since the last <see cref="Clear"/>.</summary>
        public bool IsFull { get; private set; }

        /// <summary>The GPU has dropped the texture, as it may when a device wakes up.</summary>
        public bool IsLost => !_isEmpty && !Texture.IsCreated();

        /// <summary>Starts anew. The places given out so far are void.</summary>
        public void Clear()
        {
            _places.Clear();
            _new.Clear();
            _x = _y = _rowHeight = 0;
            _isEmpty = true;
            IsFull = false;
        }

        /// <summary>Where the shape of a picture lies, in the coordinates of the texture. False if there is no room.</summary>
        public bool TryPlace(Sprite sprite, out Rect place)
        {
            if (_places.TryGetValue(sprite, out place)) return true;
            Rect picture = sprite.rect;
            if (!TryTake(Mathf.CeilToInt(picture.width / 2f), Mathf.CeilToInt(picture.height / 2f), out Vector2Int corner)) return false;
            place = new Rect((float)corner.x / Side, (float)corner.y / Side, picture.width / 2f / Side, picture.height / 2f / Side);
            _places.Add(sprite, place);
            _new.Add((sprite, place));
            return true;
        }

        /// <summary>In rows, from the first corner on.</summary>
        internal bool TryTake(int width, int height, out Vector2Int corner)
        {
            if (_x + width > Side)
            {
                _x = 0;
                _y += _rowHeight;
                _rowHeight = 0;
            }

            corner = new Vector2Int(_x, _y);
            if (width > Side || _y + height > Side)
            {
                IsFull = true;
                return false;
            }

            _x += width + Gap;
            _rowHeight = Mathf.Max(_rowHeight, height + Gap);
            return true;
        }

        /// <summary>Copies the shapes asked for since the last time.</summary>
        public void Draw(CommandBuffer commands, Material material, int pass)
        {
            if (_new.Count == 0) return;
            commands.SetRenderTarget(Texture, _isEmpty ? RenderBufferLoadAction.DontCare : RenderBufferLoadAction.Load, RenderBufferStoreAction.Store);
            if (_isEmpty) commands.ClearRenderTarget(false, true, Color.clear);
            _isEmpty = false;
            foreach ((Sprite sprite, Rect place) in _new)
            {
                // Two pixels of the picture to one here, an odd last one as well, and a rim of one all around with the
                // last pixels once more: the pieces of a wall end at the edge of their pictures and have to join.
                Texture2D picture = sprite.texture;
                Rect rect = sprite.rect;
                var pixel = new Vector2(1f / picture.width, 1f / picture.height);
                int width = Mathf.CeilToInt(rect.width / 2f) + 2, height = Mathf.CeilToInt(rect.height / 2f) + 2;
                _block.SetTexture(PictureId, picture);
                _block.SetVector(FromId, new Vector4((rect.x - 2f) * pixel.x, (rect.y - 2f) * pixel.y, 2 * width * pixel.x, 2 * height * pixel.y));
                _block.SetVector(ToId, new Vector4(place.x - 1f / Side, place.y - 1f / Side, (float)width / Side, (float)height / Side));
                _block.SetVector(NearId, new Vector4(-pixel.x, -pixel.y, pixel.x, pixel.y) * 0.5f);
                _block.SetVector(WithinId, new Vector4((rect.xMin + 0.5f) * pixel.x, (rect.yMin + 0.5f) * pixel.y, (rect.xMax - 0.5f) * pixel.x, (rect.yMax - 0.5f) * pixel.y));
                commands.DrawProcedural(Matrix4x4.identity, material, pass, MeshTopology.Triangles, 6, 1, _block);
            }

            _new.Clear();
        }

        public void Dispose()
        {
            Texture.Release();
            UnityEngine.Object.Destroy(Texture);
        }
    }
}
