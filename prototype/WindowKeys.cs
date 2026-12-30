using Godot;
using System.Runtime.InteropServices;

/// <summary>Mac build: F11 or Cmd/Ctrl+F switches full screen on and off. It is not the system's own kind, with a space to itself, where the menu bar and the
/// Dock slide in whenever the pointer touches an edge, and the edges are where one scrolls the view: the game's window lies over the whole screen
/// without a frame, and macOS is told to keep both away for as long as the game is in front (NSApplication presentationOptions).</summary>
public partial class WindowKeys : Node
{
    private bool _whole; private double _plain,_check,_within;
    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always; if (!OS.HasFeature("macos") || DisplayServer.GetName() == "headless" || OS.GetCmdlineUserArgs().Contains("--windowed")) return;
        if (DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Windowed) Cover();
    }

    public override void _Process(double delta)
    {
        if (!OS.HasFeature("macos")) return;
        // The green button leads into the system's full screen: a moment later, once macOS has slid the window there, the game takes its own instead.
        _plain = DisplayServer.WindowGetMode() is DisplayServer.WindowMode.Fullscreen && DisplayServer.WindowIsFocused() && Mac.Works && !Mac.Notched ? _plain+delta : 0;
        if (_plain > 2) { _plain = 0; DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed); GetTree().CreateTimer(1.2).Timeout += Cover; return; }
        if ((_check += delta) < .5) return; _check = 0; var mode = DisplayServer.WindowGetMode();
        // The system's full screen, on a screen with a notch: the engine asks for the same, this only sees that it holds.
        _within = mode == DisplayServer.WindowMode.ExclusiveFullscreen ? _within+.5 : 0; if (_within > 3 && DisplayServer.WindowIsFocused()) Mac.KeepAway(true,true);
        if (_whole && mode == DisplayServer.WindowMode.Windowed) { Mac.KeepAway(true); Fit(); }
    }

    private void Cover()
    {
        // A screen with a notch keeps the system's kind, which stays below it.
        if (!Mac.Works || Mac.Notched) { DisplayServer.WindowSetMode(DisplayServer.WindowMode.ExclusiveFullscreen); return; }
        _whole = true; DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless,true); Mac.KeepAway(true); Fit();
    }
    private void Uncover()
    {
        _whole = false; Mac.KeepAway(false); if (DisplayServer.WindowGetMode() != DisplayServer.WindowMode.Windowed) DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
        DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless,false); var room = DisplayServer.ScreenGetUsableRect(DisplayServer.WindowGetCurrentScreen()); var size = room.Size*4/5; DisplayServer.WindowSetSize(size); DisplayServer.WindowSetPosition(room.Position+(room.Size-size)/2);
    }
    private static void Fit()
    {
        int screen = DisplayServer.WindowGetCurrentScreen(); var at = DisplayServer.ScreenGetPosition(screen); var size = DisplayServer.ScreenGetSize(screen);
        if (DisplayServer.WindowGetSize() != size) DisplayServer.WindowSetSize(size); if (DisplayServer.WindowGetPosition() != at) DisplayServer.WindowSetPosition(at);
    }

    public override void _ExitTree() { if (_whole) Mac.KeepAway(false); }

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true,Echo: false } key) return;
        if (key.Keycode != Key.F11 && !(key.Keycode == Key.F && key.IsCommandOrControlPressed())) return;
        if (OS.HasFeature("macos")) { if (_whole || DisplayServer.WindowGetMode() != DisplayServer.WindowMode.Windowed) Uncover(); else Cover(); }
        else DisplayServer.WindowSetMode(DisplayServer.WindowGetMode() is DisplayServer.WindowMode.Fullscreen or DisplayServer.WindowMode.ExclusiveFullscreen ? DisplayServer.WindowMode.Windowed : DisplayServer.WindowMode.Fullscreen);
        GetViewport().SetInputAsHandled();
    }

    /// <summary>The few calls to macOS itself.</summary>
    private static class Mac
    {
        private const string Runtime = "/usr/lib/libobjc.A.dylib";
        [DllImport(Runtime)] private static extern IntPtr objc_getClass(string name);
        [DllImport(Runtime)] private static extern IntPtr sel_registerName(string name);
        [DllImport(Runtime,EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr to,IntPtr what);
        [DllImport(Runtime,EntryPoint = "objc_msgSend")] private static extern void Tell(IntPtr to,IntPtr what,nuint value);
        [DllImport(Runtime,EntryPoint = "objc_msgSend")] private static extern Insets Ask(IntPtr to,IntPtr what);
        [DllImport(Runtime,EntryPoint = "objc_msgSend")] private static extern byte Has(IntPtr to,IntPtr what,IntPtr which);
        [StructLayout(LayoutKind.Sequential)] private struct Insets { public double Top,Left,Bottom,Right; }
        private static IntPtr App => Send(objc_getClass("NSApplication"),sel_registerName("sharedApplication"));
        private static bool? _works;
        public static bool Works { get { try { return _works ??= OS.HasFeature("arm64") && App != IntPtr.Zero; } catch (Exception) { _works = false; return false; } } }

        /// <summary>Whether the screen has the camera's notch in it.</summary>
        public static bool Notched
        {
            get
            {
                try
                {
                    var window = Send(App,sel_registerName("mainWindow")); var screen = window == IntPtr.Zero ? Send(objc_getClass("NSScreen"),sel_registerName("mainScreen")) : Send(window,sel_registerName("screen")); if (screen == IntPtr.Zero) return false;
                    var insets = sel_registerName("safeAreaInsets"); return Has(screen,sel_registerName("respondsToSelector:"),insets) != 0 && Ask(screen,insets).Top > 0;
                }
                catch (Exception) { return false; }
            }
        }

        /// <summary>Hides the Dock and the menu bar outright (2 and 8, with 1024 in the system's own full screen) instead of letting them slide in at the edges (1 and 4).</summary>
        public static void KeepAway(bool away,bool system = false)
        {
            if (!Works) return; nuint wanted = away ? system ? 2u|8u|1024u : 2u|8u : 0u; var app = App; if ((nuint)(nint)Send(app,sel_registerName("presentationOptions")) != wanted) Tell(app,sel_registerName("setPresentationOptions:"),wanted);
        }
    }
}
