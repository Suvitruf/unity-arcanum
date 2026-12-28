using System;
using System.Collections;
using System.Collections.Generic;
using ApanasikDI;
using Arcanum.Formats.Database;
using Arcanum.Formats.Text;
using Arcanum.Formats.World;
using Arcanum.Runtime.UI;
using UnityEngine;

namespace Arcanum.Runtime.World
{
    /// <summary>
    /// The fades and films of the scripts (<c>SAT_FADE</c>, script.c:2444, and <c>SAT_FADE_AND_TELEPORT</c>, script.c:2405),
    /// the films around the menu and the slide shows. The original stands still while they last and runs the script on
    /// afterwards. Here they stand in a queue: while one is ahead the game is held, and a conversation, a slide show, a
    /// sound or a delayed call that the script asks for next waits for its end.
    /// </summary>
    public sealed class Cutscenes : MonoBehaviour
    {
        // gfade.c / tig_video_fade: 48 steps, about 0.8 s at 60 Hz. The "duration" of 2 s contributes nothing in retail
        // (cut to 0 ms a step), the steps are the pace.
        internal const float FadeSeconds = 0.8f;

        private const int FirstIntroMovie = 1, SecondIntroMovie = 7; // mainmenu_ui_intro_create, retail 0x5445F0, and a new game, 0x5412E0
        private const int StartupMovie = 8;                          // main.c:294, before the menu
        private static readonly string[] Logos = { "movies/SierraLogo.bik", "movies/TroikaLogo.bik" }; // gamelib_logo, retail 0x404810

        private static bool _startupMoviesShown;

        [Inject] private DatVirtualFileSystem _vfs;
        [Inject] private Controls.InputMap _keys;
        [Inject] private ScreenFader _fader;
        [Inject] private MoviePlayer _films;
        [Inject] private SlideShowPlayer _slides;
        [Inject] private Audio.AudioService _audio;
        [Inject] private GameEvents _events;

        private readonly Queue<IEnumerator> _queue = new Queue<IEnumerator>();
        private readonly List<Action> _afterwards = new List<Action>();
        private bool _isRunning;
        private bool _isFadeInDue;
        private int _ahead;
        private bool? _beginsWithIntro;
        private SlideTable _slideTable;

        /// <summary>A fade or a film is on, or a script has asked for one: the game stands still and is not saved.</summary>
        public bool IsAhead => _ahead > 0 || (_films != null && _films.IsShowing);

        public bool IsSlideShowOn { get; private set; }

        /// <summary>A film or a slide covers the screen.</summary>
        public bool IsScreenTaken => _slides.IsPlaying || _films.IsShowing;

        /// <summary>A new game begins with the two films of View Intro. A session that writes nothing goes
        /// without them unless it asks.</summary>
        public bool BeginsWithIntro
        {
            get => _beginsWithIntro ?? !Saves.SaveSystem.WritesSuppressed;
            set => _beginsWithIntro = value;
        }

        /// <summary><c>SAT_FADE</c>. The screen goes black, the game clock moves on, the film is shown, with the "sound" as
        /// the number of its sound track, or else the sound is played, and the picture comes back after the delay in GAME
        /// time.</summary>
        /// <param name="speech">What is being said now goes with the light.</param>
        public void Fade(int seconds, int soundId, int movieId, int delaySeconds, GameCalendar clock, List<FloatingText> speech)
            => Enqueue(RunFade(seconds, soundId, movieId, delaySeconds, clock, speech));

        /// <summary><c>SAT_FADE_AND_TELEPORT</c> → <c>teleport_do</c> (retail 0x4D3460): black, the sound, the film, the
        /// clock, the other place. Only a move of the local player covers the screen.</summary>
        public void FadeAndTeleport(int seconds, int soundId, int movieId, WorldObject traveller, bool isPlayer, GameCalendar clock,
            Action teleport)
        {
            IEnumerator cutscene = RunFadeAndTeleport(seconds, soundId, movieId, traveller, isPlayer, clock, teleport);
            if (isPlayer || movieId > 0 || _isRunning) Enqueue(cutscene);
            else StartCoroutine(cutscene); // nothing to see: over at once
        }

        /// <summary>For what a script asks for behind a fade or a film. Whether it has to wait.</summary>
        public bool Postpones(Action action)
        {
            if (_ahead == 0) return false;
            _afterwards.Add(action);
            return true;
        }

        public IEnumerator FadeOut()
        {
            _fader.FadeOut(FadeSeconds);
            while (_fader.IsFading) yield return null;
        }

        private IEnumerator FadeIn()
        {
            _fader.FadeIn(FadeSeconds);
            while (_fader.IsFading) yield return null;
        }

        /// <summary>Shows one film of the module now, whatever the screen shows (the console and the probes).</summary>
        internal bool PlayMovie(int movieId, int soundTrack)
        {
            string path = MoviePlayer.PathOf(_vfs, movieId);
            if (path == null || _films.IsShowing) return false;
            StartCoroutine(ShowMovie(path, soundTrack));
            return true;
        }

        /// <summary>View Intro of the main menu.</summary>
        internal void PlayIntro()
        {
            if (!_films.IsShowing) StartCoroutine(RunIntro());
        }

        internal IEnumerator RunIntro()
        {
            yield return ShowMovie(FirstIntroMovie, 0);
            yield return ShowMovie(SecondIntroMovie, 0);
        }

