using System.Text;
using Daventry.Audio;
using Daventry.Core.Formats;
using Daventry.Core.Graphics;
using Daventry.Core.Hosting;
using Daventry.Core.Input;
using Daventry.Core.Storage;

namespace Daventry.Adl.Educational;

/// <summary>
/// The machine the Applesoft BASIC games of Sierra's 1983 educational line ran on, as their
/// programs use it: the text screen with its cursor and inverse and flashing text, the soft
/// switches between text, lo-res and hi-res, the lo-res plotting statements, the keyboard latch,
/// the speaker, the files on the disk and the Graphics Magician's picture drawer. A game's port
/// writes its BASIC programs as <see cref="RunAsync"/>, statement by statement, on top of this.
/// </summary>
internal abstract class ApplesoftEngine : Engine
{
    /// <summary>The Apple II's clock, in cycles per millisecond.</summary>
    protected const double CyclesPerMs = 1022.727;

    private const int PollIntervalMs = 16;

    private readonly Queue<InputEvent> _events = new();
    private readonly ClockedSource _audio;
    private TimeSpan _engineTime;
    private Task? _task;
    private bool _quitRequested;
    private double _owedMs;
    private TextStyle _style;
    private bool _text = true;
    private bool _mixed;
    private bool _hiRes;
    private PictureDrawer? _drawer;
    private readonly byte[] _hiResPage = new byte[0x2000];

    protected ApplesoftEngine(IHost host, IGameContainer game, EducationalDetectedGame detected, DisplayOptions options)
        : base(host, game, detected)
    {
        Random = host.RandomSeed is { } seed ? new Random(seed) : new Random();

        // the NTSC emulation is true colour; a host without it gets ScummVM's other renderers
        if (options.Ntsc && host.Graphics is not ITrueColorGraphicsDriver)
        {
            host.Log.Info("adl", "The host shows no true colour, so the NTSC emulation is off");
            options = options with { Ntsc = false };
        }

        Display = new DisplayA2(() => Scheduler.Now, options);
        Speaker = new AdlSpeaker(host.Audio.SampleRate);
        _audio = new ClockedSource(Speaker, host.Audio.SampleRate);
        Display.LineCompleted += line =>
        {
            if (line.Length > 0)
            {
                Host.Log.Debug(AdlEngine.TextLogCategory, line);
            }
        };

        var disk = DiskImage.Open(game, detected.DiskFile, host.Log)
            ?? throw new InvalidDataException($"{detected.Title}: '{detected.DiskFile}' is not a disk image.");
        Disk = AppleDosFiles.Open(disk);
    }

    private enum TextStyle
    {
        Normal,
        Inverse,
        Flash,
    }

    public FrameScheduler Scheduler { get; } = new();

    public DisplayA2 Display { get; }

    public AdlSpeaker Speaker { get; }

    public Random Random { get; set; }

    /// <summary>The files on the game's disk.</summary>
    public AppleDosFiles Disk { get; }

    /// <summary>True while the game waits for a key, for tests and headless runs.</summary>
    public bool AwaitingInput { get; private set; }

    /// <summary>True while a picture animates until a key, for tests.</summary>
    public bool Animating { get; private set; }

    /// <summary>Host events not yet read, for tests.</summary>
    internal int PendingEvents => _events.Count;

    public bool ShouldQuit => _quitRequested;

    /// <summary>Draw pictures at once rather than at the Apple II's speed, for tests.</summary>
    public bool InstantPictures { get; set; }

    /// <summary>The cursor's column and row, from 1 as HTAB and VTAB count them.</summary>
    protected (int HTab, int VTab) Cursor => (Display.Cursor.X + 1, Display.Cursor.Y + 1);

    public override void Initialize()
    {
        Display.Init();
        Host.Graphics.SetMode(DisplayA2.ScreenWidth, DisplayA2.ScreenHeight);
        Host.Graphics.SetPalette(DisplayA2.Palette);
        Host.Graphics.SetTitle(Detected.Title);

        try
        {
            Host.Audio.Start(_audio);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Host.Log.Warning("adl", $"Audio output unavailable, running silent: {ex.Message}");
        }

        ApplySwitches();

        // runs synchronously until the first await, then returns here
        using (NoSynchronizationContext.Enter())
        {
            _task = RunAsync();
        }

        Present();
    }

