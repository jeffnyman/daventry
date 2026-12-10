using Daventry.Core.Hosting;
using Daventry.Core.Storage;

namespace Daventry.Adl.Educational;

/// <summary>
/// Dragon's Keep (Sierra On-Line, 1983), programmed by Al Lowe: free the sixteen animals the magic
/// dragon has trapped in the house, picking one of three choices with the space bar and Return.
/// A port of its four Applesoft programs, HELLO, DRAGON HELLO, TEACH and GAME, dated 4/7/83, line
/// numbers given in the comments. Rooms, choices and texts come from the disk's random-access
/// files, and the pictures from its .SPC files, drawn by the disk's own PICDRAWF.
/// </summary>
internal sealed class DragonsKeepEngine(IHost host, IGameContainer game, EducationalDetectedGame detected, DisplayOptions options)
    : ApplesoftEngine(host, game, detected, options)
{
    // where GAME BLOADs the pictures: the dragon, the animal and the room (12020)
    private const int DragonAddress = 32768;
    private const int AnimalAddress = 33968;
    private const int RoomAddress = 35168;

    private const int Rooms = 42;
    private const int Messages = 29;
    private const int Animals = 16;

    // what an empty FOR-NEXT pass and a pass of the title's key loop take in Applesoft, roughly
    private const double ForNextMs = 1.0;
    private const double KeyLoopMs = 2.5;

    // the time Applesoft takes to get from one &T or CALL to the next
    private const double StatementMs = 2.0;

    private readonly int[] _animalHere = new int[Rooms + 1];
    private readonly int[,] _choice1 = new int[Rooms + 1, 2];
    private readonly int[,] _choice2 = new int[Rooms + 1, 2];
    private readonly int[,] _choice3 = new int[Rooms + 1, 2];
    private readonly int[] _animalInRoom = new int[Rooms + 1];
    private readonly int[] _trapped = new int[Animals + 1];
    private readonly string[] _animalNames = new string[Animals + 1];
    private readonly string[] _freedTexts = new string[Animals + 1];
    private readonly string[] _messages = new string[Messages + 1];
    private readonly string[] _text = new string[5];

    // POKE 32767: the sound switch the programs leave each other
    private int _sound;

    // POKE 805: how many times the MUSIC machine repeats a note's length
    private int _repeats = 1;

    private int _room;
    private int _choice;
    private int _dragon;
    private int _freed;

    /// <summary>The room the player is in, once GAME runs.</summary>
    public override int? CurrentRoom => _room == 0 ? null : _room;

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

            bool teach = await DragonHello();
            if (teach && !ShouldQuit)
            {
                await Teach();
            }

            if (!ShouldQuit)
            {
                await RunGame();
            }
        }
    }

    // ---- HELLO ----

    private async Task Hello()
    {
        // 200-220
        Text();
        Home();
        VTab(8);
        Center("SIERRA ON-LINE INC.");
        VTab(16);
        Center("PRESENTS");

        // the title takes the disk a moment to load
        await Elapse(1500);
        LoadHiResPage("TITLE.PIC");
        Switch(49239);
        Switch(49232);
        Switch(49234);
        Switch(49236);
        await Elapse(500);
    }

    // ---- DRAGON HELLO ----

    /// <summary>The title, then whether the player has played before; true to run TEACH.</summary>
    private async Task<bool> DragonHello()
    {
        // 200
        _sound = 1;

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
                _sound = 69;
            }

            if (key == 'Y')
            {
                Switch(49233);
                break;
            }

            if (key == 'N')
            {
                HiResFullScreen();
                Print();
                return true;
            }
        }

        // 3000-3005: credits
        Home();
        Print("PREPARE TO ENTER THE WORLD OF:");
        VTab(5);
        Inverse();
        Center("   DRAGON'S KEEP   ");
        Normal();
        VTab(12);
        HTab(1);
        Print("GRAPHICS CREATED WITH THE GRAPHIC       MAGICIAN, BY PENGUIN SOFTWARE.");
        VTab(17);
        Center("PROGRAMMED BY AL LOWE");
        VTab(19);
        Center("WRITTEN BY MIKE MACCHESNEY");
        await PressReturn(23);
        HiResFullScreen();

        // 390
        Home();
        Print();
        return false;
    }

    // ---- TEACH ----

    private async Task Teach()
    {
        // 160-200
        Home();
        for (int i = 1; i <= Animals; i++)
        {
            _animalNames[i] = Field("ITEM", 32, i, 0);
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
            _choice = 3;
            VTab(22);
            Print(" 1. TURN THE SCREEN GREEN.");
            Print(" 2. TURN THE SCREEN BLACK.");
            Print(" 3. SEE A SURPRISE, THEN MORE.", newline: false);

            int key;
            do
            {
                HTab(1);
                VTab(21 + _choice);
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
                    _choice = _choice == 3 ? 1 : _choice + 1;
                }

                HTab(1);
                VTab(21 + _choice);
                key = await GetToggling();
                if (key != 13)
                {
                    continue;
                }

                if (_choice == 1)
                {
                    LoResColor = 4;
                    for (int n = 1; n <= 38; n++)
                    {
                        HLin(0, 39, n);
                        await Elapse(3);
                    }
                }
                else if (_choice == 2)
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

            Switch(49239);
            Switch(49234);
            Switch(49232);
            FillTextPage(0);
            await Elapse(999 * ForNextMs);
        }

        // 3000-3280: the plot
        await PlotPage(1, "ANIMALS ARE TRAPPED IN THE HOUSE BY THE", string.Empty, "MAGIC DRAGON.");
        await PlotPage(3, "YOU SHOULD LET ALL OF THE ANIMALS GO.");
        await PlotPage(5, "YOU CAN'T LET AN ANIMAL GO IF THE DRAGON", "IS IN THE SAME PICTURE AS THE ANIMAL.");
        await PlotPage(8, "TO MAKE THE DRAGON GO AWAY YOU HAVE TO", string.Empty, "MAKE THE PICTURE CHANGE.");
        await PlotPage(11, "DURING THE GAME, TO SEE A LIST OF THE", string.Empty, "ANIMALS THAT ARE FREE, PRESS <F>.");
        await PlotPage(14, "DURING THE GAME, YOU CAN TURN THE SOUND", string.Empty, "ON OR OFF BY PRESSING THE <S> KEY, WHILE", "HOLDING DOWN THE <CTRL> KEY.");

        // 4000-4060: the animals to free
        Home();
        Print("THESE ANIMALS NEED TO BE LET GO:");
        Print();
        for (int i = 1; i <= Animals; i++)
        {
            Print(_animalNames[i]);
        }

        await PressReturn(23);

        // 1000-1140: credits
        Home();
        Print("YOU ARE NOW READY TO PLAY");
        VTab(5);
        HTab(11);
        Inverse();
        Print("   DRAGON'S KEEP   ");
        Normal();
        VTab(10);
        HTab(1);
        Print("ANIMATION CREATED WITH THE GRAPHIC      MAGICIAN, BY PENGUIN SOFTWARE.");
        VTab(15);
        Center("PROGRAMMED BY AL LOWE");
        VTab(18);
        Center("TEXT AND GRAPHICS BY");
        Center("MIKE MACCHESNEY,  AL LOWE,");
        Center("MARGARET LOWE, AND RAE LYNN MACCHESNEY");
        await PressReturn(23);
        HiResFullScreen();
        Home();
        Print();
    }

    /// <summary>TEACH 2280-2440: lines of random colours sweep the lo-res screen, each with a tone.</summary>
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

    private async Task PlotPage(int row, params string[] lines)
    {
        Home();
        VTab(row);
        foreach (var line in lines)
        {
            Print(line);
        }

        await PressReturn(23);
    }

    // ---- GAME ----

    private async Task RunGame()
    {
        // 12020-12180, while the title stays up and the disk reads the game's files
        await Elapse(3000);
        _repeats = 1;
        _choice = 1;
        _freed = 0;
        _room = 1;
        _dragon = 0;
        Array.Clear(_animalHere);
        for (int i = 1; i <= Rooms; i++)
        {
            var code = ReadRecord("CODE", 32, i);
            int Number(int n) => n < code.Length && int.TryParse(code[n], out int v) ? v : 0;
            _animalHere[i] = Number(0);
            _choice1[i, 1] = Number(1);
            _choice2[i, 1] = Number(2);
            _choice3[i, 1] = Number(3);
            _choice1[i, 0] = Number(4);
            _choice2[i, 0] = Number(5);
            _choice3[i, 0] = Number(6);
            _animalInRoom[i] = Number(7);
        }

        for (int i = 1; i <= Animals; i++)
        {
            _animalNames[i] = Field("ITEM", 32, i, 0);
            _trapped[i] = 1;
        }

        for (int i = 1; i <= Animals; i++)
        {
            _freedTexts[i] = Field("CONG", 82, i, 0);
        }

        for (int i = 1; i <= Messages; i++)
        {
            _messages[i] = Field("MESSAGE", 124, i, 0);
        }

        // 200
        LoadRoomText();
        Hgr();
        await DrawRoom();

        // 4000-5120: the room's text and choices, and the keys
        while (!ShouldQuit)
        {
            ShowChoices();
            int key;
            while (true)
            {
                HTab(1);
                VTab(21 + _choice);
                key = await GetToggling();
                if (ShouldQuit || key == 13)
                {
                    break;
                }

                if (key == ' ')
                {
                    _choice++;
                    if (_choice > 3 || _text[_choice + 1].Length == 0)
                    {
                        _choice = 1;
                    }
                }

                if (key == 'F')
                {
                    await Inventory();
                    ShowChoices();
                }
            }

            if (ShouldQuit)
            {
                return;
            }

            // 6000-6260
            Home();
            int here = _trapped[_animalHere[_room]];
            int result = (_choice switch { 1 => _choice1, 2 => _choice2, _ => _choice3 })[_room, here];
            if (result < 0)
            {
                // 7000
                VTab(21);
                Print(_messages[-result], newline: false);
                await PressReturn(24);
            }
            else if (result > 0)
            {
                // 8000
                _room = result;
                _choice = 1;
                _dragon = Random.Next(8) + 1;
                LoadRoomText();
                await DrawRoom();
            }
            else if (await LetAnimalGo())
            {
                return;
            }
        }
    }

    private void ShowChoices()
    {
        // 4000-4060
        Home();
        VTab(21);
        Print(_text[1], newline: false);
        for (int i = 2; i <= 4; i++)
        {
            HTab(2);
            VTab(20 + i);
            if (_text[i].Length > 0)
            {
                Print($"{i - 1}. {_text[i]}", newline: false);
            }
        }
    }

    /// <summary>GAME 9000-11040: the choice that frees the animal here; true when the game is over.</summary>
    private async Task<bool> LetAnimalGo()
    {
        VTab(21);
        if (_dragon == 1)
        {
            Print("THE DRAGON WON'T LET YOU DO IT!!");
            await BeulahSings();
            return false;
        }

        _freed++;
        if (_freed == Animals)
        {
            await Winner();
            return true;
        }

        // 10060
        Print(_freedTexts[_animalInRoom[_room]]);
        await AnimalFreedTune();
        await FreeAnimalHere();
        await PressReturn(24);

        // 10080-10990
        Home();
        VTab(21);
        HTab(1);
        if (_freed == Animals - 1)
        {
            Print("THERE IS ", newline: false);
            Flash();
            Print("ONLY 1 MORE", newline: false);
            Normal();
            Print(" ANIMAL LEFT!!");
            await Bells();
            await FreeAnimalHere();
            await PressReturn(24);
        }

        Print(_freed > Animals - 6
            ? $"YOU ONLY HAVE {Animals - _freed} ANIMALS LEFT TO FREE!"
            : $"THERE ARE STILL {Animals - _freed} MORE ANIMALS TO HELP.");
        await PressReturn(24);
        return false;
    }

    private async Task FreeAnimalHere()
    {
        _choice = 1;
        _animalInRoom[_room] = 0;
        _trapped[_animalHere[_room]] = 0;
        await DrawRoom();
        LoadText("GONE");
    }

    private async Task Winner()
    {
        // 11000-11040
        _choice = 1;
        _animalInRoom[_room] = 0;
        _trapped[_animalHere[_room]] = 0;
        await DrawRoom();
        Home();
        VTab(21);
        HTab(1);
        await WinnerFanfare();
        Print("GREAT!!  YOU HAVE SET EVERY ANIMAL FREE.THANKS FOR PLAYING DRAGON'S KEEP!");
        await DrawPicture(Bload("LOGO.SPC"), DragonAddress, PictureDrawer.DrawCleared);
        Inverse();
        VTab(24);
        Center("   PRESS ANY KEY TO RE-BOOT.   ", newline: false);
        await Get();
        Print();
        Home();
        Normal();
    }

    private async Task Inventory()
    {
        // 13000-13200
        Text();
        Home();
        Print("YOU HAVE LET THESE ANIMALS GO:");
        Print();
        for (int i = 1; i <= Animals; i++)
        {
            if (_trapped[i] != 1)
            {
                Print(_animalNames[i]);
            }
        }

        VTab(12);
        HTab(16);
        Print(_freed < 10 ? " " : string.Empty, newline: false);
        Print($"{_freed} ANIMAL{(_freed != 1 ? "S" : string.Empty)} LET GO;", newline: false);
        VTab(13);
        HTab(16);
        int left = Animals - _freed;
        Print(left < 10 ? " " : string.Empty, newline: false);
        Print($"{left} ANIMAL{(left != 1 ? "S" : string.Empty)} STILL TO HELP.", newline: false);
        await PressReturn(24);
        Switch(49239);
        Switch(49232);
        Switch(49235);
        Switch(49236);
        Home();
    }

    /// <summary>GAME 2000-2120: the room's texts, HERE while its animal is trapped and GONE once it is free.</summary>
    private void LoadRoomText() => LoadText(_trapped[_animalHere[_room]] == 0 ? "GONE" : "HERE");

    private void LoadText(string fileName)
    {
        var fields = ReadRecord(fileName, 160, _room);
        for (int i = 1; i <= 4; i++)
        {
            _text[i] = i - 1 < fields.Length ? fields[i - 1] : string.Empty;
        }
    }

    /// <summary>GAME 3000-3060: the room, its animal while it is trapped, and the dragon one time in eight.</summary>
    private async Task DrawRoom()
    {
        await DrawPicture(Bload($"ROOM{_room}.SPC"), RoomAddress, PictureDrawer.DrawCleared);
        if (_animalInRoom[_room] > 0)
        {
            await DrawPicture(Bload($"ITEM{_animalInRoom[_room]}.SPC"), AnimalAddress, PictureDrawer.DrawOver);
        }

        if (_dragon == 1)
        {
            await DrawPicture(Bload("ITEM0.SPC"), DragonAddress, PictureDrawer.DrawOver);
        }
    }

    // ---- the subroutines the programs share ----

    /// <summary>GET, where Ctrl-S turns the sound on or off (GAME 22040, DRAGON HELLO and TEACH 20000).</summary>
    private async Task<int> GetToggling()
    {
        int key = await Get();
        if (key == 19)
        {
            _sound = _sound != 0 ? 0 : 1;
        }

        return key;
    }

    /// <summary>
    /// PRESS RETURN TO CONTINUE on line <paramref name="row"/>; any other key asks again with RETURN
    /// flashing and the bell (GAME 22000-22120, DRAGON HELLO 22000-24020, TEACH 22000-24005).
    /// </summary>
    private async Task PressReturn(int row)
    {
        bool game = row == 24;
        VTab(row);
        HTab(1);
        Print("PRESS RETURN TO CONTINUE:  ", newline: false);
        int key = await GetToggling();
        bool first = true;
        while (key != 13 && !ShouldQuit)
        {
            // GAME rings from the second wrong key on, the others from the first
            if (!game || !first)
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

        if (game)
        {
            // GAME 22020
            Home();
            Print();
        }
        else
        {
            VTab(23);
            HTab(1);
            Print();
        }
    }

    private void HiResFullScreen()
    {
        // DRAGON HELLO 25000, TEACH 1120
        Switch(49239);
        Switch(49232);
        Switch(49234);
        Switch(49236);
    }

    private string Field(string fileName, int recordLength, int record, int field)
    {
        var fields = ReadRecord(fileName, recordLength, record);
        return field < fields.Length ? fields[field] : string.Empty;
    }

    private Task BellIfSound() => _sound != 0 ? Bell() : Task.CompletedTask;

    /// <summary>GAME 14300: seven bells.</summary>
    private Task Bells() => _sound != 0 ? Bell(7) : Task.CompletedTask;

    /// <summary>GAME 14000: a rising and falling warble, three times.</summary>
    private Task AnimalFreedTune()
    {
        if (_sound == 0)
        {
            return Task.CompletedTask;
        }

        var tones = new List<Tone>();
        for (int j = 1; j <= 3; j++)
        {
            for (int i = 88; i <= 121; i += 2)
            {
                _repeats = 4;
                AddNote(tones, 129 - i, 1);
                _repeats = 1;
                AddNote(tones, 128 + i, 1);
            }
        }

        return PlayTones(tones);
    }

    /// <summary>GAME 14100: twelve runs down the scale.</summary>
    private Task WinnerFanfare()
    {
        if (_sound == 0)
        {
            return Task.CompletedTask;
        }

        var tones = new List<Tone>();
        for (int j = 1; j <= 12; j++)
        {
            for (int p = 1; p <= 88; p += 2)
            {
                AddNote(tones, p, 2);
            }
        }

        return PlayTones(tones);
    }

    /// <summary>GAME 14400: Beulah the dragon sings, in clicks that slow down.</summary>
    private Task BeulahSings()
    {
        if (_sound == 0)
        {
            return Task.CompletedTask;
        }

        var tones = new List<Tone>();
        int j;
        for (j = 7; j <= 9; j++)
        {
            for (int i = 1; i <= 25; i++)
            {
                AddNote(tones, 255, 1);
                tones.Add(new Tone(0, j * ForNextMs));
            }
        }

        for (int i = 1; i <= 25; i++)
        {
            AddNote(tones, 255, 1);
            tones.Add(new Tone(0, (j - 1) * ForNextMs));
        }

        return PlayTones(tones);
    }

    /// <summary>
    /// &amp;T pitch, duration: the MUSIC machine at $0300. Its loop clicks the speaker every pitch
    /// passes of ten cycles, and counts the length in 256 passes, the first count starting at the
    /// repeats poked into 805, and the whole length played that many times.
    /// </summary>
    private void AddNote(List<Tone> tones, int pitch, int duration)
    {
        int passesPerClick = pitch == 0 ? 256 : pitch;
        int length = duration == 0 ? 256 : duration;
        double passes = _repeats + 256.0 * (length - 1) + 256.0 * length * (_repeats - 1);
        double cycles = passes * 10 + passes / passesPerClick * 10;
        tones.Add(SpeakerTone(10 * passesPerClick + 9, cycles));
        tones.Add(new Tone(0, StatementMs));
    }

    /// <summary>TEACH 2420: POKE 768,S: POKE 769,D: CALL 770, CLEAR/MUSIC's tone, D being 10.</summary>
    private Task PageThreeTone(int pitch)
    {
        if (_sound == 0)
        {
            return Task.CompletedTask;
        }

        const int Duration = 10;
        double passes = 128 + 256.0 * (Duration - 1);
        double cycles = passes * 10 + passes / pitch * 11;
        return PlayTones([SpeakerTone(10 * pitch + 11, cycles), new Tone(0, StatementMs)]);
    }
}
