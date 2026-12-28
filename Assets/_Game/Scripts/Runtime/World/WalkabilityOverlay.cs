using System;
using ApanasikDI;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Shows/hides the pathfinding walkability mesh at runtime, driven by
    /// <see cref="DebugFlags.ShowWalkabilityOverlay"/>. Press the walkability action (F1) to flip it.
    /// Build the mesh only while visible, coalescing streamed sectors and door changes.
    /// </summary>
    [RequireComponent(typeof(MeshRenderer), typeof(MeshFilter))]
    public sealed class WalkabilityOverlay : MonoBehaviour
    {
        [Inject] private Controls.InputMap _keys;

        private MeshRenderer _renderer;
        private Mesh _mesh;
        private Material _material;
        private Action<Mesh> _build;
        private bool _dirty;

        public void Init(Action<Mesh> build, Material material)
        {
            _build = build;
            _mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            if (material) _material = new Material(material) { mainTexture = Texture2D.whiteTexture };
            GetComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = GetComponent<MeshRenderer>();
            _renderer.sharedMaterial = _material;
            _renderer.sortingOrder = 30000;
            _renderer.enabled = false;
        }

        public void Invalidate() => _dirty = true;

        private void Update()
        {
            if (_keys.DownGlobal(Controls.GameAction.ToggleWalkability))
                DebugFlags.ShowWalkabilityOverlay = !DebugFlags.ShowWalkabilityOverlay;

            bool visible = DebugFlags.ShowWalkabilityOverlay;
            if (visible && _dirty)
            {
                _build(_mesh);
                _dirty = false;
            }
            if (_renderer.enabled != visible) _renderer.enabled = visible;
        }

        private void OnDestroy()
        {
            if (_mesh) Destroy(_mesh);
            if (_material) Destroy(_material);
        }
    }
}
