#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
#endif

namespace Arcanum.Runtime.UI
{
    /// <summary>The player's window as macOS sees it, for the one thing Unity does not do there
    /// (<see cref="ScreenModes"/>). Asked through the Objective-C runtime every Mac has, so no plugin is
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

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        private const string Runtime = "/usr/lib/libobjc.A.dylib";

        [DllImport(Runtime, EntryPoint = "objc_getClass")]
        private static extern IntPtr GetClass(string name);

        [DllImport(Runtime, EntryPoint = "sel_registerName")]
        private static extern IntPtr Selector(string name);

        [DllImport(Runtime, EntryPoint = "objc_msgSend")]
        private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

        [DllImport(Runtime, EntryPoint = "objc_msgSend")]
        private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);
#endif
    }
}
