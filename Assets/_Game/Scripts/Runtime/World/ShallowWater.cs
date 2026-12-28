using System;
using System.Collections.Generic;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Bogs and sewers. What stands in shallow water is drawn 15 pixels lower, and of the lowest 15 of its picture little
    /// more than a third is left (OF_WADING; <c>sub_444270</c> 0x444270 and <c>object_draw</c> 0x43BD78, object.c).
    /// </summary>
    internal sealed class ShallowWater
    {
        private const float LeftUnderWater = 92f / 255f;

        private static readonly int SunkId = Shader.PropertyToID("_Sunk"), FrameId = Shader.PropertyToID("_Frame");

        private sealed class Wader
        {
            public WorldObject Body;
            public SpriteRenderer View; // the one that is drawn as sunk now, with this picture
            public Sprite Picture;
            public float Scale;
            public bool IsFlat, IsBlended;
        }

        private readonly WorldState _world;
        private readonly Func<Vector2Int, bool> _isWater;
        private readonly List<Wader> _waders = new List<Wader>();
        private readonly HashSet<WorldObject> _known = new HashSet<WorldObject>(); // the bodies of the list
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private WorldObject _player;
        private Vector2Int _playerTile;

        /// <param name="isWater">Whether the ground of a tile gives way (<c>tile_is_sinkable</c>, 0x4D71A0).</param>
        public ShallowWater(WorldState world, Func<Vector2Int, bool> isWater)
        {
            _world = world;
            _isWater = isWater;
            world.Placed += Place;
        }

        /// <summary>To be told every frame, once everything has moved, where the player stands: nobody places the player.</summary>
        public void Step(WorldObject player, Vector2Int tile)
        {
            if (player && (!ReferenceEquals(player, _player) || tile != _playerTile))
            {
                _player = player;
                _playerTile = tile;
                Place(player, tile, isAsStored: false);
            }

            for (int i = _waders.Count - 1; i >= 0; i--)
            {
                Wader wader = _waders[i];
                WorldObject body = wader.Body;
                bool isHere = body && (body.IsIndexedBy(_world) || ReferenceEquals(body, _player));
                Show(wader, isHere && body.IsSunk ? body.View : null);
                if (isHere && body.IsWading) continue;
                _waders.RemoveAt(i);
                _known.Remove(body);
            }
        }

        // Things of the map keep what its author gave them: a boat or a reed does not sink. A creature would be wet from its
        // first step on, so it is at once; in the original one that waits in a sewer stands on the water until then.
        private void Place(WorldObject body, Vector2Int tile, bool isAsStored)
        {
            if ((body.ObjectFlags & WorldObject.NeverWades) == 0 && (!isAsStored || WorldState.IsCritter(body)))
                body.ObjectFlags = _isWater(tile) ? body.ObjectFlags | WorldObject.Wading : body.ObjectFlags & ~WorldObject.Wading;
            if (body.IsWading && _known.Add(body)) _waders.Add(new Wader { Body = body });
        }

        // The shader has to know where the picture ends below, and each picture of a creature ends elsewhere.
        private void Show(Wader wader, SpriteRenderer view)
        {
            Sprite picture = view ? view.sprite : null;
            if (!picture) view = null;
            if (wader.View && !ReferenceEquals(wader.View, view)) wader.View.SetPropertyBlock(null); // drawn with the others again
            WorldObject body = wader.Body;
            if (view && (!ReferenceEquals(wader.View, view) || !ReferenceEquals(wader.Picture, picture)
                || wader.IsFlat != body.IsFlat || wader.IsBlended != body.IsBlended || wader.Scale != body.DrawnScale))
            {
                wader.IsFlat = body.IsFlat;
                wader.IsBlended = body.IsBlended;
                wader.Scale = body.DrawnScale;
                Bounds bounds = view.bounds;
                Vector3 corner = bounds.min - view.transform.position;
                float depth = WorldObject.WadingDepth / _world.PixelsPerUnit;
                _block.SetVector(FrameId, new Vector4(corner.x, corner.y, 1f / bounds.size.x, 1f / bounds.size.y));
                // What lies on the ground is under water with all of it. Of a picture that is added to the ground nothing is lost.
                _block.SetVector(SunkId, new Vector4(depth, wader.IsFlat ? 2f : depth / bounds.size.y, wader.IsBlended ? 1f : LeftUnderWater, 0f));
                view.SetPropertyBlock(_block);
            }

            wader.View = view;
            wader.Picture = picture;
        }
    }
}
