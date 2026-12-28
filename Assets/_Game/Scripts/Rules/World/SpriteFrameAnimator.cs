using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// Loops a fixed set of sprite frames on a <see cref="SpriteRenderer"/> at a constant
    /// frame rate — used for critter idle (STAND) animations decoded from one <c>.art</c> file.
    /// Frame-rate independent (advances by <see cref="Time.deltaTime"/>), and a per-instance
    /// start frame lets a crowd of NPCs idle out of phase instead of breathing in lockstep.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class SpriteFrameAnimator : MonoBehaviour
    {
        private SpriteRenderer _sr;
        private Sprite[] _frames;
        private float _fps;
        private float _accum;
        private int _frame;

        // One-shot playback (attack swing, death, hit reaction): play a clip once, fire a callback at the
        // impact frame, then revert to the looping clip.
        private bool _once;
        private bool _holdLast;
        private int _impactFrame;
        private bool _impactFired;
        private System.Action _onImpact, _onComplete;
        private bool _attack;
        private int _clipVersion, _repeatFrame;
        private System.Func<bool> _canRepeat;
        private Sprite[] _loopFrames;
        private float _loopFps;
        private WorldObject _actor;
        private uint? _artId, _loopArtId;

        /// <summary>Movement and animation share the native speed-adjusted frame interval.</summary>
        public float RateMultiplier
        {
            get
            {
                if (!_artId.HasValue || !_actor || _actor.Critter == null || _fps <= 0f) return 1f;
                int milliseconds = Combat.CombatAnimationRate.FrameMilliseconds(_artId.Value, (int)_fps,
                    Combat.CombatStats.Speed(_actor.Critter), _actor.SpellFlags);
                return 1000f / milliseconds / _fps;
            }
        }

        internal uint? CurrentArt => _artId;

        private static int AnimationOf(uint artId) => (int)((artId >> 6) & 0x1F);

        // The feet touch the ground in the frames 3 and 8 of the walk and of the run, however far that takes the
        // critter. The original looks at the frame that was up before the step (0x43090E), so the sound comes as that
        // frame goes. The stealth walk is a clip of its own and makes no sound.
        private const int FirstFootfall = 3, SecondFootfall = 8;

        /// <summary>Told of every foot that comes down. Set by whoever makes the steps (<see cref="ActorTraversal"/>).</summary>
        internal System.Action<WorldObject> FootDown;
        private bool _strides;
        private Vector3 _lastFootfall;

        /// <summary>The art of the clip shown or, during a one-shot without one, of the clip it returns to.</summary>
        internal uint? StanceArt => _artId ?? _loopArtId;

        /// <summary>True while a one-shot clip is playing (callers shouldn't override the clip meanwhile).
        /// A fidget does not count: a critter that only fidgets is idle, and anything else it starts
        /// takes the fidget's place (anim_private.c:996 — its goal has the lowest priority).</summary>
        public bool IsPlayingOnce => _once && !_fidget;

        /// <summary>In the middle of something that does not give way to a talk (<c>sub_424070</c> at priority 2,
        /// anim_private.c:1033): a blow, a wince, a fall, getting up. A walk, a fidget and a mere pose do.</summary>
        public bool IsEngaged => IsPlayingOnce || (_lying && !_posed);

        // A critter's STAND animation (art animation 0, bits 6-10 of the art id) is not a loop in the
        // engine: without a goal the critter shows its first frame, and the frames are played through
        // only as a fidget — once in a while (ArcanumSectorDemo.Fidgets.cs), or over and over while the
        // critter is in combat mode or flagged to animate on its own (sub_4298D0, anim.c:7080).
        private const int CombatModeActive = 0x40000; // OCF_COMBAT_MODE_ACTIVE
        private const uint AutoAnimates = 0x2;        // OCF2_AUTO_ANIMATES
        private bool _fidget, _actorSought;

        private bool IsStandClip => _artId.HasValue && AnimationOf(_artId.Value) == 0;

        private bool StandsStill
        {
            get
            {
                if (!IsStandClip) return false;
                if (!_actorSought)
                {
                    _actorSought = true;
                    if (!_actor) _actor = GetComponent<WorldObject>();
                }

                return !_actor || ((_actor.CritterFlags & CombatModeActive) == 0 && (_actor.CritterFlags2 & AutoAnimates) == 0);
            }
        }

        /// <summary>Whether a fidget could be played now: a standing clip of more than one frame,
        /// standing still, with nothing else playing.</summary>
        public bool CanFidget => !_once && _frames != null && _frames.Length > 1 && StandsStill;

        /// <summary><c>AG_ANIM_FIDGET</c> (anim.c:9243-9347): the standing art is played through once at
        /// its own rate, <paramref name="sound"/> is made as the second frame comes up, and the critter
        /// is back on its first frame. Art of one frame shows nothing and makes no sound.</summary>
        public bool Fidget(System.Action sound)
        {
            if (!CanFidget) return false;
            PlayOnce(_frames, _fps, sound, null, impactFraction: 1f / (_frames.Length - 1), artId: _artId);
            _fidget = _once;
            return _fidget;
        }

        /// <summary>The clip as it stands, for probes.</summary>
        public string Describe()
            => $"frames={_frames?.Length ?? 0} frame={_frame} still={StandsStill} fidgeting={_fidget} once={_once}";

        // A body on the ground keeps its pose whatever is asked of its clips meanwhile: a weapon knocked out of
        // the hand, armour taken off. The clip set then is the one it stands up into.
        private bool _lying, _rising, _posed;
        private Sprite _lyingSprite;

        /// <summary>The fall is playing, or its last frame is held (the engine's <c>critter_is_prone</c>).</summary>
        public bool IsLying => _lying;

        /// <summary>Plays the fall and stays down; <paramref name="instant"/> shows its last frame at once.
        /// A <paramref name="posed"/> body is not held down: any clip but the standing one takes the pose's place.</summary>
        public void Fall(Sprite[] frames, float fps, bool instant = false, bool posed = false)
        {
            if (instant)
            {
                if (_frames != null && !_once) { _loopFrames = _frames; _loopFps = _fps; _loopArtId = _artId; }
                ShowStatic(frames[frames.Length - 1]);
            }
            else PlayOnce(frames, fps, null, holdLast: true);
            _lying = true;
            _posed = posed;
            _lyingSprite = frames[frames.Length - 1];
        }

        /// <summary>Plays the clip of standing up, then returns to the clip set last.</summary>
        public void Rise(Sprite[] frames, float fps, System.Action onDone)
        {
            PlayOnce(frames, fps, null, onDone);
            _rising = _once;
        }

        /// <summary>On its feet at once, in the clip set last. False when there is none.</summary>
        public bool ReturnToStance()
        {
            _lying = _rising = _once = false;
            _onImpact = _onComplete = null;
            if (_loopFrames == null || _loopFrames.Length == 0) return false;
            SetClip(_loopFrames, _loopFps, artId: _loopArtId);
            return true;
        }

        /// <summary>The body on the ground has died there: the fall runs out and it stays.</summary>
        public void StayDown() => _lying = false;

        public void Init(Sprite[] frames, float fps, int startFrame = 0, uint? artId = null)
        {
            _sr = GetComponent<SpriteRenderer>();
            SetClip(frames, fps, startFrame, artId);
        }

        /// <summary>Replaces the looping clip (e.g. switching STAND↔WALK or changing facing).</summary>
        public void SetClip(Sprite[] frames, float fps, int startFrame = 0, uint? artId = null)
        {
            if (_lying && _posed && artId.HasValue && AnimationOf(artId.Value) != 0) _lying = false;
            if (_lying || _rising)
            {
                _loopFrames = frames;
                _loopFps = fps;
                _loopArtId = artId;
                return;
            }

            InterruptAttack();
            // A turn, or other clothes, go on with the frame that is up (tig_art_id_rotation_set, anim.c:11550).
            bool continues = !_once && _artId.HasValue && artId.HasValue && AnimationOf(_artId.Value) == AnimationOf(artId.Value)
                && _frames != null && frames != null && _frames.Length == frames.Length && _frame < frames.Length;
            if (_fidget) // whatever comes takes the fidget's place
            {
                _fidget = _once = false;
                _onImpact = _onComplete = null;
            }

            if (_sr == null) _sr = GetComponent<SpriteRenderer>();
            if (!_actor && artId.HasValue) _actor = GetComponent<WorldObject>();
            _artId = artId;
            _frames = frames;
            _fps = fps > 0f ? fps : 8f; // some art reports 0 fps; fall back to a gentle idle rate
            _strides = artId.HasValue && AnimationOf(artId.Value) is CritterMovement.Walk or CritterMovement.Run;
            if (continues)
            {
                _sr.sprite = _frames[_frame];
                return;
            }

            _accum = 0f;
            _frame = frames != null && frames.Length > 0 ? ((startFrame % frames.Length) + frames.Length) % frames.Length : 0;
            if (_frames != null && _frames.Length > 0) _sr.sprite = _frames[_frame];
        }

        /// <summary>Freeze on a single sprite with no animation — a static corpse pose (engine
        /// <c>critter_kill</c>'s "set FALL_DOWN last frame"). Clears the clip so <see cref="Update"/> doesn't loop.</summary>
        public void ShowStatic(Sprite sprite)
        {
            InterruptAttack();
            if (_sr == null) _sr = GetComponent<SpriteRenderer>();
            _once = _lying = _rising = false;
            _frames = null;
            if (_sr != null && sprite != null) _sr.sprite = sprite;
        }

        /// <summary>Plays <paramref name="frames"/> once, fires <paramref name="onImpact"/> at the impact
        /// frame (fraction of the clip) and <paramref name="onComplete"/> at the end, then reverts to the
        /// current looping clip. With no usable clip, both callbacks fire immediately (graceful fallback).</summary>
        public void PlayOnce(Sprite[] frames, float fps, System.Action onImpact, System.Action onComplete = null, float impactFraction = 0.5f, bool holdLast = false, uint? artId = null,
            int? actionFrame = null, int repeatFrame = -1, System.Func<bool> canRepeat = null)
        {
            InterruptAttack();
            if (_sr == null) _sr = GetComponent<SpriteRenderer>();
            if (frames == null || frames.Length == 0 || (frames.Length == 1 && !actionFrame.HasValue))
            {
                if (holdLast && frames != null && frames.Length > 0) _sr.sprite = frames[frames.Length - 1];
                onImpact?.Invoke();
                onComplete?.Invoke();
                return;
            }

            if (!_lying && !_rising) { _loopFrames = _frames; _loopFps = _fps; _loopArtId = _artId; }
            _lying = _rising = _fidget = false;
            if (!_actor && artId.HasValue) _actor = GetComponent<WorldObject>();
            _artId = artId;
            _frames = frames;
            _fps = fps > 0f ? fps : 10f;
            _frame = 0; _accum = 0f; _impactFired = false;
            _holdLast = holdLast;
            _impactFrame = actionFrame ?? Mathf.Clamp(Mathf.RoundToInt(impactFraction * (frames.Length - 1)), 0, frames.Length - 1);
            _onImpact = onImpact; _onComplete = onComplete;
            _attack = actionFrame.HasValue;
            _canRepeat = canRepeat;
            _repeatFrame = repeatFrame;
            _once = true;
            _sr.sprite = frames[0];
            if (_attack && _impactFrame < 1)
            {
                _impactFired = true;
                _onImpact?.Invoke();
            }
        }

        private void OnDisable() => InterruptAttack();

        internal bool IsPlayingAttack => _attack;

        internal void InterruptAttack()
        {
            if (!_attack) return;
            _clipVersion++;
            _attack = _once = false;
            _canRepeat = null;
            System.Action done = _onComplete;
            _onImpact = _onComplete = null;
            _frames = _loopFrames;
            _fps = _loopFps;
            _artId = _loopArtId;
            _frame = 0;
            if (_sr && _frames != null && _frames.Length > 0) _sr.sprite = _frames[0]; // it stands at once (0x42B090)
            done?.Invoke();
        }

        private void Update()
        {
            if (_lying && !_once)
            {
                if (_sr && _sr.sprite != _lyingSprite) _sr.sprite = _lyingSprite;
                return;
            }

            if (_frames == null) return;

            if (_once) { UpdateOnce(Time.deltaTime); return; } // one-shots (attack/death) always run — they drive logic

            if (_frames.Length < 2) return;
            // Looping anims rest while off-screen (perf), but whoever walks there is heard.
            if (!_strides && _sr != null && !_sr.isVisible) return;
            if (StandsStill)
            {
                if (_frame != 0)
                {
                    _frame = 0;
                    _accum = 0f;
                    _sr.sprite = _frames[0];
                }

                return;
            }

            Advance(Time.deltaTime);
        }

        private void Advance(float seconds)
        {
            _accum += seconds * _fps * RateMultiplier;
            while (_accum >= 1f)
            {
                _accum -= 1f;
                bool footfall = _strides && _frame is (FirstFootfall or SecondFootfall);
                _frame = (_frame + 1) % _frames.Length;
                _sr.sprite = _frames[_frame];
                if (footfall) SetFootDown();
            }
        }

        // The clip also runs on where a walker waits: for a door, or while a window holds the world. No step is made there.
        private void SetFootDown()
        {
            Vector3 here = transform.position;
            if (FootDown == null || here == _lastFootfall) return;
            _lastFootfall = here;
            FootDown(_actor);
        }

        private void UpdateOnce(float elapsed)
        {
            _accum += elapsed * _fps * RateMultiplier;
            while (_accum >= 1f)
            {
                _accum -= 1f;
                if (_attack && _canRepeat != null && _frame == _repeatFrame && _frame < _frames.Length - 1 && _canRepeat())
                {
                    // AGupdateAnimAttack restarts three frames back; TIG wraps negative frame IDs to the last frame.
                    _frame = _frame >= 3 ? _frame - 3 : _frames.Length - 1;
                    _impactFired = false;
                }
                else _frame++;
                if (_frame >= _frames.Length)
                {
                    _once = _attack = _fidget = _rising = false;
                    _canRepeat = null;
                    System.Action done = _onComplete;
                    _onImpact = _onComplete = null;
                    if (_holdLast)
                    {
                        _sr.sprite = _frames[_frames.Length - 1]; // freeze on the last frame (death/corpse)
                        _frames = null;                            // and stop: clear frames so Update doesn't loop the death clip
                    }
                    else if (_loopFrames != null) SetClip(_loopFrames, _loopFps, artId: _loopArtId); // back to idle/walk
                    done?.Invoke();
                    return;
                }
                _sr.sprite = _frames[_frame];
                if (!_impactFired && (_attack ? _frame == _impactFrame : _frame >= _impactFrame))
                {
                    int version = _clipVersion;
                    _impactFired = true;
                    _onImpact?.Invoke();
                    if (version != _clipVersion || !_once) return;
                }
            }
        }
    }
}
