using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;

namespace Daventry.Host.Sdl;

/// <summary>
/// The system's own dialogs, through SDL, for a player started without a game folder: a
/// double-clicked program has no arguments. They need no window open.
/// </summary>
public static unsafe class SdlDialogs
{
    // the one dialog open at a time, and what it returned
    private static volatile bool _done;
    private static string? _picked;

    /// <summary>
    /// True when SDL can show dialogs here: false on a machine with no display, as over SSH. Starts
    /// SDL's video, which <see cref="Close"/> ends.
    /// </summary>
    public static bool Available() => SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_EVENTS);

    /// <summary>Ends what <see cref="Available"/> started; an <see cref="SdlHost"/> started since keeps SDL up.</summary>
    public static void Close() => SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_EVENTS);

    /// <summary>
    /// Asks for a folder and waits for the answer: the folder, or null when the dialog was
    /// cancelled or failed. <paramref name="startIn"/> is where it opens, when it exists.
    /// </summary>
    public static string? PickFolder(string? startIn = null)
    {
        _done = false;
        _picked = null;
        var start = startIn is not null && Directory.Exists(startIn) ? startIn : null;

        // the callback can come on another thread (Windows) or from the event pump (the Linux
        // portal), so the events are pumped until it has
        SDL_ShowOpenFolderDialog(&FolderChosen, IntPtr.Zero, null, start, false);
        while (!_done)
        {
            SDL_PumpEvents();
            SDL_Delay(10);
        }

        return _picked;
    }

    /// <summary>Shows an error with an OK button.</summary>
    public static void ShowError(string title, string message)
        => SDL_ShowSimpleMessageBox(SDL_MessageBoxFlags.SDL_MESSAGEBOX_ERROR, title, message, null);

    /// <summary>
    /// Asks a question with two buttons, <paramref name="yes"/> the default on Return and
    /// <paramref name="no"/> on Escape. True for <paramref name="yes"/>.
    /// </summary>
    public static bool Ask(string title, string message, string yes, string no)
    {
        using var titleText = new Utf8(title);
        using var messageText = new Utf8(message);
        using var yesText = new Utf8(yes);
        using var noText = new Utf8(no);
        var buttons = stackalloc SDL_MessageBoxButtonData[2];
        buttons[0] = new SDL_MessageBoxButtonData
        {
            flags = SDL_MessageBoxButtonFlags.SDL_MESSAGEBOX_BUTTON_RETURNKEY_DEFAULT,
            buttonID = 1,
            text = yesText.Bytes,
        };
        buttons[1] = new SDL_MessageBoxButtonData
        {
            flags = SDL_MessageBoxButtonFlags.SDL_MESSAGEBOX_BUTTON_ESCAPEKEY_DEFAULT,
            buttonID = 0,
            text = noText.Bytes,
        };
        var data = new SDL_MessageBoxData
        {
            flags = SDL_MessageBoxFlags.SDL_MESSAGEBOX_WARNING,
            title = titleText.Bytes,
            message = messageText.Bytes,
            numbuttons = 2,
            buttons = buttons,
        };

        int pressed = 0;
        return SDL_ShowMessageBox(&data, &pressed) && pressed == 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void FolderChosen(IntPtr userdata, byte** files, int filter)
    {
        // null is an error, an empty list a cancel
        _picked = files is null || files[0] is null ? null : Marshal.PtrToStringUTF8((IntPtr)files[0]);
        _done = true;
    }

    /// <summary>A string as NUL-terminated UTF-8 in unmanaged memory, for the message box's structs.</summary>
    private readonly struct Utf8(string text) : IDisposable
    {
        public byte* Bytes { get; } = (byte*)Marshal.StringToCoTaskMemUTF8(text);

        public void Dispose() => Marshal.FreeCoTaskMem((IntPtr)Bytes);
    }
}
