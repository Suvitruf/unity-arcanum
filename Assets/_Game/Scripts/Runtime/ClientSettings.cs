using Arcanum.Runtime.Controls;
using Arcanum.Runtime.UI;
using UnityEngine;

namespace Arcanum.Runtime
{
    /// <summary>
    /// What the player chose for this machine, whichever hero is played: kept in PlayerPrefs, not in the save. The choices that
    /// belong to a hero are the <see cref="Saves.GameplaySettings"/>. Brightness, resolution and frame rate stand with
    /// the classes that carry them out, the look of the interface with <see cref="UiSkinSettings"/>.
    /// </summary>
    public sealed class ClientSettings
    {
        /// <summary>The engine's 80 % for the effects and the music. A voice is not held back (retail 0x41C8B0, 0x41C980 and
        /// 0x41C930): with all three at one mark a voice is louder than the music of a fight or of a journey. The sounds
        /// of a scheme and the effects make the difference up: the engine counts their full volume as 127 percent
        /// (<c>SchemeEntry.Raw</c>).</summary>
        public const float Headroom = 0.8f;

        public const int MaxFloatSpeed = 10;

        private const string EffectsKey = "audio.effects", VoiceKey = "audio.voice", MusicKey = "audio.music";
        private const string TouchKey = "touch.secondary";
        private const string FloatLevelKey = "floats.level", FloatSpeedKey = "floats.speed";
        private const string SpeechSecondsKey = "dialog.textDuration";
        private const string OriginalFontsKey = "text.originalFonts";
        private const float DefaultVolume = 0.5f; // 5 of 10 for all three (retail 0x41AF02, 0x41AF1B, 0x41AF34)
        private const int TouchChoices = 4;

        // Several are asked for in every frame, so all of them are read once.
        private float _effects = PlayerPrefs.GetFloat(EffectsKey, DefaultVolume);
        private float _voice = PlayerPrefs.GetFloat(VoiceKey, DefaultVolume);
        private float _music = PlayerPrefs.GetFloat(MusicKey, DefaultVolume);
        private TouchSecondary _touch = ReadTouch();
        private FloatLevel _floats = (FloatLevel)Mathf.Clamp(PlayerPrefs.GetInt(FloatLevelKey, (int)FloatLevel.Minimal), 0, 2);
        private int _floatSpeed = Mathf.Clamp(PlayerPrefs.GetInt(FloatSpeedKey, 2), 0, MaxFloatSpeed);
        private int _speechSeconds = Mathf.Clamp(PlayerPrefs.GetInt(SpeechSecondsKey, 6), 0, 10);

        /// <summary>The three volumes of the Options page, 0 to 1.</summary>
        public float Effects
        {
            get => _effects;
            set => PlayerPrefs.SetFloat(EffectsKey, _effects = value);
        }

        public float Voice
        {
            get => _voice;
            set => PlayerPrefs.SetFloat(VoiceKey, _voice = value);
        }

        public float Music
        {
            get => _music;
            set => PlayerPrefs.SetFloat(MusicKey, _music = value);
        }

        /// <summary>The texts are drawn with the letters of the original instead of <see cref="OpenFonts"/>. Read once, when the
        /// scene loads.</summary>
        public bool OriginalFonts
        {
            get => PlayerPrefs.GetInt(OriginalFontsKey, 0) != 0;
            set
            {
                PlayerPrefs.SetInt(OriginalFontsKey, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        /// <summary>What stands in for the secondary button on a touch screen.</summary>
        public TouchSecondary TouchSecondary
        {
            get => _touch;
            set
            {
                _touch = value;
                PlayerPrefs.SetInt(TouchKey, (int)value);
                PlayerPrefs.Save();
            }
        }

        /// <summary>The setting "text floaters", 1 in retail (0x59B274).</summary>
        public FloatLevel Floats
        {
            get => _floats;
            set => PlayerPrefs.SetInt(FloatLevelKey, (int)(_floats = value));
        }

        /// <summary>The setting "float speed", 2 in retail (0x5B8E88).</summary>
        public int FloatSpeed
        {
            get => _floatSpeed;
            set => PlayerPrefs.SetInt(FloatSpeedKey, _floatSpeed = Mathf.Clamp(value, 0, MaxFloatSpeed));
        }

        /// <summary>How long a line of speech stays over a head.</summary>
        public int SpeechSeconds
        {
            get => _speechSeconds;
            set => PlayerPrefs.SetInt(SpeechSecondsKey, _speechSeconds = Mathf.Clamp(value, 0, 10));
        }

        private static TouchSecondary ReadTouch()
        {
            int stored = PlayerPrefs.GetInt(TouchKey, (int)TouchSecondary.LongPress);
            return stored >= 0 && stored < TouchChoices ? (TouchSecondary)stored : TouchSecondary.LongPress;
        }
    }
}
