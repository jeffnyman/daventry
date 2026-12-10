using System.Security.Cryptography;
using Daventry.Adl.Educational;
using Daventry.Core.Formats;
using Daventry.Core.Hosting;
using Daventry.Core.Input;
using Daventry.Core.Storage;

namespace Daventry.Adl.Tests;

/// <summary>Dragon's Keep and the Apple II Troll's Tale. The tests with a disk skip without it.</summary>
public sealed class EducationalGamesTests
{
    [Fact]
    public void LoResBlocksShowTheirColourNumbers()
    {
        var display = new DisplayA2(() => TimeSpan.Zero, new DisplayOptions(Ntsc: false));
        display.Init();
        display.LoRes = true;
        display.SetMode(Display.Mode.Graphics);

        // one colour per pair of columns, on the first lo-res row
        for (int c = 0; c < 16; c++)
        {
            display.PlotLoRes(c * 2, 0, c);
            display.PlotLoRes(c * 2 + 1, 0, c);
        }

        display.RenderGraphics();

        // a block is 14 screen pixels wide (7 Apple pixels doubled); read the middle of the pair
        for (int c = 0; c < 16; c++)
        {
            Assert.Equal(c, display.Screen[(c * 2 * 14) + 14, 2]);
        }
    }

    [Theory]
    [InlineData("dragonskeep", "Dragon's Keep", "e4612c27c59aa16229a820ccd425fe2b")]
    [InlineData("trollstale", "Troll's Tale", "9156e20e578ea9ba28f01d226b4ec7cc")]
    public void DetectsTheDisk(string gameId, string title, string gameMd5)
    {
        var folder = EducationalDisks.Folder(gameId);
        if (folder is null)
        {
            return;
        }

        Assert.Equal(gameMd5, EducationalDetector.Md5(EducationalDisks.Files(gameId)!, "GAME"));
        var games = new AdlEngineProvider().Detect(new DirectoryGameContainer(folder));

        var game = Assert.IsType<EducationalDetectedGame>(Assert.Single(games));
        Assert.Equal(gameId, game.GameId);
        Assert.Equal(title, game.Title);
        Assert.False(game.Unverified);
        Assert.Equal("adl", game.EngineId);
        Assert.Equal("apple2", game.PlatformName);
    }

    [Fact]
    public void DragonsKeepPicturesMatchTheReferenceDrawer()
    {
        var files = EducationalDisks.Files("dragonskeep");
        if (files is null)
        {
            return;
        }

        byte[] Read(string name) => ReadFile(files, name);

        // the hashes of the hi-res page from a Python 6502 running the same drawer, checked
        // against the woz-a-day screenshots
        var drawer = new PictureDrawer(Read("PICDRAWF"));
        drawer.Draw(Read("ROOM1.SPC"), 35168, PictureDrawer.DrawCleared);
        Assert.Equal("6b0a3279e42d646a23e627d5dd286ebf", Md5(drawer.HiRes));

        drawer = new PictureDrawer(Read("PICDRAWF"));
        drawer.Draw(Read("ROOM5.SPC"), 35168, PictureDrawer.DrawCleared);
        drawer.Draw(Read("ITEM1.SPC"), 33968, PictureDrawer.DrawOver);
        drawer.Draw(Read("ITEM0.SPC"), 32768, PictureDrawer.DrawOver);
        Assert.Equal("66a42956296f40ed9760d57c11d426e5", Md5(drawer.HiRes));

        using var all = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        drawer = new PictureDrawer(Read("PICDRAWF"));
        for (int room = 1; room <= 42; room++)
        {
            drawer.Draw(Read($"ROOM{room}.SPC"), 35168, PictureDrawer.DrawCleared);
            all.AppendData(drawer.HiRes);
        }

        for (int item = 0; item <= 16; item++)
        {
            drawer.Draw(Read("ROOM1.SPC"), 35168, PictureDrawer.DrawCleared);
            drawer.Draw(Read($"ITEM{item}.SPC"), 33968, PictureDrawer.DrawOver);
            all.AppendData(drawer.HiRes);
        }

        drawer.Draw(Read("LOGO.SPC"), 32768, PictureDrawer.DrawCleared);
        all.AppendData(drawer.HiRes);
        Assert.Equal("8b261ba6d648f336a1da7898c7484757", Convert.ToHexStringLower(all.GetHashAndReset()));
    }

