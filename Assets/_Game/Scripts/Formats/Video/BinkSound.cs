using System;
using System.IO;

namespace Arcanum.Formats.Video
{
    /// <summary>One sound track of a film, decoded as it is asked for. It reads the film for itself, so the pictures
    /// may be somewhere else.</summary>
    public sealed class BinkSound : IDisposable
    {
        private readonly BinkFile _film;
        private readonly BinkAudio _audio;
        private readonly int _track;
        private float[] _samples = Array.Empty<float>();
        private int _next, _count; // of _samples
        private int _frame;
        private bool _isClosed;

        public int SampleRate => _film.SoundTracks[_track].SampleRate;

        public int Channels => _film.SoundTracks[_track].Channels;

        private BinkSound(BinkFile film, int track)
        {
            _film = film;
            _track = track;
            _audio = new BinkAudio(film.SoundTracks[track]);
        }

        /// <summary>The track with the number (the first one when there is none), or null for a silent film. The stream
        /// belongs to it from now on.</summary>
        public static BinkSound Open(Stream stream, int id)
        {
            var film = new BinkFile(stream);
            int track = film.IndexOfTrack(id);
            if (track >= 0) return new BinkSound(film, track);
            film.Dispose();
            return null;
        }

        /// <summary>The next samples, the channels in turn; silence when the film is over. May be called from any
        /// thread, also after <see cref="Dispose"/>.</summary>
        public void Read(float[] buffer)
        {
            lock (_film)
            {
                int done = 0;
                while (done < buffer.Length)
                {
                    if (_next == _count && !DecodeFrame()) break;
                    int count = Math.Min(buffer.Length - done, _count - _next);
                    Array.Copy(_samples, _next, buffer, done, count);
                    _next += count;
                    done += count;
                }
                Array.Clear(buffer, done, buffer.Length - done);
            }
        }

        private bool DecodeFrame()
        {
            if (_isClosed || _frame >= _film.FrameCount) return false;
            _next = _count = 0;
            _film.Read(_frame++);
            _audio.Decode(_film.Data, _film.Sound[_track], Keep);
            return true;
        }

        private void Keep(float[] samples, int count)
        {
            if (_samples.Length < _count + count) Array.Resize(ref _samples, 2 * (_count + count));
            Array.Copy(samples, 0, _samples, _count, count);
            _count += count;
        }

        public void Dispose()
        {
            lock (_film)
            {
                _isClosed = true;
                _film.Dispose();
            }
        }
    }
}