    public override TickResult Tick(TimeSpan elapsed)
    {
        using var noContext = NoSynchronizationContext.Enter();
        _engineTime += elapsed;

        while (Host.Input.TryRead(out var inputEvent))
        {
            if (inputEvent.Type == InputEventType.Quit)
            {
                _quitRequested = true;
                return TickResult.Quit;
            }

            if (inputEvent.Type == InputEventType.KeyDown && inputEvent.Key == Key.Q && (inputEvent.Modifiers & KeyModifiers.Ctrl) != 0)
            {
                _quitRequested = true;
                continue;
            }

            if (inputEvent.Type == InputEventType.KeyDown)
            {
                _events.Enqueue(inputEvent);
            }
        }

        _audio.Update(_engineTime);
        Scheduler.Advance(_engineTime);

        if (_task is { IsFaulted: true })
        {
            var inner = _task.Exception?.InnerException ?? _task.Exception!;
            throw new InvalidOperationException($"{Detected.Title} failed: {inner.Message}", inner);
        }

        Present();

        if (_task is null || _task.IsCompleted || ShouldQuit)
        {
            return TickResult.Quit;
        }

        var wakeAt = Scheduler.WakeAt ?? _engineTime;
        var delay = wakeAt - _engineTime;
        return delay > TimeSpan.Zero ? TickResult.After(delay) : TickResult.Immediately;
    }

    public override void Dispose()
    {
        Host.Audio.Stop();
        base.Dispose();
    }

    /// <summary>The game's programs, from the disk's HELLO; returns when the player quits.</summary>
    protected abstract Task RunAsync();

    private void Present()
    {
        if (Display.Dirty)
        {
            if (Display.TrueColorScreen is { } trueColor)
            {
                ((ITrueColorGraphicsDriver)Host.Graphics).Present(trueColor);
            }
            else
            {
                Host.Graphics.Present(Display.Screen);
            }

            Display.Dirty = false;
        }
    }

    // ---- time ----

    /// <summary>
    /// Lets time pass that the game's BASIC takes, in milliseconds: it is owed until a frame's worth
    /// has gathered, so that many short statements animate at their own pace.
    /// </summary>
    protected async Task Elapse(double ms)
    {
        _owedMs += ms;
        if (_owedMs < PollIntervalMs)
        {
            return;
        }

        var end = Scheduler.Now + TimeSpan.FromMilliseconds(_owedMs);
        _owedMs = 0;
        while (!ShouldQuit && Scheduler.Now < end)
        {
            var remaining = end - Scheduler.Now;
            var poll = TimeSpan.FromMilliseconds(PollIntervalMs);
            Display.RenderText();
            await Scheduler.Delay(remaining < poll ? remaining : poll);
        }
    }

    // ---- the text screen ----

    /// <summary>HOME: blanks the text page and puts the cursor at the top left.</summary>
    protected void Home()
    {
        Display.Home();
        Display.RenderText();
        RenderLoRes();
    }

    /// <summary>TEXT: the text screen, with the cursor on the bottom line.</summary>
    protected void Text()
    {
        _text = true;
        ApplySwitches();
        VTab(24);
    }

    protected void VTab(int row) => Display.MoveCursorTo(Display.Cursor.X, row - 1);

    protected void HTab(int column) => Display.MoveCursorTo(column - 1, Display.Cursor.Y);

    protected void Normal() => _style = TextStyle.Normal;

    protected void Inverse() => _style = TextStyle.Inverse;

    protected void Flash() => _style = TextStyle.Flash;

    /// <summary>PRINT, with a carriage return unless <paramref name="newline"/> is false (a closing semicolon).</summary>
    protected void Print(string text = "", bool newline = true)
    {
        foreach (char c in text)
        {
            byte b = (byte)(char.ToUpperInvariant(c) & 0x7f);
            Display.PrintChar((char)(_style switch
            {
                TextStyle.Inverse => b & 0x3f,
                TextStyle.Flash => (b & 0x3f) | 0x40,
                _ => b | 0x80,
            }));
        }

        if (newline)
        {
            Display.PrintChar((char)0x8d);
        }

        Display.RenderText();
        RenderLoRes();
    }

    /// <summary>The usual centring subroutine: HTAB 20 - LEN(CEN$) / 2: PRINT CEN$.</summary>
    protected void Center(string text, bool newline = true)
    {
        HTab((int)(20 - text.Length / 2.0));
        Print(text, newline);
    }

    /// <summary>CALL -958: blanks from the cursor to the end of the screen.</summary>
    protected void ClearToEndOfScreen()
    {
        Display.ClearToEndOfScreen();
        Display.RenderText();
        RenderLoRes();
    }

    /// <summary>CALL -868: blanks from the cursor to the end of its line.</summary>
    protected void ClearToEndOfLine()
    {
        Display.ClearToEndOfLine();
        Display.RenderText();
        RenderLoRes();
    }

    /// <summary>Fills the text page, which is also the lo-res screen, with a byte.</summary>
    protected void FillTextPage(byte value)
    {
        Display.FillText(value);
        Display.RenderText();
        RenderLoRes();
    }

    // ---- graphics ----