    [Fact]
    public void TrollsTalePicturesMatchTheReferenceDrawer()
    {
        var files = EducationalDisks.Files("trollstale");
        if (files is null)
        {
            return;
        }

        byte[] Read(string name) => ReadFile(files, name);

        // as for Dragon's Keep: every room, every treasure, the four animations' last frames, the
        // troll, the crown and the logo, hashed the same way by the Python 6502
        using var all = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var drawer = new PictureDrawer(Read("PICDRAWF"));
        void Draw(string room, string? over = null, ushort overAddress = 32000)
        {
            drawer.Draw(Read(room), 31000, PictureDrawer.DrawCleared);
            if (over is not null)
            {
                drawer.Draw(Read(over), overAddress, PictureDrawer.DrawOver);
            }

            all.AppendData(drawer.HiRes);
        }

        for (int room = 1; room <= 43; room++)
        {
            Draw($"ROOM{room}.SPC");
        }

        for (int item = 1; item <= 16; item++)
        {
            Draw("ROOM6.SPC", $"ITEM{item}.SPC");
        }

        foreach (int room in new[] { 17, 22, 25, 31 })
        {
            Draw($"ROOM{room}.SPC", $"LOOP{room}.SPC");
        }

        Draw("ROOM6.SPC", "TROLL.SPC", 32400);
        Draw("ROOM43.SPC", "CROWN.SPC", 32400);
        Draw("LOGO.SPC");
        Assert.Equal("1c1dfe438cb43490df06f9a053a555f7", Convert.ToHexStringLower(all.GetHashAndReset()));
    }

    [Theory]
    [InlineData("dragonskeep", "THESE ANIMALS NEED TO BE LET GO:", "RACCOON", "YOU ARE IN FRONT OF THE HOUSE.")]
    [InlineData("trollstale", "THE TROLL HAS HIDDEN THESE TREASURES:", "A DOLLAR AND A CENT", "YOU ARE FACING A DARK CAVE.")]
    public void NewPlayersPracticeThenPlay(string gameId, string listTitle, string lastItem, string firstRoom)
    {
        var folder = EducationalDisks.Folder(gameId);
        if (folder is null)
        {
            return;
        }

        using var run = new EducationalRunner(folder);
        Assert.True(run.RunUntilInput());
        Assert.Contains("PRESS ANY KEY TO CONTINUE.", run.Screen);

        run.Press(' ');
        Assert.True(run.RunUntilInput());
        Assert.Contains("HAVE YOU PLAYED THIS GAME BEFORE?", run.Screen);

        // TEACH: the space bar, then Return on the green screen, then the surprise
        run.Press('N');
        Assert.True(run.RunUntilInput());
        Assert.Contains("FIRST, PRESS THE SPACE BAR.", run.Screen);
        Assert.True(run.Engine.Display.LoRes);
        run.Press(' ');
        Assert.True(run.RunUntilInput());
        Assert.Contains("TO PICK YOUR CHOICE.", run.Screen);
        run.Press('\r');
        Assert.True(run.RunUntilInput());
        run.Press(' ');
        Assert.True(run.RunUntilInput());
        run.Press(' ');
        Assert.True(run.RunUntilInput());
        run.Press('\r');
        Assert.True(run.RunUntilInput());
        Assert.Contains("WOULD YOU LIKE MORE PRACTICE?", run.Screen);

        // the plot, six pages, and the things to find
        run.Press('N');
        for (int page = 0; page < 6; page++)
        {
            Assert.True(run.RunUntilInput());
            Assert.Contains("PRESS RETURN TO CONTINUE:", run.Screen);
            run.Press('\r');
        }

        Assert.True(run.RunUntilInput());
        Assert.Contains(listTitle, run.Screen);
        Assert.Contains(lastItem, run.Screen);
        run.Press('\r');
        Assert.True(run.RunUntilInput());
        Assert.Contains("YOU ARE NOW READY TO PLAY", run.Screen);
        run.Press('\r');

        Assert.True(run.RunUntilInput());
        Assert.Contains(firstRoom, run.Screen);
        Assert.Contains("1. ", run.Screen);
        Assert.Empty(run.Warnings);
    }

