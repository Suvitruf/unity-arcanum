using System.Reflection;
using Arcanum.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Tests
{
    public class ScreenFaderTests
    {
        private GameObject _host;

        [TearDown]
        public void Clean()
        {
            if (_host) Object.DestroyImmediate(_host);
        }

        [Test]
        public void TwoFadesInARow_FinishTheFirstOnce()
        {
            // Script 2863, the death of Kerghan: each SAT_FADE without a delay fades back in when it is done.
            _host = new GameObject("fader");
            var fader = _host.AddComponent<ScreenFader>();
            typeof(ScreenFader).GetMethod("BuildUi", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(fader, null);
            int first = 0;
            int second = 0;

            fader.FadeOut(1f, () =>
            {
                first++;
                fader.FadeIn(1f);
            });
            fader.FadeOut(1f, () => second++);

            Assert.That((first, second), Is.EqualTo((1, 0)));
            fader.FadeIn(1f);
            Assert.That((first, second), Is.EqualTo((1, 1)));
        }
    }
}
