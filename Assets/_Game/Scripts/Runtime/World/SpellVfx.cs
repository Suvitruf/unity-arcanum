using System;
using Arcanum.Magick;
using Arcanum.Runtime.Combat;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// A single, reusable spell visual. Given real art frames it plays an animated <c>.art</c> (a missile that
    /// flies caster→target, or an impact/cast clip that plays once); with no frames it falls back to an animated
    /// procedural effect (a college-tinted glowing orb / expanding burst). Designed to be POOLED: it never
    /// destroys itself — on completion it invokes a done-callback (which the pool lease disposes, returning it
    /// here). Created via <see cref="Create"/>, rented through the DI object pool (<c>SpellVfxPlayer</c>).
    /// </summary>
    public sealed class SpellVfx : MonoBehaviour
    {
        private const float FlashDuration = 0.35f;
        private const float StepSeconds = 0.035f;
        internal const int DefaultStride = 4; // samples of the path at a time, "Proj Speed" in the data
        private int _samples, _stride;

        // path_make_straight includes both endpoints. Each pair of signed offsets takes
        // two bytes in the original 200-byte path. A shot on the same tile needs no path.
        internal static int SpellFlightSamples(Vector2Int delta)
        {
            if (delta == Vector2Int.zero) return 0;
            return CombatGeometry.HasStraightPath(Vector2Int.zero, delta) ? CombatGeometry.PathPixels(delta) / 10 + 1 : -1;
        }

        internal static int SpellFlightTicks(Vector2Int delta, int speed)
        {
            int samples = SpellFlightSamples(delta);
            int steps = speed > 0 ? speed : DefaultStride;
            return samples <= 0 ? samples : (samples + steps - 1) / steps;
        }

        // First move on the next animation update, then 35 ms per group. The final
        // sample stays on the destination for one frame of the projectile art.
        internal static float SpellFlightDuration(int ticks, float fps)
            => ticks <= 0 ? 0f : (ticks - 1) * StepSeconds + (fps > 0 ? Mathf.Floor(1000f / fps) : 100f) * 0.001f;

        private int SamplesReached => _t <= 0f ? 0 :
            Mathf.Min(_samples, (1 + Mathf.FloorToInt(_t / StepSeconds)) * _stride);

        private void PositionProjectile()
        {
            Vector3 at = Vector3.Lerp(_from, _to, (SamplesReached * 10 - 1f) / ((_samples - 1) * 10));
            transform.position = at;
            _put?.Invoke(_sr, at);
        }

        private SpriteRenderer _sr;
        private SpriteRenderer _back, _anchorRenderer;
        private WorldObject _anchor;
        private SpellFxLayer _layer;
        private Material _normalMaterial;
        private Sprite[] _backFrames;
        private float _backFps;
        private float _scale = 1f;
        private bool _authored;
        private bool _reverse;

        private enum Mode { Idle, Projectile, Missile, Flash, Loop }

        private Mode _mode;
        private Vector3 _from, _to;
        private Color _color;
        private float _t, _dur;
        private Action _onDone;
        private Action<float> _onProgress;
        private Action<SpriteRenderer, Vector3> _put;
        private Func<SpriteRenderer, int, bool> _fly;
        private Action<int> _onFrame;
        private int _lastReportedFrame;
        public float Elapsed => _t;
        internal bool IsMissile => _mode == Mode.Projectile || _mode == Mode.Missile;
        private Sprite[] _frames; // real animated art; null ⇒ procedural
        private float _fps;
        private Transform _follow; // a flash tracks this each frame (caster/target), so it moves with them
        private bool _hadFollow;   // loop was attached to a live transform — if it dies, the loop dies with it

        public static SpellVfx Create()
        {
            // An object of the scene, not of a sector: it outlives a change of map and goes with the session.
            var go = new GameObject("SpellVfx");
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = DrawOrder.EffectLayer;
            Material normal = sr.sharedMaterial;
            Material add = AdditiveMaterial();
            if (add != null) sr.sharedMaterial = add; // spell eye-candy is authored additive — see note below
            var vfx = go.AddComponent<SpellVfx>();
            vfx._sr = sr;
            vfx._normalMaterial = normal;
            go.SetActive(false);
            return vfx;
        }

        // Spell eye-candy art is authored for ADDITIVE compositing: bright sparks on a black field, where the black
        // is meant to drop out and the bright bits glow. With the default alpha material the black renders as a murky
        // opaque block (the "colourless" effect). Arcanum/SpriteAdditive puts it onto the ground
        // correctly (what glows on the map itself has WorldMaterials.Additive, which knows water and houses too).
        // Shared (no per-instance state — colour rides on SpriteRenderer.color), so all pooled VFX use one material.
        private static Material _additiveMaterial;

        private static Material AdditiveMaterial()
        {
            if (_additiveMaterial == null)
            {
                Shader sh = Shader.Find("Arcanum/SpriteAdditive");
                if (sh != null) _additiveMaterial = new Material(sh) { name = "SpellVfx Additive (shared)" };
            }

            return _additiveMaterial;
        }

        /// <summary>The missile of a spell. <see cref="Configure"/> says how it looks.</summary>
        /// <param name="samples">Of its path (<see cref="SpellFlightSamples"/>).</param>
        /// <param name="stride">How many of them at a time; 0 for the usual number.</param>
        /// <param name="onProgress">Told every frame which part of the time is over.</param>
        /// <param name="put">Puts the picture among what stands on the map.</param>
        public void PlayProjectile(Vector3 from, Vector3 to, Color color, Sprite[] frames, float fps, Action onArrive,
            float duration, int samples, int stride = 0, Action<float> onProgress = null, Action<SpriteRenderer, Vector3> put = null)
        {
            Launch(Mode.Projectile, frames, fps, stride, onArrive);
            _samples = Mathf.Max(2, samples); // a saved flight may find its target beside the caster
            _from = from;
            _to = to;
            _color = color;
            _onProgress = onProgress;
            _put = put;
            _dur = duration;
            transform.position = from;
        }

        /// <summary>The missile of a weapon, a throw or a trap. It is no effect but a thing of the world.</summary>
        /// <param name="material">The world's, so that it is lit like everything else.</param>
        /// <param name="fly">Takes the picture on to so many samples of its path. True when the flight is over.</param>
        public void PlayMissile(Sprite[] frames, Material material, int stride, Func<SpriteRenderer, int, bool> fly, Action onArrive)
        {
            Launch(Mode.Missile, frames, 0f, stride, onArrive);
            _samples = int.MaxValue;
            _fly = fly;
            _sr.sharedMaterial = material;
            _sr.enabled = !_fly(_sr, 0) && _frames != null; // a way of no length is over before it is seen
        }

        private void Launch(Mode mode, Sprite[] frames, float fps, int stride, Action onArrive)
        {
            gameObject.SetActive(true); // the pool only onRent-activates NEW objects, not recycled ones
            _mode = mode;
            _stride = stride > 0 ? stride : DefaultStride;
            _onDone = onArrive;
            _follow = null;
            _t = 0f;
            BeginArt(frames, fps);
        }

        /// <summary>An overlay that stays attached to <paramref name="follow"/> and loops its clip until the
        /// done-callback owner stops it (a maintained spell's <c>anim_forever</c> eye-candy — e.g. Strength of
        /// Earth's glow). Never finishes on its own; call <see cref="StopLoop"/> (which fires the callback so
        /// the pool lease returns it).</summary>
        public void PlayLoop(Transform follow, Color color, Sprite[] frames, float fps, Action onStopped)
        {
            gameObject.SetActive(true);
            _mode = Mode.Loop;
            _color = color;
            _onDone = onStopped;
            _follow = follow;
            _hadFollow = follow;
            _t = 0f;
            _dur = 0f;
            BeginArt(frames, fps);
            if (follow) transform.position = follow.position;
        }

        /// <summary>Stop a looping overlay (the maintained spell ended) — invokes the done-callback once.</summary>
        public void StopLoop()
        {
            if (_mode == Mode.Loop) Finish();
        }

        /// <summary>Ends this lease regardless of playback mode. The caller's lease guard prevents an
        /// old stop handle from stopping a later renter of this pooled component.</summary>
        public void Stop() { if (_mode != Mode.Idle) Finish(); }

        public void PlayFlash(Vector3 at, Color color, Sprite[] frames, float fps, Action onDone, Transform follow = null)
        {
            gameObject.SetActive(true);
            _mode = Mode.Flash;
            _color = color;
            _onDone = onDone;
            _follow = follow;
            _hadFollow = follow;
            _t = 0f;
            _dur = frames != null && frames.Length > 0 && fps > 0f ? frames.Length / fps : FlashDuration;
            BeginArt(frames, fps);
            transform.position = follow ? follow.position : at;
        }

        /// <summary>Apply one complete authored eye-candy slot after starting playback. Back art and
        /// light share the lease, so dismissal and target destruction release every layer together.</summary>
        public void Configure(SpellFx fx, Sprite[] backFrames, float backFps, Transform anchor,
            bool reverse = false, bool randomStart = false, Action<int> onFrame = null, float elapsed = 0f)
        {
            _authored = true;
            _reverse = reverse;
            _onFrame = onFrame;
            if (elapsed > 0f) _t = elapsed;
            if (_mode == Mode.Projectile) PositionProjectile();
            if (elapsed <= 0f && randomStart && _mode == Mode.Loop && _frames != null && _fps > 0f)
                _t = UnityEngine.Random.Range(0, _frames.Length) / _fps;
            _lastReportedFrame = _fps > 0 ? Mathf.FloorToInt(_t * _fps) : 0;
            // The scale of an effect counts for what hangs on a body, not for a missile (object_get_rect, 0x43DFD0).
            _scale = _mode == Mode.Projectile ? 1f : fx.ScalePercent / 100f;
            _sr.enabled = _frames != null; // sound/light-only entries must not invent an orb
            _sr.sharedMaterial = fx.Translucent ? AdditiveMaterial() : _normalMaterial;
            _anchorRenderer = anchor ? anchor.GetComponent<SpriteRenderer>() : null; // once per rent
            _anchor = anchor ? anchor.GetComponent<WorldObject>() : null;
            _layer = fx.Layer;
            _backFrames = backFrames != null && backFrames.Length > 0 ? backFrames : null;
            _backFps = backFps;
            if (_backFrames != null)
            {
                if (!_back)
                {
                    var go = new GameObject("Back layer");
                    go.transform.SetParent(transform, false);
                    _back = go.AddComponent<SpriteRenderer>();
                }
                _back.enabled = true;
                _back.sprite = _backFrames[0];
                _back.color = Color.white;
                _back.sharedMaterial = _sr.sharedMaterial;
                if (_mode == Mode.Flash && backFps > 0) _dur = Mathf.Max(_dur, _backFrames.Length / backFps);
            }
            UpdateSize();
            UpdateSorting();
            if (_frames != null) _sr.sprite = FrameAt(_frames, _fps);
            if (_backFrames != null) _back.sprite = FrameAt(_backFrames, _backFps);
        }

        // object_draw (0x43B390): what a spell shows before a body goes over everything that stands, what it shows behind
        // the body comes right before the body itself, and what it shows on the ground goes under everything flat.
        // What hangs on a body is as large as the body makes it; what lies under its feet is not (0x43B6A1).
        private void UpdateSize()
        {
            bool isWorn = _mode != Mode.Projectile && _anchor && _layer != SpellFxLayer.Underlay;
            transform.localScale = Vector3.one * (isWorn ? _scale * _anchor.DrawnScale : _scale);
        }

        private void UpdateSorting()
        {
            if (_mode == Mode.Projectile) return; // an object of its own: _put
            int order = _anchorRenderer ? _anchorRenderer.sortingOrder : DrawOrder.EffectLayer - 1;
            bool isFlat = _anchorRenderer && _anchor && _anchor.IsFlat;
            int layer = _anchorRenderer ? _anchorRenderer.sortingLayerID : 0;
            bool isHidden = _anchorRenderer && _anchorRenderer.forceRenderingOff; // under a roof
            Vector3 behind = transform.position;
            behind.z = DrawOrder.DepthBehind(behind.z, _anchor);
            _sr.forceRenderingOff = isHidden;
            _sr.sortingLayerID = layer;
            _sr.sortingOrder = DrawOrder.EffectLayer;
            if (_anchorRenderer && _layer == SpellFxLayer.Underlay) _sr.sortingOrder = DrawOrder.UnderlayOf(order, isFlat);
            if (_anchorRenderer && _layer == SpellFxLayer.Background)
            {
                _sr.sortingOrder = DrawOrder.BehindOf(order, isFlat);
                transform.position = behind;
            }

            if (!_back) return;
            _back.forceRenderingOff = isHidden;
            _back.sortingLayerID = layer;
            _back.sortingOrder = DrawOrder.BehindOf(order, isFlat);
            _back.transform.position = behind;
        }

        // Set up either the real-art clip or the procedural sprite.
        private void BeginArt(Sprite[] frames, float fps)
        {
            _sr.enabled = true;
            _frames = frames != null && frames.Length > 0 ? frames : null;
            _fps = fps;
            if (_frames != null)
            {
                _sr.sprite = _frames[0];
                _sr.color = Color.white; // real art carries its own colour
                transform.localScale = Vector3.one;
            }
            else
            {
                _sr.sprite = DotSprite();
                transform.localScale = Vector3.one * 0.2f;
                SetColor(_color, 1f);
            }
        }

        /// <summary>Pool onReturn: clear state + hide. Idempotent (safe to call mid-Update).</summary>
        public void Recycle()
        {
            _mode = Mode.Idle;
            _onProgress = null;
            _put = null;
            _fly = null;
            _onDone = null;
            _onFrame = null;
            _frames = null;
            _follow = null;
            _hadFollow = false;
            _anchorRenderer = null;
            _anchor = null;
            _layer = SpellFxLayer.Foreground;
            _backFrames = null;
            _authored = false;
            _reverse = false;
            _scale = 1f;
            if (_back) { _back.enabled = false; _back.sprite = null; }
            // The editor can tear down the pooled renderer before the world releases its last lease.
            if (!_sr || !this) return;
            _sr.sprite = null;
            _sr.forceRenderingOff = false;
            _sr.sortingLayerID = 0;
            _sr.sortingOrder = DrawOrder.EffectLayer;
            _sr.sharedMaterial = AdditiveMaterial();
            if (gameObject.activeSelf) gameObject.SetActive(false);
        }

        /// <summary>Pool onDiscard: the pool does not keep it. It may be gone already, with its scene.</summary>
        internal void Discard()
        {
            if (this) Destroy(gameObject);
        }

        private void Update() => Advance(Time.deltaTime);

        /// <summary>Advances animation and authored frame callbacks. Exposed for deterministic playback tests.</summary>
        public void Advance(float seconds)
        {
            if (_mode == Mode.Idle) return;
            // A looping overlay whose host object was destroyed (sector unload / map teardown) must die
            // with it — the effects of the pool stay over a change of map, so an orphaned anim_forever loop would keep
            // rendering at stale world coords FOREVER (the "wandering ghost": the cave spirit's
            // Speak-with-Dead sustain haunting other maps after leaving the cave).
            if ((_mode == Mode.Loop || _mode == Mode.Flash) && _hadFollow && !_follow)
            {
                Finish();
                return;
            }
            _t += Mathf.Max(0f, seconds);
            if (_mode == Mode.Missile)
            {
                if (_fly(_sr, SamplesReached)) Finish();
                else if (_frames != null) _sr.sprite = _frames[SamplesReached % _frames.Length];
                return;
            }

            if (_mode == Mode.Projectile) _onProgress?.Invoke(Mathf.Clamp01(_t / _dur));
            if ((_mode == Mode.Flash || _mode == Mode.Loop) && _follow)
                transform.position = _follow.position + (_anchor ? _anchor.PictureShift : Vector3.zero); // track caster/target

            if (_authored)
            {
                UpdateSize();
                UpdateSorting();
                if (_onFrame != null && _frames != null && _fps > 0)
                {
                    int current = Mathf.FloorToInt(_t * _fps);
                    if (_mode == Mode.Flash) current = Mathf.Min(current, _frames.Length - 1);
                    while (_lastReportedFrame < current)
                    {
                        int frame = ++_lastReportedFrame % _frames.Length;
                        _onFrame.Invoke(_reverse ? _frames.Length - 1 - frame : frame);
                        if (_mode == Mode.Idle) return;
                    }
                }
                if (_frames != null) _sr.sprite = FrameAt(_frames, _fps);
                if (_backFrames != null) _back.sprite = FrameAt(_backFrames, _backFps);
                if (_mode == Mode.Projectile) PositionProjectile();
                if (_mode != Mode.Loop && _t >= _dur) Finish();
                return;
            }

            if (_frames != null) // real animated art
            {
                int n = _frames.Length;
                int f = _fps > 0f ? Mathf.FloorToInt(_t * _fps) : 0;
                if (_mode == Mode.Loop) // anim_forever: cycle until StopLoop
                {
                    _sr.sprite = _frames[((f % n) + n) % n];
                    return;
                }
                if (f >= n) Finish(); // a flash or an impact plays once
                else _sr.sprite = _frames[f];
                return;
            }

            // Procedural fallback (animated).
            if (_mode == Mode.Loop) // gentle pulsing aura until stopped
            {
                transform.localScale = Vector3.one * (0.22f * (1f + 0.15f * Mathf.Sin(_t * 6f)));
                SetColor(_color, 0.6f);
                return;
            }

            float k = _dur > 0f ? Mathf.Clamp01(_t / _dur) : 1f; // expanding burst
            transform.localScale = Vector3.one * Mathf.Lerp(0.15f, 1.1f, k);
            SetColor(_color, 1f - k);
            if (k >= 1f) Finish();
        }

        internal int AnimationFrame => _frames != null ? FrameIndex(_frames, _fps) : 0;

        private Sprite FrameAt(Sprite[] frames, float fps) => frames[FrameIndex(frames, fps)];

        private int FrameIndex(Sprite[] frames, float fps)
        {
            int frame = _mode == Mode.Projectile ? SamplesReached
                : fps > 0 ? Mathf.FloorToInt(_t * fps) : 0;
            frame = _mode == Mode.Flash ? Mathf.Min(frame, frames.Length - 1) : frame % frames.Length;
            return _reverse ? frames.Length - 1 - frame : frame;
        }

        private void Finish()
        {
            _mode = Mode.Idle; // before the callback, so a re-entrant return is a no-op
            Action done = _onDone;
            _onDone = null;
            done?.Invoke();
        }

        private void SetColor(Color c, float a)
        {
            c.a = a;
            _sr.color = c;
        }

        // A soft white radial dot, generated once and tinted per cast (procedural fallback only).
        private static Sprite _dot;

        private static Sprite DotSprite()
        {
            if (_dot != null) return _dot;
            const int n = 32;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            float r = n * 0.5f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x - r + 0.5f, dy = y - r + 0.5f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / r;
                    float a = Mathf.Clamp01(1f - d);
                    a *= a;
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
                }

            tex.SetPixels32(px);
            tex.Apply(false);
            _dot = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 32f);
            return _dot;
        }
    }
}
