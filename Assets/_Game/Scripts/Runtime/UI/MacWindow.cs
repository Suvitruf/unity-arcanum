#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
#endif

namespace Arcanum.Runtime.UI
{
    /// <summary>The player's window as macOS sees it, for what Unity does not do or tell there
    /// (<see cref="ScreenModes"/>, <see cref="GameCursor"/>). Asked through the Objective-C runtime every Mac has, so no plugin is
    /// built. Main thread only, like everything of AppKit.</summary>
    internal static class MacWindow
    {
        /// <summary>Begins to take the window out of full screen — <c>[NSApp.mainWindow toggleFullScreen:nil]</c>,
        /// what the green button does. False when there is nothing to ask: another system, no window.</summary>
        public static bool LeaveFullScreen()
        {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            IntPtr app = Send(GetClass("NSApplication"), Selector("sharedApplication"));
            IntPtr window = app != IntPtr.Zero ? Send(app, Selector("mainWindow")) : IntPtr.Zero;
            if (window == IntPtr.Zero) return false;
            Send(window, Selector("toggleFullScreen:"), IntPtr.Zero);
            return true;
#else
            return false;
#endif
        }

        /// <summary>How many pixels of the game lie on a point, the unit in which macOS measures windows and the
        /// pictures of pointers: 2 on a Retina display at its full resolution, 1 at half of it. 1 on another
        /// system, 0 when there is no window to ask.</summary>
        public static float PixelsPerPoint()
        {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            IntPtr app = Send(GetClass("NSApplication"), Selector("sharedApplication"));
            IntPtr window = app != IntPtr.Zero ? Send(app, Selector("mainWindow")) : IntPtr.Zero;
            IntPtr view = window != IntPtr.Zero ? Send(window, Selector("contentView")) : IntPtr.Zero;
            if (view == IntPtr.Zero) return 0f;
            // Through an NSValue: a message that returns a rectangle itself is another function on Intel.
            IntPtr key = Send(GetClass("NSString"), Selector("stringWithUTF8String:"), "bounds");
            Send(Send(view, Selector("valueForKey:"), key), Selector("getValue:size:"), out Rectangle bounds, (IntPtr)Marshal.SizeOf<Rectangle>());
            return bounds.Width > 0d ? (float)(UnityEngine.Screen.width / bounds.Width) : 0f;
#elif UNITY_EDITOR_OSX
            return UnityEditor.EditorGUIUtility.pixelsPerPoint;
#else
            return 1f;
#endif
        }

        /// <summary>The system's arrow stands in the place of the game's pointer. AppKit puts it there by itself
        /// when the pointer comes down from the upper 45 points of a full-screen window, where the title bar would
        /// be, and Unity does not hear of it. Always false on another system.</summary>
        public static bool IsSystemArrowShown
        {
            get
            {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
                IntPtr cursors = GetClass("NSCursor");
                return Send(cursors, Selector("currentCursor")) == Send(cursors, Selector("arrowCursor"));
#else
                return false;
#endif
            }
        }

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        private const string Runtime = "/usr/lib/libobjc.A.dylib";

        [StructLayout(LayoutKind.Sequential)]
        private struct Rectangle
        {
            public double X, Y, Width, Height;
        }

        [DllImport(Runtime, EntryPoint = "objc_getClass")]
        private static extern IntPtr GetClass(string name);

        [DllImport(Runtime, EntryPoint = "sel_registerName")]
        private static extern IntPtr Selector(string name);

        [DllImport(Runtime, EntryPoint = "objc_msgSend")]
        private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

        [DllImport(Runtime, EntryPoint = "objc_msgSend")]
        private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

        [DllImport(Runtime, EntryPoint = "objc_msgSend")]
        private static extern IntPtr Send(IntPtr receiver, IntPtr selector, string argument);

        [DllImport(Runtime, EntryPoint = "objc_msgSend")]
        private static extern void Send(IntPtr receiver, IntPtr selector, out Rectangle value, IntPtr size);
#endif
    }
}
