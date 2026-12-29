#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Arcanum.Runtime.Controls
{
    /// <summary>The pointer as macOS moves it, for the one thing Unity does not do there
    /// (<see cref="PointerConfine"/>). Asked of Core Graphics, so no plugin is built.</summary>
    internal static class MacPointer
    {
        /// <summary>Ties the pointer back to the mouse at once, after it has been put somewhere by hand.
        /// <para>macOS parts the two for a moment after a warp, so that a pointer put across the screen
        /// does not jump straight back under the hand. Put back every frame, as against an edge it is, it
        /// would be parted every frame and so never move again.</para></summary>
        public static void Reassociate()
        {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            CGAssociateMouseAndMouseCursorPosition(1);
#endif
        }

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
        private static extern int CGAssociateMouseAndMouseCursorPosition(int connected);
#endif
    }
}