    [Fact]
    public void DragonsKeepFreesEveryAnimalAndWins()
    {
        var folder = EducationalDisks.Folder("dragonskeep");
        if (folder is null)
        {
            return;
        }

        using var run = new EducationalRunner(folder);
        run.StartGame("YOU ARE IN FRONT OF THE HOUSE.");
        run.TakeEverything("THE DRAGON WON'T LET YOU DO IT!!");

        Assert.True(run.RunUntilInput());
        Assert.Contains("GREAT!!  YOU HAVE SET EVERY ANIMAL FREE.", run.Screen);
        Assert.Contains("PRESS ANY KEY TO RE-BOOT.", run.Screen);

        run.Press(' ');
        Assert.True(run.RunUntilInput());
        Assert.Contains("PRESS ANY KEY TO CONTINUE.", run.Screen);
        Assert.Empty(run.Warnings);
    }

    [Fact]
    public void TrollsTaleFindsEveryTreasureAndWins()
    {
        var folder = EducationalDisks.Folder("trollstale");
        if (folder is null)
        {
            return;
        }

        using var run = new EducationalRunner(folder);
        run.StartGame("YOU ARE FACING A DARK CAVE.");
        run.TakeEverything("THE TROLL WON'T LET YOU TAKE IT!!");
        Assert.Contains("GREAT!!  YOU HAVE FOUND EVERY TREASURE.", run.Transcript.ToString());

        // the guard, then the crown in room 43, then the end
        run.Walk(run.Map.Path(run.Engine, 6)!);
        run.Choose(3);
        Assert.Equal(43, run.Engine.CurrentRoom);
        run.Choose(2);
        Assert.Contains("YOU HAVE WON TROLL'S TALE.", run.Screen);
        run.Press('\r');
        Assert.True(run.RunUntilInput());
        Assert.Contains("KING MARK THANKS YOU", run.Screen);
        run.Press('\r');
        Assert.True(run.RunUntilInput());
        Assert.Contains("PRESS ANY KEY TO RE-BOOT:", run.Screen);

        run.Press(' ');
        Assert.True(run.RunUntilInput());
        Assert.Contains("PRESS ANY KEY TO CONTINUE.", run.Screen);
        Assert.Empty(run.Warnings);
    }

    [Fact]
    public void TrollsTaleAnimatesUntilAKeyWhichOnlyStopsIt()
    {
        var folder = EducationalDisks.Folder("trollstale");
        if (folder is null)
        {
            return;
        }

        using var run = new EducationalRunner(folder);
        run.StartGame("YOU ARE FACING A DARK CAVE.");

        // the flashlight in room 4, then into the cave and on to the hut's fireplace room, 17
        run.TakeEverything("THE TROLL WON'T LET YOU TAKE IT!!", stopAfter: 1);
        run.Walk(run.Map.Path(run.Engine, 17)!);
        Assert.True(run.Engine.Animating);
        int choice = run.Engine.Choice;

        run.Press(' ');
        Assert.True(run.RunUntilInput());
        Assert.False(run.Engine.Animating);
        Assert.Equal(choice, run.Engine.Choice);
        Assert.Equal(17, run.Engine.CurrentRoom);
    }

    private static byte[] ReadFile(AppleDosFiles files, string name)
    {
        var stream = files.CreateReadStream(name);
        var bytes = new byte[stream.Size];
        stream.Read(bytes);
        return bytes;
    }

    private static string Md5(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(MD5.HashData(bytes));
}

/// <summary>A game's rooms and choices, from its CODE file, for finding the way with the engine's item state.</summary>
internal sealed class EducationalMap
{
    private readonly int[,,] _choices;
    private readonly int _rooms;

    public EducationalMap(EducationalEngine engine, int rooms)
    {
        _rooms = rooms;
        _choices = new int[rooms + 1, 2, 3];
        var bytes = engine.Disk.ReadTextSectors("CODE");
        for (int room = 1; room <= rooms; room++)
        {
            var record = bytes.AsSpan(room * 32, 32).ToArray().Select(b => (char)(b & 0x7f));
            var fields = new string([.. record]).Split('\r');
            int Number(int n) => int.Parse(fields[n], System.Globalization.CultureInfo.InvariantCulture);
            for (int c = 0; c < 3; c++)
            {
                _choices[room, 1, c] = Number(1 + c);
                _choices[room, 0, c] = Number(4 + c);
            }
        }
    }

