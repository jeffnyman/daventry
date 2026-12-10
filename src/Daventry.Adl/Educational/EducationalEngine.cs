using Daventry.Core.Hosting;
using Daventry.Core.Storage;

namespace Daventry.Adl.Educational;

/// <summary>
/// What Dragon's Keep and Troll's Tale share, both programmed by Al Lowe and dated 4/7/83: the quick
/// HELLO, the title that asks whether the player has played before, TEACH's practice with the
/// space bar and Return on the lo-res screen, and GAME's rooms of three choices read from the
/// CODE, HERE, GONE, ITEM, CONG and MESSAGE files. Each game's port gives its own texts, credits
/// and GAME; BASIC line numbers are in the comments.
/// </summary>
internal abstract class EducationalEngine(IHost host, IGameContainer game, EducationalDetectedGame detected, DisplayOptions options)
    : ApplesoftEngine(host, game, detected, options)
{
    /// <summary>How many treasures or animals there are to find, NI%.</summary>
    protected const int Items = 16;

    // what an empty FOR-NEXT pass and a pass of the title's key loop take in Applesoft, roughly
    protected const double ForNextMs = 1.0;
    private const double KeyLoopMs = 2.5;

    // the time Applesoft takes to get from one &T or CALL to the next
    private const double StatementMs = 2.0;

    /// <summary>How a PRESS RETURN TO CONTINUE subroutine leaves the screen.</summary>
    protected enum PromptEnd
    {
        /// <summary>HOME: PRINT.</summary>
        Home,

        /// <summary>VTAB 23: HTAB 1: PRINT.</summary>
        NextLine,

        /// <summary>Troll's Tale's last room: VTAB 1: PRINT when Return came first, HOME: PRINT after a wrong key.</summary>
        TopIfFirstTry,
    }

    /// <summary>The sound switch the programs leave each other in memory (32767 or 29438).</summary>
    protected int Sound { get; set; }

    /// <summary>POKE 805: how many times the MUSIC machine repeats a note's length.</summary>
    protected int Repeats { get; set; } = 1;

    /// <summary>CHOICE: the line the cursor picks, from 1.</summary>
    internal int Choice { get; set; }

    /// <summary>ROOM, once GAME runs.</summary>
    protected int Room { get; set; }

    /// <summary>The room the player is in, once GAME runs.</summary>
    public override int? CurrentRoom => Room == 0 ? null : Room;

    /// <summary>The four texts of the room: the description and three choices, TXT$(1) to TXT$(4).</summary>
    protected string[] Texts { get; } = new string[5];

    /// <summary>ITEM$: the names of the things to find.</summary>
    protected string[] ItemNames { get; } = new string[Items + 1];

    /// <summary>ICT: the item a room's choices depend on.</summary>
    internal int[] ItemCheck { get; private set; } = [];

    /// <summary>IR: the item whose picture is in a room, until it is taken.</summary>
    internal int[] ItemInRoom { get; private set; } = [];

    /// <summary>ITEM: 1 while an item has not been taken (ITEM(0) is always 0).</summary>
    internal int[] ItemThere { get; private set; } = [];

    /// <summary>CG$: what is said when an item is taken.</summary>
    protected string[] TakenTexts { get; } = new string[Items + 1];

    /// <summary>MESSAGE$.</summary>
    protected string[] Messages { get; private set; } = [];

    private int[,,] _choices = new int[0, 0, 0];

    /// <summary>The VTAB of SIERRA ON-LINE INC. in HELLO, and the line below it.</summary>
    protected abstract (int Row, string Presents) HelloTexts { get; }

    protected override async Task RunAsync()
    {
        // CALL 50688 reboots the disk, which runs HELLO again
        while (!ShouldQuit)
        {
            await Hello();
            if (ShouldQuit)
            {
                break;
            }

            if (await PlayedBefore())
            {
                await Credits();
            }
            else
            {
                await Teach();
            }

            if (!ShouldQuit)
            {
                await RunGame();
            }
        }
    }

    /// <summary>The credits for a player who has played before, ending with the hi-res title up.</summary>
    protected abstract Task Credits();

    /// <summary>TEACH after the practice: the plot, the list of things to find and the credits.</summary>
    protected abstract Task TeachPages();

    /// <summary>GAME, until the player wins and presses a key to reboot.</summary>
    protected abstract Task RunGame();

    // ---- HELLO ----

    private async Task Hello()
    {
        // 120-220
        Text();
        Home();
        var (row, presents) = HelloTexts;
        VTab(row);
        Center("SIERRA ON-LINE INC.");
        VTab(16);
        Center(presents);

        // the title takes the disk a moment to load
        await Elapse(1500);
        LoadHiResPage("TITLE.PIC");
        HiResFullScreen();
        await Elapse(500);
    }

    // ---- DRAGON HELLO and TROLL HELLO ----

    /// <summary>The title, then whether the player has played before: true for yes, false to run TEACH.</summary>
    private async Task<bool> PlayedBefore()
    {
        // 200
        Sound = 1;

        // 2020-2024: the title flips between showing the prompt and hiding it until a key
        while (!ShouldQuit)
        {
            Home();
            Switch(49235);
            VTab(23);
            HTab(8);
            Print("PRESS ANY KEY TO CONTINUE.", newline: false);
            if (await KeyPressedWithin(1000 * KeyLoopMs))
            {
                break;
            }

            Switch(49234);
            if (await KeyPressedWithin(4000 * KeyLoopMs))
            {
                Switch(49235);
                break;
            }
        }

        // 2040-2067
        while (!ShouldQuit)
        {
            Home();
            HTab(1);
            VTab(22);
            Print("HAVE YOU PLAYED THIS GAME BEFORE?       PRESS <Y> OR <N>:  ", newline: false);
            int key = await GetToggling();
            if (key == 'S')
            {
                Sound = 69;
            }

            if (key == 'Y')
            {
                Switch(49233);
                return true;
            }

            if (key == 'N')
            {
                HiResFullScreen();
                Print();
                return false;
            }
        }

        return true;
    }

    // ---- TEACH ----

    private async Task Teach()
    {
        // 160-200
        Home();
        for (int i = 1; i <= Items; i++)
        {
            ItemNames[i] = Field("ITEM", 32, i);
        }

        FillTextPage(0);

        // 2000: practice with the space bar and Return on the lo-res screen
        while (!ShouldQuit)
        {
            VTab(21);
            HTab(1);
            ClearToEndOfScreen();
            Switch(49235);
            Switch(49238);
            Switch(49232);
            Switch(49236);
            Print("FIRST, PRESS THE ", newline: false);
            Inverse();
            Print("SPACE BAR", newline: false);
            Normal();
            Print(".");
            Choice = 3;
            VTab(22);
            Print(" 1. TURN THE SCREEN GREEN.");
            Print(" 2. TURN THE SCREEN BLACK.");
            Print(" 3. SEE A SURPRISE, THEN MORE.", newline: false);

            int key;
            do
            {
                HTab(1);
                VTab(21 + Choice);
                key = await GetToggling();
            }
            while (key != ' ' && !ShouldQuit);

            VTab(21);
            HTab(1);
            ClearToEndOfLine();
            Print("NOW, PRESS ", newline: false);
            Inverse();
            Print("RETURN", newline: false);
            Normal();
            Print(" TO PICK YOUR CHOICE.", newline: false);

            // 2120-2400: the space bar moves the cursor, Return does the choice, until the surprise
            while (!ShouldQuit)
            {
                if (key == ' ')
                {
                    Choice = Choice == 3 ? 1 : Choice + 1;
                }

                HTab(1);
                VTab(21 + Choice);
                key = await GetToggling();
                if (key != 13)
                {
                    continue;
                }

                if (Choice == 1)
                {
                    LoResColor = 4;
                    for (int n = 1; n <= 38; n++)
                    {
                        HLin(0, 39, n);
                        await Elapse(3);
                    }
                }
                else if (Choice == 2)
                {
                    LoResColor = 0;
                    for (int n = 38; n >= 1; n--)
                    {
                        HLin(0, 39, n);
                        await Elapse(3);
                    }
                }
                else
                {
                    await Surprise();
                    break;
                }
            }

            // 2460-2540
            Text();
            Home();
            VTab(12);
            Print("WOULD YOU LIKE MORE PRACTICE?");
            Print();
            Print("PRESS <Y> FOR YES, OR <N> FOR NO:  ", newline: false);
            do
            {
                key = await GetToggling();
            }
            while (key != 'Y' && key != 'N' && !ShouldQuit);

            if (key == 'N')
            {
                break;
            }

            // the hi-res page shows for a second, then the practice again
            HiResFullScreen();
            FillTextPage(0);
            await Elapse(999 * ForNextMs);
        }

        await TeachPages();
    }

    /// <summary>TEACH's SPFX: lines of random colours sweep the lo-res screen, each with a tone.</summary>
    private async Task Surprise()
    {
        int y = 39, x = 0;
        for (int c = 0; c < 39 && !ShouldQuit; c++)
        {
            x = x == 39 ? 0 : x + 1;
            y = y == 1 ? 39 : y - 1;
            LoResColor = Random.Next(16);
            await PageThreeTone(x + 20);
            HLin(0, 39, x);
            HLin(0, 39, y);
            VLin(0, 39, y);
            VLin(0, 39, x);
            await Elapse(4 * StatementMs);
            await PageThreeTone(y + 20);
        }
    }

    /// <summary>A page of TEACH's plot: HOME, VTAB, the lines, then PRESS RETURN.</summary>
    protected async Task PlotPage(int row, params string[] lines)
    {
        Home();
        VTab(row);
        foreach (var line in lines)
        {
            Print(line);
        }

        await PressReturn(23, PromptEnd.NextLine);
    }

    // ---- GAME ----

    /// <summary>GAME 12100-12160: the rooms from CODE, the items from ITEM, CONG's texts and the messages.</summary>
    protected void LoadGame(int rooms, int messages, int itemFlags)
    {
        ItemCheck = new int[rooms + 2];
        ItemInRoom = new int[rooms + 2];
        ItemThere = new int[itemFlags + 1];
        _choices = new int[rooms + 2, 2, 3];
        for (int i = 1; i <= rooms; i++)
        {
            var code = ReadRecord("CODE", 32, i);
            int Number(int n) => n < code.Length && int.TryParse(code[n], out int v) ? v : 0;
            ItemCheck[i] = Number(0);
            for (int c = 0; c < 3; c++)
            {
                _choices[i, 1, c] = Number(1 + c);
                _choices[i, 0, c] = Number(4 + c);
            }

            ItemInRoom[i] = Number(7);
        }

        for (int i = 1; i <= Items; i++)
        {
            ItemNames[i] = Field("ITEM", 32, i);
        }

        for (int i = 1; i <= itemFlags; i++)
        {
            ItemThere[i] = 1;
        }

        for (int i = 1; i <= Items; i++)
        {
            TakenTexts[i] = Field("CONG", 82, i);
        }

        Messages = new string[messages + 1];
        for (int i = 1; i <= messages; i++)
        {
            Messages[i] = Field("MESSAGE", 124, i);
        }
    }

    /// <summary>HERE: 1 while the room's item has not been taken, picking the room's first or second set of choices.</summary>
    protected int Here => ItemThere[ItemCheck[Room]];

    /// <summary>C1, C2 or C3 of the room for the choice: a room, a message (negative) or taking the item (0).</summary>
    protected int ChoiceResult => _choices[Room, Here, Choice - 1];

    /// <summary>The room's texts: HERE while its item is there, GONE once it is taken.</summary>
    protected void LoadRoomText() => LoadText(Here == 0 ? "GONE" : "HERE");

    protected void LoadText(string fileName)
    {
        var fields = ReadRecord(fileName, 160, Room);
        for (int i = 1; i <= 4; i++)
        {
            Texts[i] = i - 1 < fields.Length ? fields[i - 1] : string.Empty;
        }
    }

    /// <summary>GAME 4000-4060: the description on line 21 and the choices below it.</summary>
    protected void ShowChoices()
    {
        Home();
        VTab(21);
        Print(Texts[1], newline: false);
        for (int i = 2; i <= 4; i++)
        {
            HTab(2);
            VTab(20 + i);
            if (Texts[i].Length > 0)
            {
                Print($"{i - 1}. {Texts[i]}", newline: false);
            }
        }
    }

    /// <summary>What the player did at GAME's choices.</summary>
    protected enum Picked
    {
        /// <summary>Return, on <see cref="Choice"/>.</summary>
        Choice,

        /// <summary>F, to see what has been found (then GOTO 4000).</summary>
        Inventory,

        /// <summary>The player quit.</summary>
        Quit,
    }

    /// <summary>
    /// GAME 5000-5120: the space bar moves the cursor down the choices, F asks for what has been
    /// found, and Return picks. <paramref name="positioned"/> starts at GET with the cursor where it
    /// is, as Troll's Tale does after an animation.
    /// </summary>
    protected async Task<Picked> Pick(bool positioned = false)
    {
        while (!ShouldQuit)
        {
            if (!positioned)
            {
                HTab(1);
                VTab(21 + Choice);
            }

            positioned = false;
            int key = await GetToggling();
            if (key == 13)
            {
                return Picked.Choice;
            }

            if (key == ' ')
            {
                Choice++;
                if (Choice > 3 || Texts[Choice + 1].Length == 0)
                {
                    Choice = 1;
                }
            }

            if (key == 'F')
            {
                return Picked.Inventory;
            }
        }

        return Picked.Quit;
    }

    /// <summary>A count in the inventory: a space before one digit, the noun plural unless one.</summary>
    protected void PrintCount(int count, string noun, string rest)
    {
        Print(count < 10 ? " " : string.Empty, newline: false);
        Print($"{count} {noun}{(count != 1 ? "S" : string.Empty)}{rest}", newline: false);
    }

    // ---- the subroutines the programs share ----

    /// <summary>GET, where Ctrl-S turns the sound on or off.</summary>
    protected async Task<int> GetToggling()
    {
        int key = await Get();
        if (key == 19)
        {
            Sound = Sound != 0 ? 0 : 1;
        }

        return key;
    }

    /// <summary>
    /// PRESS RETURN TO CONTINUE on line <paramref name="row"/>; any other key asks again with RETURN
    /// flashing, ringing the bell from the first wrong key or, with <paramref name="ringFirst"/> false
    /// (Dragon's Keep's GAME), from the second.
    /// </summary>
    protected async Task PressReturn(int row, PromptEnd end, bool ringFirst = true)
    {
        VTab(row);
        HTab(1);
        Print("PRESS RETURN TO CONTINUE:  ", newline: false);
        int key = await GetToggling();
        bool first = true;
        bool firstTry = key == 13;
        while (key != 13 && !ShouldQuit)
        {
            if (ringFirst || !first)
            {
                await BellIfSound();
            }

            first = false;
            VTab(row);
            HTab(1);
            Print("PRESS ", newline: false);
            Flash();
            Print("RETURN", newline: false);
            Normal();
            Print(" TO CONTINUE:  ", newline: false);
            key = await GetToggling();
        }

        switch (end)
        {
            case PromptEnd.TopIfFirstTry when firstTry:
                VTab(1);
                Print();
                break;
            case PromptEnd.NextLine:
                VTab(23);
                HTab(1);
                Print();
                break;
            default:
                Home();
                Print();
                break;
        }
    }

    /// <summary>The hi-res page full screen: POKE 49239, 49232, 49234, 49236.</summary>
    protected void HiResFullScreen()
    {
        Switch(49239);
        Switch(49232);
        Switch(49234);
        Switch(49236);
    }

    /// <summary>The hi-res page with text below: POKE 49239, 49232, 49235, 49236.</summary>
    protected void HiResMixed()
    {
        Switch(49239);
        Switch(49232);
        Switch(49235);
        Switch(49236);
    }

    protected string Field(string fileName, int recordLength, int record)
    {
        var fields = ReadRecord(fileName, recordLength, record);
        return fields.Length > 0 ? fields[0] : string.Empty;
    }

    protected Task BellIfSound() => Sound != 0 ? Bell() : Task.CompletedTask;

    /// <summary>
    /// &amp;T pitch, duration: the MUSIC machine at $0300. Its loop clicks the speaker every pitch
    /// passes of ten cycles, and counts the length in 256 passes, the first count starting at the
    /// repeats poked into 805, and the whole length played that many times.
    /// </summary>
    protected void AddNote(List<Tone> tones, int pitch, int duration)
    {
        int passesPerClick = (pitch & 0xff) == 0 ? 256 : pitch & 0xff;
        int length = duration == 0 ? 256 : duration;
        double passes = Repeats + 256.0 * (length - 1) + 256.0 * length * (Repeats - 1);
        double cycles = passes * 10 + passes / passesPerClick * 10;
        tones.Add(SpeakerTone(10 * passesPerClick + 9, cycles));
        tones.Add(new Tone(0, StatementMs));
    }

    /// <summary>A FOR-NEXT pause of <paramref name="passes"/> empty passes, as silence among tones.</summary>
    protected static void AddPause(List<Tone> tones, int passes) => tones.Add(new Tone(0, passes * ForNextMs));

    /// <summary>Plays the tones if the sound is on.</summary>
    protected Task PlayIfSound(List<Tone> tones) => Sound != 0 ? PlayTones(tones) : Task.CompletedTask;

    /// <summary>TEACH: POKE 768,S: POKE 769,D: CALL 770, CLEAR/MUSIC's tone, D being 10.</summary>
    private Task PageThreeTone(int pitch)
    {
        if (Sound == 0)
        {
            return Task.CompletedTask;
        }

        const int Duration = 10;
        double passes = 128 + 256.0 * (Duration - 1);
        double cycles = passes * 10 + passes / pitch * 11;
        return PlayTones([SpeakerTone(10 * pitch + 11, cycles), new Tone(0, StatementMs)]);
    }
}