        /// <summary>The logos and the short film before the menu, once in a run of the game. The editor starts without
        /// them.</summary>
        internal IEnumerator ShowStartupMovies()
        {
            if (_startupMoviesShown || Application.isEditor) yield break;
            _startupMoviesShown = true;
            foreach (string logo in Logos)
                if (_vfs.Exists(logo)) yield return ShowMovie(logo, 0);
            yield return ShowMovie(StartupMovie, 0);
        }

        /// <summary>Plays slides over black. False without slides to play.</summary>
        internal bool PlaySlides(List<int> slides, Action onDone)
        {
            if (_slideTable == null && _vfs.Exists("rules/slide.mes"))
                _slideTable = SlideTable.Read(MesReader.Read(_vfs.ReadAllBytes("rules/slide.mes")));
            if (_slideTable == null || slides.Count == 0) return false;

            IsSlideShowOn = true;
            _events.World.RaiseSlidesChanged(true);
            _fader.SetBlack(); // the world vanishes behind the show
            _slides.Play(_vfs, _slideTable, slides, () =>
            {
                IsSlideShowOn = false;
                _events.World.RaiseSlidesChanged(false);
                onDone();
            });
            return true;
        }

        private void Enqueue(IEnumerator cutscene)
        {
            if (_ahead++ == 0) _keys.PushContext(Controls.InputContext.Cutscene);
            _queue.Enqueue(cutscene);
            if (!_isRunning) StartCoroutine(RunQueue());
        }

        private IEnumerator RunQueue()
        {
            _isRunning = true;
            while (_queue.Count > 0)
            {
                yield return GuardedRoutine.Run(_queue.Dequeue(), error =>
                {
                    Debug.LogException(error, this);
                    _fader.FadeIn(FadeSeconds); // it may have broken off in the dark
                });
                _ahead--;
            }
            _isRunning = false;
            _keys.PopContext(Controls.InputContext.Cutscene);
            var waiting = new List<Action>(_afterwards);
            _afterwards.Clear();
            foreach (Action action in waiting) GuardedRoutine.Try(action, this);
        }

        private IEnumerator RunFade(int seconds, int soundId, int movieId, int delaySeconds, GameCalendar clock, List<FloatingText> speech)
        {
            yield return FadeOut();
            foreach (FloatingText line in speech) // tb_clear, script.c:2456; not what was said since
                if (line) line.Dismiss();
            if (seconds > 0) clock?.Advance(seconds * 1000.0);
            if (movieId > 0) yield return ShowMovie(movieId, soundId);
            else if (soundId > 0) _audio.PlayUi(soundId);
            if (delaySeconds != 0) StartCoroutine(FadeInAfterGameTime(delaySeconds, clock));
            else yield return FadeIn();
        }

        private IEnumerator RunFadeAndTeleport(int seconds, int soundId, int movieId, WorldObject traveller, bool isPlayer, GameCalendar clock,
            Action teleport)
        {
            if (isPlayer) yield return FadeOut();
            if (soundId > 0 && traveller) _audio.PlayAt(soundId, traveller.transform.position);
            if (movieId > 0) yield return ShowMovie(movieId, 0);
            if (seconds > 0) clock?.Advance(seconds * 1000.0);
            if (traveller) teleport();
            if (isPlayer) yield return FadeIn();
        }

        // The engine schedules the fade-in as a TIMEEVENT_TYPE_FADE on the game clock (so it also waits
        // out time frozen by turn-based combat); poll the calendar the same way.
        private IEnumerator FadeInAfterGameTime(int delaySeconds, GameCalendar clock)
        {
            _isFadeInDue = true;
            long target = (clock?.TotalMs ?? 0L) + delaySeconds * 1000L;
            while (clock != null && clock.TotalMs < target) yield return null;
            _isFadeInDue = false;
            _fader.FadeIn(FadeSeconds);
        }

        // A film that cannot be shown does not keep back what comes after it: the clock, the other place, the light.
        private IEnumerator ShowMovie(int movieId, int soundTrack)
            => GuardedRoutine.Run(RunMovie(movieId, soundTrack), error => Debug.LogException(error, this));

        private IEnumerator ShowMovie(string path, int soundTrack)
            => GuardedRoutine.Run(RunMovie(path, soundTrack), error => Debug.LogException(error, this));

        private IEnumerator RunMovie(int movieId, int soundTrack)
        {
            yield return RunMovie(MoviePlayer.PathOf(_vfs, movieId), soundTrack);
        }

        // gmovie_play_path (retail 0x40DEE0): the sounds of the game are off meanwhile.
        private IEnumerator RunMovie(string path, int soundTrack)
        {
            if (path == null) yield break;
            bool isOver = false;
            _events.World.RaiseMovieChanged(true);
            try
            {
                _films.Play(_vfs, path, soundTrack, () => isOver = true);
                while (!isOver) yield return null;
            }
            finally
            {
                _events.World.RaiseMovieChanged(false);
            }
        }

        // The scene goes away under a fade or a film: a load, or the end of the game.
        private void OnDestroy()
        {
            if (_films != null && _films.IsShowing) _films.Stop();
            if (_ahead > 0) _keys.PopContext(Controls.InputContext.Cutscene);
            if (_isRunning || _isFadeInDue) _fader.Release();
        }
    }
}