    /// <summary>The choice that takes what is in a room: the one that leads nowhere while it is there.</summary>
    public int TakeChoice(EducationalEngine engine, int room)
        => Enumerable.Range(0, 3).First(c => _choices[room, Here(engine, room), c] == 0) + 1;

    /// <summary>A choice that leaves the room.</summary>
    public int AnyExit(EducationalEngine engine, int room)
        => Enumerable.Range(0, 3).First(c => Exit(engine, room, c) is > 0 and < 43) + 1;

    /// <summary>The choices, from 1, of the shortest way from where the player is; null when there is none yet.</summary>
    public List<int>? Path(EducationalEngine engine, int to)
    {
        int from = engine.CurrentRoom!.Value;
        var previous = new Dictionary<int, (int Room, int Choice)>();
        var queue = new Queue<int>([from]);
        var seen = new HashSet<int> { from };
        while (queue.Count > 0)
        {
            int room = queue.Dequeue();
            for (int c = 0; c < 3; c++)
            {
                // the guard's room and the last are not ways through
                int next = Exit(engine, room, c);
                if (next > 0 && next <= _rooms && next < 43 && seen.Add(next))
                {
                    previous[next] = (room, c + 1);
                    queue.Enqueue(next);
                }
            }
        }

        if (to != from && !previous.ContainsKey(to))
        {
            return null;
        }

        var path = new List<int>();
        for (int room = to; room != from; room = previous[room].Room)
        {
            path.Insert(0, previous[room].Choice);
        }

        return path;
    }

    private static int Here(EducationalEngine engine, int room) => engine.ItemThere[engine.ItemCheck[room]] != 0 ? 1 : 0;

    private int Exit(EducationalEngine engine, int room, int c) => _choices[room, Here(engine, room), c];
}

/// <summary>Runs an Applesoft educational game headless, pictures drawn at once, and presses keys when it waits.</summary>
internal sealed class EducationalRunner : IDisposable
{
    private readonly List<string> _warnings = [];

    public EducationalRunner(string folder)
    {
        var provider = new AdlEngineProvider();
        var container = new DirectoryGameContainer(folder);
        var detected = provider.Detect(container).OfType<EducationalDetectedGame>().First();
        Host = new HeadlessHost(new ListLog(_warnings), new MemorySaveStore()) { RandomSeed = 1983 };
        Engine = (EducationalEngine)provider.Create(Host, container, detected);
        Engine.InstantPictures = true;
        Engine.Display.LineCompleted += line => Transcript.AppendLine(line);
        Engine.Initialize();
    }

    public HeadlessHost Host { get; }

    public EducationalEngine Engine { get; }

    public EducationalMap Map { get; private set; } = null!;

    public int Ticks { get; private set; }

    public IReadOnlyList<string> Warnings => _warnings;

    public System.Text.StringBuilder Transcript { get; } = new();

    public string Screen => Engine.Display.GetScreenText();

    public bool RunUntilInput(int maxTicks = 20000)
    {
        for (int i = 0; i < maxTicks; i++)
        {
            var result = Engine.Tick(Ticks == 0 ? TimeSpan.Zero : Host.TickInterval);
            Ticks++;
            if (!result.Continue)
            {
                return false;
            }

            if (Engine.AwaitingInput && Engine.PendingEvents == 0)
            {
                return true;
            }
        }

        return false;
    }

    public void Press(char c)
    {
        if (c == '\r')
        {
            Host.Input.PushKey(Key.Return, ascii: '\r');
        }
        else
        {
            Host.Input.PushKey(Key.None, ascii: c);
        }
    }

    /// <summary>From the start to the first room, as someone who has played before.</summary>
    public void StartGame(string firstRoom)
    {
        Assert.True(RunUntilInput());
        Press(' ');
        Assert.True(RunUntilInput());
        Press('Y');
        Assert.True(RunUntilInput());
        Assert.Contains("PREPARE TO ENTER THE WORLD OF", Screen);
        Press('\r');
        Assert.True(RunUntilInput());
        Assert.Contains(firstRoom, Screen);
        Map = new EducationalMap(Engine, Engine.ItemCheck.Length - 2);
    }

    /// <summary>Stops an animation, then moves the cursor to a choice with the space bar and picks it with Return.</summary>
    public void Choose(int choice)
    {
        Assert.True(RunUntilInput());
        if (Engine.Animating)
        {
            Press(' ');
            Assert.True(RunUntilInput());
        }

        Transcript.Clear();
        while (Engine.Choice != choice)
        {
            Press(' ');
            Assert.True(RunUntilInput());
        }

        Press('\r');
        Assert.True(RunUntilInput());
    }

