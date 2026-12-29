using UnityEngine;
using UnityEngine.UI;

namespace Arcanum.Runtime.UI
{
    /// <summary>
    /// Renders a zoomed-out top-down view of the current area into the local-map frame: a second orthographic
    /// camera that mirrors the main camera (same scene, wider view) draws to a <see cref="RenderTexture"/> shown
    /// on <see cref="Target"/>. Active only while the local map is open (enabled with its GameObject), so it costs
    /// nothing when closed. Engine equivalent: <c>wmap_ui.c</c> TOWN-mode canvas.
    /// </summary>
    public sealed class LocalMapView : MonoBehaviour
    {
        [Tooltip("The RawImage the map renders into (the canvas frame).")]
        public RawImage Target;

        [Tooltip("How much wider than the main camera to show (1 = same, 3 = zoomed out 3×).")]
        public float ZoomOut = 3f;

        /// <summary>A lens follows its subject without moving the world camera, and without one it shows the middle of
        /// the view. Who the view is on stands under the middle of the lens (<see cref="World.ViewFrame"/>).</summary>
        public Transform Focus { get; set; }

        internal void SetMapLens(Transform subject, bool wide)
        {
            Focus = subject;
            ZoomOut = wide ? 0.7f : 178f / 600f;
        }

        private Camera _cam, _main;
        private RenderTexture _rt;

        private void OnEnable()
        {
            Camera main = _main = Camera.main;
            if (!main || !Target) return;

            if (!_rt) _rt = new RenderTexture(512, 384, 16) { name = "LocalMapRT" };
            if (!_cam)
            {
                _cam = new GameObject("LocalMapCamera").AddComponent<Camera>();
                _cam.transform.SetParent(transform, false);
            }

            _cam.CopyFrom(main);            // same scene/layers/clear as the world camera
            _cam.targetTexture = _rt;       // …but render to the frame, not the screen
            _cam.orthographic = true;
            _cam.orthographicSize = main.orthographicSize * Mathf.Max(0.2f, ZoomOut);
            _cam.depth = main.depth - 1;    // doesn't matter (off-screen target), keep below the main cam
            Target.texture = _rt;
            _cam.enabled = true;
        }

        /// <summary>World position under a 0..1 point of the rendered view (for waypoint plotting).</summary>
        public Vector3 WorldAt(Vector2 uv)
        {
            if (!_cam) return Vector3.zero;
            Vector3 w = _cam.ViewportToWorldPoint(new Vector3(uv.x, uv.y, -_cam.transform.position.z));
            w.z = 0f;
            return w;
        }

        /// <summary>A world position as a 0..1 point of the rendered view (for marker placement).</summary>
        public Vector2 UvOf(Vector3 world)
        {
            if (!_cam) return Vector2.zero;
            Vector3 vp = _cam.WorldToViewportPoint(world);
            return new Vector2(vp.x, vp.y);
        }

        private void OnDisable()
        {
            if (_cam) _cam.enabled = false; // stop rendering while the map is closed
        }

        private void OnDestroy()
        {
            if (_cam) _cam.targetTexture = null;
            if (_rt) Destroy(_rt);
        }

        private void LateUpdate()
        {
            Camera main = _main;
            if (!_cam || !main) return;
            float size = main.orthographicSize;
            Vector3 p = Focus ? Focus.position : main.transform.position + Vector3.up * World.ViewFrame.Rise(size);
            _cam.transform.position = new Vector3(p.x, p.y + World.ViewFrame.LensRise(size), _cam.transform.position.z);
            _cam.orthographicSize = size * Mathf.Max(0.2f, ZoomOut);
        }
    }
}
