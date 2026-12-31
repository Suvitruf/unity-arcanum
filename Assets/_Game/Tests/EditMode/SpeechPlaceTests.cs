using Arcanum.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Where a speech bubble stands from its speaker (tb_calc_rect, 0x4D6410).</summary>
    public sealed class SpeechPlaceTests
    {
        private static readonly Vector2 Screen = new Vector2(800f, 600f);

        // A bark goes by the rule of the engine alone: below a speaker in the middle of the lower part of the view.
        [Test]
        public void ABarkMayLieWhereTheRepliesWouldBe()
        {
            Rect place = Place(400f, 300f, 110f, false);
            Assert.AreEqual(310f, place.yMin);
            Assert.AreEqual(420f, place.yMax);
            Assert.AreEqual(400f, place.center.x);
        }

        [Test]
        public void AShortLineStandsBelowItsSpeaker() => Assert.AreEqual(310f, Place(400f, 300f, 14f, true).yMin);

        // Every height a bubble can have, wherever the speaker of a conversation stands. The view is centred on the
        // lower of the two, at 220; below it only when the view was moved.
        [Test]
        public void ALineOfAConversationKeepsOffTheReplies()
        {
            for (float x = 200f; x <= 600f; x += 40f)
                for (float y = 50f; y <= 340f; y += 10f)
                    for (float height = 14f; height <= 200f; height += 6f)
                    {
                        Rect place = Place(x, y, height, true);
                        string where = $"speaker {x}, {y}, height {height}: {place}";
                        Assert.LessOrEqual(place.yMax, 341f, where);
                        Assert.GreaterOrEqual(place.yMin, 41f, where);
                        Assert.GreaterOrEqual(place.xMin, 0f, where);
                        Assert.LessOrEqual(place.xMax, 800f, where);
                    }
        }

        // The middle of the view is above the middle of the screen, so a line stands over its speaker.
        [TestCase(14f, 106f)]
        [TestCase(110f, 110f)]
        [TestCase(200f, 65f)]
        public void ALineStandsOverTheOneTheViewIsOn(float height, float top)
            => Assert.AreEqual(top, Place(400f, 220f, height, true).yMin);

        // Its first Update comes a frame after it is made: at the size it is made with it covered the whole screen.
        [Test]
        public void ARisingLineHasItsSizeFromTheFirstFrame()
        {
            var eye = new GameObject("Eye", typeof(Camera)) { tag = "MainCamera" };
            Camera camera = eye.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            FloatingText line = FloatingText.Spawn(Vector3.zero, "Game saved.", Color.white);
            try
            {
                Assert.Less(line.transform.localScale.x, 0.02f * Camera.main.orthographicSize);
            }
            finally
            {
                Object.DestroyImmediate(line.gameObject);
                Object.DestroyImmediate(eye);
            }
        }

        private static Rect Place(float x, float y, float height, bool isConversation)
        {
            var speaker = new Vector2(x, y);
            var size = new Vector2(200f, height);
            return new Rect(speaker + FloatingText.ChooseOffset(speaker, Screen, size, isConversation), size);
        }
    }
}