    /// <summary>A POKE to the display's soft switches, from 49232 (GRAPHICS) to 49239 (HIRES); page 2 is never used.</summary>
    protected void Switch(int address)
    {
        switch (address)
        {
            case 49232: _text = false; break;
            case 49233: _text = true; break;
            case 49234: _mixed = false; break;
            case 49235: _mixed = true; break;
            case 49236: break;
            case 49238: _hiRes = false; break;
            case 49239: _hiRes = true; break;
            default: throw new ArgumentOutOfRangeException(nameof(address), address, "Not a display soft switch.");
        }

        ApplySwitches();
    }

    /// <summary>HGR: hi-res page 1, cleared to black, with four lines of text below.</summary>
    protected void Hgr()
    {
        Array.Clear(_hiResPage);
        SyncDrawer();
        Display.LoadHiRes(_hiResPage);
        _text = false;
        _mixed = true;
        _hiRes = true;
        ApplySwitches();
    }

    /// <summary>BLOAD of a hi-res picture straight into page 1, such as a title screen.</summary>
    protected void LoadHiResPage(string fileName)
    {
        var bytes = Bload(fileName);
        Array.Clear(_hiResPage);
        bytes.AsSpan(0, Math.Min(bytes.Length, _hiResPage.Length)).CopyTo(_hiResPage);
        SyncDrawer();
        Display.LoadHiRes(_hiResPage);
        Display.RenderGraphics();
    }

    /// <summary>The lo-res colour of COLOR=.</summary>
    protected int LoResColor { get; set; }

    /// <summary>HLIN x1, x2 AT y.</summary>
    protected void HLin(int x1, int x2, int y)
    {
        for (int x = Math.Min(x1, x2); x <= Math.Max(x1, x2); x++)
        {
            Display.PlotLoRes(x, y, LoResColor);
        }

        RenderLoRes();
    }

    /// <summary>VLIN y1, y2 AT x.</summary>
    protected void VLin(int y1, int y2, int x)
    {
        for (int y = Math.Min(y1, y2); y <= Math.Max(y1, y2); y++)
        {
            Display.PlotLoRes(x, y, LoResColor);
        }

        RenderLoRes();
    }

    /// <summary>
    /// BLOADs a picture where the game loads it and draws it with the Graphics Magician's drawer,
    /// at about the speed the Apple II drew it, unless <see cref="InstantPictures"/>.
    /// </summary>
    protected async Task DrawPicture(byte[] picture, int address, ushort entry)
    {
        _drawer ??= LoadDrawer();
        _drawer.Start(picture, (ushort)address, entry);

        if (InstantPictures)
        {
            while (!_drawer.Continue(1_000_000))
            {
            }
        }
        else
        {
            long perPoll = (long)(PollIntervalMs * CyclesPerMs);
            while (!_drawer.Continue(perPoll) && !ShouldQuit)
            {
                ShowDrawing();
                await Scheduler.Delay(PollIntervalMs);
            }
        }

        ShowDrawing();
    }

    /// <summary>
    /// Draws a picture over and over until a key is in the latch, checked after each pass as
    /// PEEK(49152) does: an animation made of the drawing itself. The key stays in the latch.
    /// </summary>
    protected async Task Animate(byte[] picture, int address)
    {
        Animating = true;
        AwaitingInput = true;
        try
        {
            do
            {
                await DrawPicture(picture, address, PictureDrawer.DrawOver);
                await Scheduler.Delay(PollIntervalMs);
            }
            while (!ShouldQuit && !_events.Any(e => ToApple(e) is not null));
        }
        finally
        {
            Animating = false;
            AwaitingInput = false;
        }
    }

    private PictureDrawer LoadDrawer()
    {
        var drawer = new PictureDrawer(Bload("PICDRAWF"));
        _hiResPage.CopyTo(drawer.HiRes);
        return drawer;
    }

    /// <summary>The drawer's memory holds the hi-res page too: it follows what was put there.</summary>
    private void SyncDrawer()
    {
        if (_drawer is not null)
        {
            _hiResPage.CopyTo(_drawer.HiRes);
        }
    }

    private void ShowDrawing()
    {
        _drawer!.HiRes.CopyTo(_hiResPage);
        Display.LoadHiRes(_hiResPage);
        Display.RenderGraphics();
    }

    private void ApplySwitches()
    {
        Display.LoRes = !_hiRes;
        Display.SetMode(_text ? Adl.Display.Mode.Text : _mixed ? Adl.Display.Mode.Mixed : Adl.Display.Mode.Graphics);
    }

    private void RenderLoRes()
    {
        if (!_text && !_hiRes)
        {
            Display.RenderGraphics();
        }
    }

    // ---- the keyboard ----

