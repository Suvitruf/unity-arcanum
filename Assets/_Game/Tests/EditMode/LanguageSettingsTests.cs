using Arcanum.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace Arcanum.Formats.Tests
{
    /// <summary>Which language the game speaks: what the player chose, else that of the system, and neither when its
    /// files are not in the build.</summary>
    public sealed class LanguageSettingsTests
    {
        private static bool Everything(string code) => System.Array.IndexOf(LanguageSettings.Known, code) >= 0;

        private static bool TheInstallAlone(string code) => code.Length == 0;

        [Test]
        public void Russian_IsTheFirstLanguage_OnARussianSystemOnly()
        {
            Assert.AreEqual("ru", LanguageSettings.Choose(null, SystemLanguage.Russian, Everything));
            Assert.AreEqual("", LanguageSettings.Choose(null, SystemLanguage.English, Everything));
            Assert.AreEqual("ru", LanguageSettings.Choose("a language that is no more", SystemLanguage.Russian, Everything));
        }

        [Test]
        public void WhatThePlayerChose_GoesBeforeTheSystem()
        {
            Assert.AreEqual("", LanguageSettings.Choose("", SystemLanguage.Russian, Everything), "the texts of the install are a choice too");
            Assert.AreEqual("ru", LanguageSettings.Choose("ru", SystemLanguage.English, Everything));
        }

        [Test]
        public void WithoutTheFiles_TheInstallSpeaks()
        {
            Assert.AreEqual("", LanguageSettings.Choose(null, SystemLanguage.Russian, TheInstallAlone));
            Assert.AreEqual("", LanguageSettings.Choose("ru", SystemLanguage.Russian, TheInstallAlone));
        }

        [Test]
        public void EveryKnownLanguage_HasAName()
        {
            foreach (string code in LanguageSettings.Known) Assert.IsNotEmpty(LanguageSettings.NameOf(code));
        }

        [Test]
        public void ALanguageNobodyKnows_IsNotThere()
        {
            Assert.IsTrue(LanguageSettings.IsAvailable(""));
            Assert.IsFalse(LanguageSettings.IsAvailable("xx"));
        }
    }
}
