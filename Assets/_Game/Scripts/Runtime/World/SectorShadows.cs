using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Arcanum.Runtime.World
{
    /// <summary>Everything of one sector that throws a shadow by the sun, as one mesh: four corners a picture.</summary>
    internal sealed class SectorShadows : IDisposable
    {
        private const MeshUpdateFlags AsItIs = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices
            | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        private static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        };

        private static readonly List<int> Indices = new List<int>(); // the same for all, as many as the largest needs

        private readonly Mesh _mesh = new Mesh { name = "Shadows of a sector" };

        /// <summary>The state of the sector it was built from (<see cref="WorldState.FixtureRevision"/>).</summary>
        public int Revision { get; private set; }

        /// <summary>How many pictures it holds.</summary>
        public int Count { get; private set; }

        public void Build(List<StandingPicture.Corner> corners, int revision)
        {
            Revision = revision;
            Count = corners.Count / 4;
            for (int corner = Indices.Count / 6 * 4; corner < corners.Count; corner += 4)
            {
                Indices.Add(corner);
                Indices.Add(corner + 1);
                Indices.Add(corner + 2);
                Indices.Add(corner);
                Indices.Add(corner + 2);
                Indices.Add(corner + 3);
            }

            _mesh.Clear();
            _mesh.SetVertexBufferParams(corners.Count, Layout);
            _mesh.SetVertexBufferData(corners, 0, 0, corners.Count, 0, AsItIs);
            _mesh.SetIndexBufferParams(Count * 6, IndexFormat.UInt32);
            _mesh.SetIndexBufferData(Indices, 0, 0, Count * 6, AsItIs);
            _mesh.SetSubMesh(0, new SubMeshDescriptor(0, Count * 6), AsItIs);
        }

        public void Draw(CommandBuffer commands, Material material, int pass)
        {
            if (Count > 0) commands.DrawMesh(_mesh, Matrix4x4.identity, material, 0, pass);
        }

        public void Dispose() => UnityEngine.Object.Destroy(_mesh);
    }
}
