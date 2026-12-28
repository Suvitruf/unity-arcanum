using Arcanum.Runtime.Audio;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    public sealed class SoundFilesTests
    {
        private SoundFiles _files;

        [SetUp]
        public void SetUp() => _files = new SoundFiles(new SoundBank(), null);

        [TearDown]
        public void TearDown() => _files.Clear();

        private static AudioClip Clip(string name) => AudioClip.Create(name, 100, 1, 22050, false);

        [Test]
        public void ARecordingGoesAMinuteAfterItsLastUse()
        {
            AudioClip song = Clip("song"), effect = Clip("effect");
            _files.Keep("music/song.mp3", song, 10f);
            _files.Keep("effect.wav", effect, 10f);

            _files.DropUnused(50f, (file, clip) => clip == song);
            _files.DropUnused(10f + SoundFiles.KeptFor, (file, clip) => false);
            Assert.AreSame(effect, _files.Get("effect.wav"), "not before the minute is over");

            _files.DropUnused(11f + SoundFiles.KeptFor, (file, clip) => false);
            Assert.IsNull(_files.Get("effect.wav"));
            Assert.IsFalse(effect, "destroyed, not only forgotten");
            Assert.AreSame(song, _files.Get("music/song.mp3"), "used later, so kept longer");

            _files.DropUnused(51f + SoundFiles.KeptFor, (file, clip) => false);
            Assert.IsFalse(song);
            Assert.AreEqual(0, _files.Count);
        }

        [Test]
        public void WhatASchemeNamesStaysHoweverLongItIsSilent()
        {
            AudioClip effect = Clip("effect");
            _files.Keep("Effect.wav", effect, 0f);
            for (float now = 0f; now < 1000f; now += 100f) _files.DropUnused(now, (file, clip) => file == "Effect.wav");
            Assert.AreSame(effect, _files.Get("effect.wav"));
        }

        [Test]
        public void ARecordingReadTwiceAtATimeIsKeptOnce()
        {
            AudioClip first = Clip("first"), second = Clip("second");
            _files.Keep("song.mp3", first, 0f);
            _files.Keep("song.mp3", second, 0f);
            Assert.AreSame(first, _files.Get("song.mp3"));
            Assert.IsFalse(second);
            Assert.AreEqual(1, _files.Count);
        }

        [Test]
        public void AFileThatIsNotThereIsLookedForAgainOnlyLater()
        {
            _files.Keep("missing.wav", null, 0f);
            Assert.IsFalse(_files.Read("missing.wav").MoveNext(), "known to be missing");
            _files.DropUnused(SoundFiles.KeptFor + 1f, (file, clip) => false);
            Assert.AreEqual(0, _files.Count);
        }

        [Test]
        public void EverythingGoesWithTheService()
        {
            AudioClip song = Clip("song");
            _files.Keep("song.mp3", song, 0f);
            _files.Keep("missing.wav", null, 0f);
            _files.Clear();
            Assert.IsFalse(song);
            Assert.AreEqual(0, _files.Count);
        }
    }
}
