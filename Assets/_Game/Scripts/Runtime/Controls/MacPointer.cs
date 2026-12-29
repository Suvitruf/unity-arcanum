#if UNITY_STANDALONE_OSX
using System.Runtime.InteropServices;
#endif

namespace Arcanum.Runtime.Controls
{
    /// <summary>The pointer as macOS moves it, for the one thing Unity does not do there
    /// (<see cref="PointerConfine"/>). Asked of Core Graphics, so no plugin is built.</summary>
    internal static class MacPointer
    {
        /// <summary>Ties the pointer back to the mouse at once, after it has been put somewhere by hand.
        /// <para>Putting it there parts the two for a moment — the mouse goes on reporting and the pointer
        /// does not follow — so that a pointer put across the screen does not then jump back under the
        /// hand. Put back every frame, as against an edge it is, the pointer would be parted every frame
        /// and so never move again; this is what Core Graphics gives to say the moment is over.</para></summary>
        public static void Reassociate()
        {
#if UNITY_STANDALONE_OSX
            CGAssociateMouseAndMouseCursorPosition(1);
#endif
        }

#if UNITY_STANDALONE_OSX
        [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
        private static extern int CGAssociateMouseAndMouseCursorPosition(int connected);
#endif
    }
}