    /// <summary>
    /// POKE -16368,0 then GET: clears the keyboard latch, so keys typed before are lost, and waits
    /// for a key with the cursor flashing. Letters come uppercase, as on the Apple II Plus; Return
    /// is 13, and a letter with Ctrl its control code.
    /// </summary>
    protected async Task<int> Get()
    {
        _events.Clear();
        Display.ShowCursor(true);
        AwaitingInput = true;
        try
        {
            while (!ShouldQuit)
            {
                if (_events.TryDequeue(out var ev) && ToApple(ev) is int code)
                {
                    return code;
                }

                Display.RenderText();
                await Scheduler.Delay(PollIntervalMs);
            }

            return 0;
        }
        finally
        {
            AwaitingInput = false;
            Display.ShowCursor(false);
            Display.RenderText();
        }
    }

    /// <summary>
    /// PEEK(49152) &gt; 127 in a loop that runs <paramref name="ms"/>: true as soon as a key is in the
    /// latch, which stays there for the next GET to clear.
    /// </summary>
    protected async Task<bool> KeyPressedWithin(double ms)
    {
        var end = Scheduler.Now + TimeSpan.FromMilliseconds(ms);
        AwaitingInput = true;
        try
        {
            while (!ShouldQuit && Scheduler.Now < end)
            {
                if (_events.Any(e => ToApple(e) is not null))
                {
                    return true;
                }

                Display.RenderText();
                await Scheduler.Delay(PollIntervalMs);
            }

            return false;
        }
        finally
        {
            AwaitingInput = false;
        }
    }

    private static int? ToApple(InputEvent ev)
    {
        if ((ev.Modifiers & KeyModifiers.Ctrl) != 0 && ev.Key is >= Key.A and <= Key.Z)
        {
            return ev.Key - Key.A + 1;
        }

        return ev.Key switch
        {
            Key.Return => 13,
            Key.Escape => 27,
            Key.Backspace or Key.Left => 8,
            _ => ev.Ascii is >= (char)0x20 and < (char)0x7f ? char.ToUpperInvariant(ev.Ascii) : null,
        };
    }

    // ---- sound ----

    /// <summary>PRINT CHR$(7): the monitor's bell, which holds the program while it sounds.</summary>
    protected Task Bell(int count = 1)
    {
        var tones = new List<Tone>();
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                tones.Add(new Tone(0, 12));
            }

            tones.Add(new Tone(940, 100));
        }

        return PlayTones(tones);
    }

    /// <summary>Plays tones on the speaker and waits for them, as the 6502 loops that made them held the program.</summary>
    protected async Task PlayTones(IReadOnlyList<Tone> tones)
    {
        Speaker.Play(tones);
        while (!ShouldQuit && Speaker.IsPlaying)
        {
            Display.RenderText();
            await Scheduler.Delay(PollIntervalMs);
        }
    }

    /// <summary>
    /// A speaker loop of the kind these games poke into page 3: the speaker clicks every
    /// <paramref name="halfPeriodCycles"/> for <paramref name="cycles"/>. Shorter than one wave, it
    /// is a single click.
    /// </summary>
    protected static Tone SpeakerTone(double halfPeriodCycles, double cycles)
    {
        double frequency = CyclesPerMs * 1000 / (2 * halfPeriodCycles);
        double ms = cycles / CyclesPerMs;
        return new Tone(frequency, Math.Max(ms, 1000 / frequency));
    }

    // ---- the disk ----

    /// <summary>BLOAD: a binary file's bytes, without its address and length.</summary>
    protected byte[] Bload(string fileName)
    {
        var stream = Disk.CreateReadStream(fileName);
        var bytes = new byte[stream.Size];
        stream.Read(bytes);
        return bytes;
    }

    /// <summary>
    /// OPEN name, L<paramref name="recordLength"/>, then READ name, R<paramref name="record"/> and
    /// INPUT: the fields of a record of a random-access text file, each up to a carriage return,
    /// with a leading quote taken off as INPUT does.
    /// </summary>
    protected string[] ReadRecord(string fileName, int recordLength, int record)
    {
        var bytes = TextFile(fileName);
        int start = record * recordLength;
        var fields = new List<string>();
        var current = new StringBuilder();
        for (int i = start; i < Math.Min(start + recordLength, bytes.Length); i++)
        {
            int c = bytes[i] & 0x7f;
            if (c == 0)
            {
                break;
            }

            if (c == '\r')
            {
                fields.Add(current.Length > 0 && current[0] == '"' ? current.ToString(1, current.Length - 1).TrimEnd('"') : current.ToString());
                current.Clear();
                continue;
            }

            current.Append((char)c);
        }

        return [.. fields];
    }

    private readonly Dictionary<string, byte[]> _textFiles = new(StringComparer.OrdinalIgnoreCase);

    private byte[] TextFile(string fileName)
    {
        if (!_textFiles.TryGetValue(fileName, out var bytes))
        {
            bytes = Disk.ReadTextSectors(fileName);
            _textFiles[fileName] = bytes;
        }

        return bytes;
    }
}
