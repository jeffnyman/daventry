using System.Security.Cryptography;
using Daventry.Adl.Educational;
using Daventry.Core.Formats;
using Daventry.Core.Hosting;
using Daventry.Core.Input;
using Daventry.Core.Storage;

namespace Daventry.Adl.Tests;

/// <summary>Dragon's Keep, the Apple II educational game. The tests with the disk skip without it.</summary>
public sealed class DragonsKeepTests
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

    [Fact]
    public void DetectsTheWozADayDisk()
    {
        var folder = DragonsKeepDisk.Folder();
        if (folder is null)
        {
            return;
        }

        Assert.Equal("e4612c27c59aa16229a820ccd425fe2b", EducationalDetector.Md5(DragonsKeepDisk.Files()!, "GAME"));
        var games = new AdlEngineProvider().Detect(new DirectoryGameContainer(folder));

        var game = Assert.IsType<EducationalDetectedGame>(Assert.Single(games));
        Assert.Equal("dragonskeep", game.GameId);
        Assert.Equal("Dragon's Keep", game.Title);
        Assert.False(game.Unverified);
        Assert.Equal("adl", game.EngineId);
    }

    [Fact]
    public void PicturesMatchTheReferenceDrawer()
    {
        var files = DragonsKeepDisk.Files();
        if (files is null)
        {
            return;
        }

        byte[] Read(string name)
        {
            var stream = files.CreateReadStream(name);
            var bytes = new byte[stream.Size];
            stream.Read(bytes);
            return bytes;
        }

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
    public void NewPlayersPracticeThenPlay()
    {
        var folder = DragonsKeepDisk.Folder();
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

        // the plot, six pages, and the animals to free
        run.Press('N');
        for (int page = 0; page < 6; page++)
        {
            Assert.True(run.RunUntilInput());
            Assert.Contains("PRESS RETURN TO CONTINUE:", run.Screen);
            run.Press('\r');
        }

        Assert.True(run.RunUntilInput());
        Assert.Contains("THESE ANIMALS NEED TO BE LET GO:", run.Screen);
        Assert.Contains("RACCOON", run.Screen);
        run.Press('\r');
        Assert.True(run.RunUntilInput());
        Assert.Contains("YOU ARE NOW READY TO PLAY", run.Screen);
        run.Press('\r');

        Assert.True(run.RunUntilInput());
        Assert.Contains("YOU ARE IN FRONT OF THE HOUSE.", run.Screen);
        Assert.Contains("1. GO IN THE HOUSE.", run.Screen);
        Assert.Contains("3. GO AROUND TO THE BACK YARD.", run.Screen);
        Assert.Empty(run.Warnings);
    }

    [Fact]
    public void FreesEveryAnimalAndWins()
    {
        var folder = DragonsKeepDisk.Folder();
        if (folder is null)
        {
            return;
        }

        using var run = new EducationalRunner(folder);
        run.StartGame();
        var map = DragonsKeepMap.Read(run.Engine);

        while (run.Trapped.Count > 0)
        {
            // the nearest animal still trapped: some rooms open only once another animal is free
            var (room, animal, path) = map.AnimalRooms
                .Where(a => run.Trapped.Contains(a.Trap))
                .Select(a => (a.Room, a.Trap, Path: map.Path(run.Engine.CurrentRoom!.Value, a.Room, run.Trapped)))
                .Where(a => a.Path is not null)
                .OrderBy(a => a.Path!.Count)
                .First();

            // walk there, and try again whenever the dragon is in the picture
            run.Walk(path!);
            while (true)
            {
                Assert.Equal(room, run.Engine.CurrentRoom);
                run.Choose(map.FreeChoice(room));
                if (!run.Transcript.ToString().Contains("THE DRAGON WON'T LET YOU DO IT!!", StringComparison.Ordinal))
                {
                    break;
                }

                // step out and back in for a new picture
                int exit = map.AnyExit(room, run.Trapped);
                run.Walk([exit]);
                run.Walk(map.Path(run.Engine.CurrentRoom!.Value, room, run.Trapped)!);
            }

            run.Trapped.Remove(animal);
            if (run.Trapped.Count == 0)
            {
                break;
            }

            // the congratulations, the count and, for the last but one, the bells
            while (!run.Screen.Contains("1. ", StringComparison.Ordinal))
            {
                run.Press('\r');
                Assert.True(run.RunUntilInput());
            }
        }

        Assert.True(run.RunUntilInput());
        Assert.Contains("GREAT!!  YOU HAVE SET EVERY ANIMAL FREE.", run.Screen);
        Assert.Contains("PRESS ANY KEY TO RE-BOOT.", run.Screen);

        run.Press(' ');
        Assert.True(run.RunUntilInput());
        Assert.Contains("PRESS ANY KEY TO CONTINUE.", run.Screen);
        Assert.Empty(run.Warnings);
    }

    private static string Md5(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(MD5.HashData(bytes));
}

/// <summary>The rooms and choices of Dragon's Keep, from its CODE file, for finding the way.</summary>
internal sealed class DragonsKeepMap
{
    private readonly int[,,] _choices = new int[43, 2, 3];
    private readonly int[] _animalTrap = new int[43];
    private readonly int[] _animal = new int[43];

    /// <summary>Each room an animal waits in, and the animal's trap number.</summary>
    public List<(int Room, int Trap)> AnimalRooms { get; } = [];

    public static DragonsKeepMap Read(DragonsKeepEngine engine)
    {
        var map = new DragonsKeepMap();
        var bytes = engine.Disk.ReadTextSectors("CODE");
        for (int room = 1; room <= 42; room++)
        {
            var record = bytes.AsSpan(room * 32, 32).ToArray().Select(b => (char)(b & 0x7f));
            var fields = new string([.. record]).Split('\r');
            int Number(int n) => int.Parse(fields[n], System.Globalization.CultureInfo.InvariantCulture);
            map._animalTrap[room] = Number(0);
            for (int c = 0; c < 3; c++)
            {
                map._choices[room, 1, c] = Number(1 + c);
                map._choices[room, 0, c] = Number(4 + c);
            }

            map._animal[room] = Number(7);
            if (map._animal[room] > 0)
            {
                map.AnimalRooms.Add((room, map._animalTrap[room]));
            }
        }

        return map;
    }

    /// <summary>The choice that frees the animal in a room: the one that leads nowhere while it is trapped.</summary>
    public int FreeChoice(int room) => Enumerable.Range(0, 3).First(c => _choices[room, 1, c] == 0) + 1;

    /// <summary>A choice that leaves the room.</summary>
    public int AnyExit(int room, ISet<int> trapped)
        => Enumerable.Range(0, 3).First(c => Exits(room, trapped)[c] > 0) + 1;

    /// <summary>The choices, from 1, of the shortest way from one room to another; null when there is none yet.</summary>
    public List<int>? Path(int from, int to, ISet<int> trapped)
    {
        var previous = new Dictionary<int, (int Room, int Choice)>();
        var queue = new Queue<int>([from]);
        var seen = new HashSet<int> { from };
        while (queue.Count > 0)
        {
            int room = queue.Dequeue();
            if (room == to)
            {
                break;
            }

            var exits = Exits(room, trapped);
            for (int c = 0; c < 3; c++)
            {
                int next = exits[c];
                if (next > 0 && seen.Add(next))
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

    private int[] Exits(int room, ISet<int> trapped)
    {
        int here = trapped.Contains(_animalTrap[room]) ? 1 : 0;
        return [_choices[room, here, 0], _choices[room, here, 1], _choices[room, here, 2]];
    }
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
        Engine = (DragonsKeepEngine)provider.Create(Host, container, detected);
        Engine.InstantPictures = true;
        Engine.Display.LineCompleted += line => Transcript.AppendLine(line);
        Engine.Initialize();
    }

    public HeadlessHost Host { get; }

    public DragonsKeepEngine Engine { get; }

    public int Ticks { get; private set; }

    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>The traps of the animals not yet freed.</summary>
    public HashSet<int> Trapped { get; } = [.. Enumerable.Range(1, 16)];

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
    public void StartGame()
    {
        Assert.True(RunUntilInput());
        Press(' ');
        Assert.True(RunUntilInput());
        Press('Y');
        Assert.True(RunUntilInput());
        Assert.Contains("PREPARE TO ENTER THE WORLD OF:", Screen);
        Press('\r');
        Assert.True(RunUntilInput());
        Assert.Contains("YOU ARE IN FRONT OF THE HOUSE.", Screen);
    }

    /// <summary>Moves the cursor to a choice with the space bar and picks it with Return.</summary>
    public void Choose(int choice)
    {
        Assert.True(RunUntilInput());
        Transcript.Clear();
        while (Engine.Display.Cursor.Y != 20 + choice)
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

/// <summary>Where the tests find Dragon's Keep: a folder under the games root, by its woz-a-day name or ours.</summary>
internal static class DragonsKeepDisk
{
    private static readonly string[] FolderNames = ["dragonskeep-apple2", "Dragon's Keep (woz-a-day collection)"];

    public static string? Folder()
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
            : FolderNames.Select(name => Path.Combine(root, name)).FirstOrDefault(Directory.Exists);
    }

    public static AppleDosFiles? Files()
    {
        var folder = Folder();
        var woz = folder is null ? null : Directory.EnumerateFiles(folder, "*.woz").FirstOrDefault();
        return woz is null ? null : AppleDosFiles.Open(DiskImage.Open(Path.GetFileName(woz), File.ReadAllBytes(woz))!);
    }
}
