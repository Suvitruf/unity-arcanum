using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Arcanum.Formats.Video
{
    /// <summary>The pictures of a film, decoded ahead of time on a thread of their own. Everything else is called
    /// from one other thread.</summary>
    public sealed class BinkPictures : IDisposable
    {
        private const int Ahead = 6;

        private readonly BinkFile _film;
        private readonly object _lock = new object();
        private readonly Queue<byte[]> _ready = new Queue<byte[]>();
        private readonly Stack<byte[]> _free = new Stack<byte[]>();
        private byte[] _taken;
        private int _first; // the number of the first picture that is ready
        private bool _isStopped;

        public int Width => _film.Width;

        public int Height => _film.Height;

        public double Seconds => _film.Seconds;

        /// <summary>What ended the film early, if anything did.</summary>
        public Exception Error { get; private set; }

        /// <summary>Whether the first pictures are there, so that the film can begin.</summary>
        public bool IsReady
        {
            get
            {
                lock (_lock) return _ready.Count >= Math.Min(Ahead, _film.FrameCount) || Error != null;
            }
        }

        /// <summary>Opens the film and begins to decode. The stream belongs to it from now on.</summary>
        public BinkPictures(Stream stream)
        {
            _film = new BinkFile(stream);
            for (int i = 0; i <= Ahead; i++) _free.Push(new byte[Width * Height * 4]);
            new Thread(Decode) { IsBackground = true, Name = "Film" }.Start();
        }

        /// <summary>The picture that belongs to a moment of the film (<see cref="BinkVideo.ToRgba"/>), or null when it
        /// is the one taken before. It may be used until the next one is taken.</summary>
        public byte[] Take(double seconds)
        {
            int wanted = Math.Min((int)(seconds * _film.FramesPerSecond), _film.FrameCount - 1);
            bool isNew = false;
            lock (_lock)
            {
                while (_ready.Count > 0 && _first <= wanted)
                {
                    if (_taken != null) _free.Push(_taken);
                    _taken = _ready.Dequeue();
                    _first++;
                    isNew = true;
                }
                if (isNew) Monitor.Pulse(_lock);
            }
            return isNew ? _taken : null;
        }

        private void Decode()
        {
            try
            {
                using (_film)
                {
                    var video = new BinkVideo(Width, Height);
                    for (int i = 0; i < _film.FrameCount; i++)
                    {
                        byte[] target;
                        lock (_lock)
                        {
                            while (_free.Count == 0 && !_isStopped) Monitor.Wait(_lock);
                            if (_isStopped) return;
                            target = _free.Pop();
                        }
                        _film.Read(i);
                        video.Decode(_film.Data, _film.Picture);
                        video.ToRgba(target);
                        lock (_lock) _ready.Enqueue(target);
                    }
                }
            }
            catch (Exception e)
            {
                lock (_lock) Error = e;
            }
        }

        /// <summary>Lets the thread go, which closes the film.</summary>
        public void Dispose()
        {
            lock (_lock)
            {
                _isStopped = true;
                Monitor.Pulse(_lock);
            }
        }
    }
}