    /// <summary>Takes choices that change rooms.</summary>
    public void Walk(IEnumerable<int> choices)
    {
        foreach (int choice in choices)
        {
            int room = Engine.CurrentRoom!.Value;
            Choose(choice);
            Assert.NotEqual(room, Engine.CurrentRoom);
        }
    }

    /// <summary>
    /// Goes to the nearest room with something to take and takes it, stepping out and back in when
    /// the dragon or troll stops it, until nothing is left (or <paramref name="stopAfter"/> are taken).
    /// </summary>
    public void TakeEverything(string blocked, int stopAfter = int.MaxValue)
    {
        for (int taken = 0; taken < stopAfter; taken++)
        {
            var targets = Enumerable.Range(1, Engine.ItemInRoom.Length - 2)
                .Where(r => Engine.ItemInRoom[r] > 0)
                .Select(r => (Room: r, Path: Map.Path(Engine, r)))
                .Where(t => t.Path is not null)
                .OrderBy(t => t.Path!.Count)
                .ToList();
            Assert.True(targets.Count > 0 || Enumerable.Range(1, Engine.ItemInRoom.Length - 2).All(r => Engine.ItemInRoom[r] == 0), "something is left that cannot be reached");
            if (targets.Count == 0)
            {
                return;
            }

            var (room, path) = targets[0];
            Walk(path!);
            while (true)
            {
                Assert.Equal(room, Engine.CurrentRoom);
                bool last = Enumerable.Range(1, Engine.ItemInRoom.Length - 2).Count(r => Engine.ItemInRoom[r] > 0) == 1;
                Choose(Map.TakeChoice(Engine, room));
                bool stopped = Transcript.ToString().Contains(blocked, StringComparison.Ordinal);

                // the messages and their PRESS RETURN, back to the choices (or Dragon's Keep's end)
                while (!Screen.Contains("1. ", StringComparison.Ordinal) && !Screen.Contains("RE-BOOT", StringComparison.Ordinal))
                {
                    Press('\r');
                    Assert.True(RunUntilInput());
                }

                if (!stopped)
                {
                    if (last && Screen.Contains("RE-BOOT", StringComparison.Ordinal))
                    {
                        return;
                    }

                    break;
                }

                // step out and back in for a new picture
                Walk([Map.AnyExit(Engine, room)]);
                Walk(Map.Path(Engine, room)!);
            }
        }
    }

    public void Dispose() => Engine.Dispose();

    private sealed class ListLog(List<string> warnings) : ILog
    {
        public void Write(LogLevel level, string category, string message)
        {
            if (level >= LogLevel.Warning)
            {
                warnings.Add($"{category}: {message}");
            }
        }
    }
}

/// <summary>Where the tests find the disks: a folder under the games root.</summary>
internal static class EducationalDisks
{
    private static readonly Dictionary<string, string[]> FolderNames = new()
    {
        ["dragonskeep"] = ["dragonskeep-apple2", "dragons-keep", "Dragon's Keep (woz-a-day collection)", Path.Combine("__INPROGRESS", "dragons-keep")],
        ["trollstale"] = ["trollstale-apple2", "trolls-tale-appleII", Path.Combine("__INPROGRESS", "trolls-tale-appleII")],
    };

    public static string? Folder(string gameId)
    {
        var root = Environment.GetEnvironmentVariable("DAVENTRY_GAMES");
        if (string.IsNullOrEmpty(root))
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "sierra-games")))
            {
                dir = dir.Parent;
            }

            root = dir is null ? null : Path.Combine(dir.FullName, "sierra-games");
        }

        return root is null
            ? null
            : FolderNames[gameId].Select(name => Path.Combine(root, name)).FirstOrDefault(Directory.Exists);
    }

    public static AppleDosFiles? Files(string gameId)
    {
        var folder = Folder(gameId);
        var disk = folder is null
            ? null
            : Directory.EnumerateFiles(folder).FirstOrDefault(f => Path.GetExtension(f) is ".woz" or ".do" or ".dsk");
        return disk is null ? null : AppleDosFiles.Open(DiskImage.Open(Path.GetFileName(disk), File.ReadAllBytes(disk))!);
    }
}
