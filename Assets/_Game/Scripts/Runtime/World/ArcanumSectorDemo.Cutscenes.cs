using System.Collections;
using System.Collections.Generic;
using Arcanum.Formats.Script;
using Arcanum.Formats.World;
using Arcanum.Runtime.UI;

namespace Arcanum.Runtime.World
{
    // What the scripts ask of the screen. Cutscenes shows it, the world knows whom it concerns and what comes after.
    public sealed partial class ArcanumSectorDemo
    {
        /// <summary><see cref="IScriptHost"/>: <c>SAT_FADE</c>.</summary>
        public void Fade(int seconds, int soundId, int movieId, int delaySeconds)
            => _cutscenes.Fade(seconds, soundId, movieId, delaySeconds, _timeOfDay ? _timeOfDay.Calendar : null, new List<FloatingText>(_spokenLines.Values));

        /// <summary><see cref="IScriptHost"/>: <c>SAT_FADE_AND_TELEPORT</c>.</summary>
        public void FadeAndTeleport(int seconds, int soundId, int movieId, object obj, int mapId, int x, int y)
        {
            if (!(obj is WorldObject traveller) || !traveller) return;
            _cutscenes.FadeAndTeleport(seconds, soundId, movieId, traveller, traveller == _playerObject,
                _timeOfDay ? _timeOfDay.Calendar : null, () => Teleport(traveller, mapId, x, y));
        }

        // ── endgame slideshow (engine slide_ui.c): SAT_QUEUE_SLIDE appends; slide_ui_start(type) clears
        // the queue, runs the type's module script (997 endgame / 998 death / 999 credits — dword_5A5700)
        // which does the actual queueing, falls back to slide 0 for an empty death show, and plays.
        private readonly List<int> _slideQueue = new List<int>();
        private const int EndGameScriptNum = 997, PcDeathScriptNum = 998, CreditsScriptNum = 999;

        /// <summary><see cref="IScriptHost"/>: <c>SAT_QUEUE_SLIDE</c> — append a slide to the pending show
        /// (engine <c>slide_ui_enqueue</c>; the queue is transient, exactly like the engine's).</summary>
        public void QueueSlide(int slide) => _slideQueue.Add(slide);

        /// <summary><see cref="IScriptHost"/>: <c>SAT_END_GAME_AND_PLAY_SLIDES</c> — the endgame show
        /// (engine <c>ui_end_game</c> → <c>slide_ui_start(END_GAME)</c>, deferred 50 ms — we defer to the
        /// next frame instead so the triggering script finishes cleanly).</summary>
        public void EndGameAndPlaySlides()
        {
            _gameEnds = true;
            StartCoroutine(StartSlideShowNextFrame(EndGameScriptNum, defaultDeathSlide: false));
        }

        // The engine plays the slides within one event, so a call the last script has put off is never made
        // (2862 and 2863 would show their films again).
        private bool _gameEnds;

        private IEnumerator StartSlideShowNextFrame(int prepareScript, bool defaultDeathSlide)
        {
            yield return null;
            while (_cutscenes.IsAhead) yield return null; // the script showed a film before it
            PlaySlideShow(prepareScript, defaultDeathSlide);
        }

        // The player-death flow: slide_ui_start(DEATH) — script 998 queues story-state death slides,
        // an empty queue falls back to the default death slide 0.
        private void PlayDeathSlides() => PlaySlideShow(PcDeathScriptNum, defaultDeathSlide: true);

        internal void PlayCredits() => PlaySlideShow(CreditsScriptNum, defaultDeathSlide: false);

        // slide_ui_start: clear the queue, run the prepare script (all objects NULL, line 0, SAP_USE) so it
        // queues slides, then play them over black. Credits return to the existing title menu.
        private void PlaySlideShow(int prepareScript, bool defaultDeathSlide)
        {
            if (_cutscenes.IsSlideShowOn) return;
            bool credits = prepareScript == CreditsScriptNum;
            if (!credits) _saves?.AbandonSession();
            _slideQueue.Clear();
            ScriptFile file = _scriptDb?.Get(prepareScript);
            if (file != null)
                RunScriptWithSlot(file, null, null, Sap.Use, prepareScript, 0,
                    new WorldObject.ScriptSlotState(), out _, out _);

            var ids = new List<int>(_slideQueue);
            _slideQueue.Clear();
            if (ids.Count == 0 && defaultDeathSlide) ids.Add(SlideTable.DefaultDeathSlide);
            bool isShown = _cutscenes.PlaySlides(ids, () =>
            {
                if (credits) _fader.SetClear();
                else ReturnToTitle(false);
            });
            if (!isShown && !credits) ReturnToTitle(false);
        }
    }
}
