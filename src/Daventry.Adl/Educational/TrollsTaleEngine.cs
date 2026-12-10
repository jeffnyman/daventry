using Daventry.Core.Hosting;
using Daventry.Core.Storage;

namespace Daventry.Adl.Educational;

/// <summary>
/// Troll's Tale (Sierra On-Line, 1983) on the Apple II, programmed by Al Lowe: find the sixteen
/// treasures the troll has hidden from Mark, the dwarf king, and take them to the guard. Not the
/// PC booter ScummVM's preAGI engine plays, but the Applesoft original of the same design as
/// Dragon's Keep: a port of HELLO, TROLL HELLO, TEACH and GAME, dated 4/7/83, with what the two
/// share in <see cref="EducationalEngine"/>. Four rooms animate by drawing a picture over and over.
/// </summary>
internal sealed class TrollsTaleEngine(IHost host, IGameContainer game, EducationalDetectedGame detected, DisplayOptions options)
    : EducationalEngine(host, game, detected, options)
{
    // where GAME BLOADs the pictures: the troll, the treasure or animation, and the room (12020)
    private const int TrollAddress = 32400;
    private const int ItemAddress = 32000;
    private const int RoomAddress = 31000;

    private const int Rooms = 43;

    /// <summary>The guard's item, ITEM(17), cleared once every treasure is found.</summary>
    private const int Guard = 17;

    private const int CrownRoom = 43;
    private const int LastRoom = 44;

    // GAME 30200: the rooms the troll never comes into
    private static readonly int[] NoTrolls = [1, 3, 4, 8, 17, 22, 25, 28, 31, 32, 35, 39, 41, 42];

    // GAME 30400: the rooms with looped animation
    private static readonly int[] LoopRooms = [17, 22, 25, 31];

    // the picture at the troll's address: TROLL.SPC, and CROWN.SPC at the end (11010)
    private byte[] _trollPicture = [];
    private int _troll;
    private bool _loop;
    private int _found;

    protected override (int Row, string Presents) HelloTexts => (10, "PRESENTS ");

    // ---- TROLL HELLO 3000-3081 ----

    protected override async Task Credits()
    {
        Home();
        Print("PREPARE TO ENTER THE WORLD OF");
        VTab(5);
        Inverse();
        Center("    TROLL'S TALE   ");
        Normal();
        VTab(12);
        HTab(1);
        Print("ANIMATION CREATED WITH THE GRAPHIC      MAGICIAN, BY PENGUIN SOFTWARE.");
        VTab(17);
        Center("PROGRAMMED BY AL LOWE");
        VTab(19);
        Center("WRITTEN BY MIKE MACCHESNEY");
        await PressReturn(23, PromptEnd.Home);
        HiResFullScreen();

        // 390
        Home();
        Print();
    }

    // ---- TEACH 3000-4080, 1000-1100 ----

    protected override async Task TeachPages()
    {
        await PlotPage(1, "THE EVIL TROLL HAS HIDDEN ALL THE", string.Empty, "TREASURES OF MARK, THE DWARF KING.");
        await PlotPage(3, "HELP KING MARK FIND HIS TREASURES.");
        await PlotPage(5, "YOU CAN'T TAKE A TREASURE IF THE TROLL", string.Empty, "IS IN THE SAME PICTURE AS THE TREASURE.");
        await PlotPage(8, "TO MAKE THE TROLL GO AWAY YOU HAVE TO", string.Empty, "MAKE THE PICTURE CHANGE.");
        await PlotPage(12, "DURING THE GAME, SEE THE TREASURE YOU", string.Empty, "HAVE ALREADY FOUND BY PRESSING <F>.");
        await PlotPage(16, "DURING THE GAME, YOU CAN TURN THE SOUND", string.Empty, "ON OR OFF BY PRESSING THE <S> KEY, WHILE", "HOLDING DOWN THE <CTRL> KEY.");

        Home();
        Print("THE TROLL HAS HIDDEN THESE TREASURES:");
        Print();
        for (int i = 1; i <= Items; i++)
        {
            Print(ItemNames[i]);
        }

        await PressReturn(23, PromptEnd.NextLine);

        Home();
        Print("YOU ARE NOW READY TO PLAY");
        VTab(5);
        Inverse();
        Center("   TROLL'S TALE   ");
        Normal();
        VTab(12);
        HTab(1);
        Print("GRAPHICS CREATED WITH THE GRAPHIC       MAGICIAN, BY PENGUIN SOFTWARE.");
        VTab(17);
        Center("PROGRAMMED BY AL LOWE");
        VTab(19);
        Center("TEXT AND GRAPHICS BY MIKE MACCHESNEY");
        await PressReturn(23, PromptEnd.NextLine);
        HiResFullScreen();
        Home();
        Print();
    }

    // ---- GAME ----

    protected override async Task RunGame()
    {
        // 12020-12180, while the title stays up and the disk reads the game's files
        await Elapse(3000);
        Repeats = 1;
        Choice = 1;
        _found = 0;
        Room = 1;
        _troll = 0;
        _loop = false;
        _trollPicture = Bload("TROLL.SPC");
        LoadGame(Rooms, messages: 17, itemFlags: 20);

        // 200
        LoadRoom();
        LoadRoomText();
        Hgr();
        await DrawRoom();

        // 4000-8060
        while (!ShouldQuit)
        {
            ShowChoices();
            bool positioned = false;
            if (_loop)
            {
                // 4080-4140: the picture animates until a key, which only stops it
                VTab(22);
                HTab(1);
                Flash();
                Print(" ", newline: false);
                Normal();
                await Animate(Bload($"LOOP{Room}.SPC"), ItemAddress);
                VTab(22);
                HTab(1);
                Print(" ", newline: false);
                HTab(1);
                positioned = true;
            }

            var picked = await Pick(positioned);
            if (picked == Picked.Quit)
            {
                return;
            }

            if (picked == Picked.Inventory)
            {
                await Inventory();
                continue;
            }

            // 6000-6260
            Home();
            int result = ChoiceResult;
            if (result < 0)
            {
                // 7000
                VTab(21);
                Print(Messages[-result], newline: false);
                await Wait();
                continue;
            }

            if (result == 0)
            {
                await TakeTreasure();
                continue;
            }

            Room = result;
            if (Room == CrownRoom)
            {
                // 11000-11010: the guard's room, the crown where the troll was
                LoadRoom();
                _trollPicture = Bload("CROWN.SPC");
                LoadRoomText();
                await DrawRoom();
                Choice = 1;
                continue;
            }

            if (Room == LastRoom)
            {
                await Winner();
                return;
            }

            // 8020-8060
            Choice = 1;
            _troll = Random.Next(8) + 1;
            LoadRoom();
            LoadRoomText();
            await DrawRoom();
        }
    }

    /// <summary>GAME 9000-10990: the choice that takes the treasure here.</summary>
    private async Task TakeTreasure()
    {
        VTab(21);
        if (_troll == 1)
        {
            Print("THE TROLL WON'T LET YOU TAKE IT!!");
            await TrollLaughs();
            await Wait();
            return;
        }

        _found++;
        if (_found == Items)
        {
            _found = Items + 1;
        }

        // 10060
        Print(TakenTexts[ItemInRoom[Room]]);
        await FoundTune();
        await TakeItemHere();
        await Wait();

        // 10080-10140
        Home();
        VTab(21);
        HTab(1);
        if (_found > Items)
        {
            Print("GREAT!!  YOU HAVE FOUND EVERY TREASURE. TAKE THE TREASURES TO THE GUARD.");
            ItemThere[Guard] = 0;
        }
        else if (_found == Items - 1)
        {
            Print("YOU HAVE ", newline: false);
            Flash();
            Print("ONLY 1 MORE", newline: false);
            Normal();
            Print(" TREASURE LEFT!");
            await OneLeftTune();
            await TakeItemHere();
        }
        else if (_found > Items - 6)
        {
            Print($"YOU ONLY HAVE {Items - _found} TREASURES TO FIND!");
        }
        else
        {
            Print($"THERE ARE STILL {Items - _found} TREASURES TO FIND.");
        }

        await Wait();
    }

    private async Task TakeItemHere()
    {
        Choice = 1;
        ItemInRoom[Room] = 0;
        ItemThere[ItemCheck[Room]] = 0;
        await DrawRoom();
        LoadText("GONE");
    }

    /// <summary>GAME 11100-11990: the troll's picture, now the crown, and the end.</summary>
    private async Task Winner()
    {
        _troll = 1;
        await DrawTroll();
        Home();
        VTab(21);
        HTab(1);
        await WinnerTune();
        Print("YOU HAVE WON TROLL'S TALE.  THE GUARD   WAS REALLY KING MARK.");
        await Wait();
        Home();
        VTab(21);
        HTab(1);
        Print("KING MARK THANKS YOU, MAKES YOU AN      HONORARY DWARF, AND ASKS YOU NOT TO TELLTHE SECRET OF TROLL'S TALE!");
        await Wait();
        VTab(24);
        HTab(1);
        ClearToEndOfScreen();
        await DrawPicture(Bload("LOGO.SPC"), RoomAddress, PictureDrawer.DrawCleared);
        Inverse();
        Center("   PRESS ANY KEY TO RE-BOOT:   ", newline: false);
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
        if (_found > 15)
        {
            Print("YOU HAVE FOUND:");
            VTab(10);
            Flash();
            Center("   EVERYTHING!!  ");
            Normal();
            VTab(18);
            Print("NOW, GO TALK TO THE GUARD.");
        }
        else
        {
            Print("YOU HAVE FOUND THESE TREASURES:");
            Print();
            for (int i = 1; i <= Items; i++)
            {
                if (ItemThere[i] != 1)
                {
                    Print(ItemNames[i]);
                }
            }

            VTab(12);
            HTab(21);
            PrintCount(_found, "TREASURE", " FOUND;");
            VTab(13);
            HTab(21);
            PrintCount(Items - _found, "TREASURE", " TO GO.");
        }

        await Wait();
        HiResMixed();
        Home();
    }

    /// <summary>GAME 22000-22060: PRESS RETURN, which in the last room keeps the text on the screen.</summary>
    private Task Wait() => PressReturn(24, Room == LastRoom ? PromptEnd.TopIfFirstTry : PromptEnd.Home);

    /// <summary>
    /// GAME 1000-1126: the troll leaves the rooms it never comes into, and a room without a treasure
    /// to show may animate.
    /// </summary>
    private void LoadRoom()
    {
        if (_troll == 1 && NoTrolls.Contains(Room))
        {
            _troll = 0;
        }

        _loop = ItemInRoom[Room] == 0 && LoopRooms.Contains(Room);
    }

    /// <summary>GAME 3000-3080: the room, its treasure while it is there, and the troll one time in eight.</summary>
    private async Task DrawRoom()
    {
        await DrawPicture(Bload($"ROOM{Room}.SPC"), RoomAddress, PictureDrawer.DrawCleared);
        if (ItemInRoom[Room] > 0)
        {
            await DrawPicture(Bload($"ITEM{ItemInRoom[Room]}.SPC"), ItemAddress, PictureDrawer.DrawOver);
        }

        await DrawTroll();
    }

    private async Task DrawTroll()
    {
        // 3055
        if (_troll == 1 && !_loop)
        {
            await DrawPicture(_trollPicture, TrollAddress, PictureDrawer.DrawOver);
        }
    }

    // ---- sounds ----

    /// <summary>GAME 14000: three rising notes, three times, four times over.</summary>
    private Task FoundTune()
    {
        if (Sound == 0)
        {
            return Task.CompletedTask;
        }

        var tones = new List<Tone>();
        for (int h = 1; h <= 4; h++)
        {
            for (int j = 1; j <= 3; j++)
            {
                for (int i = 30; i <= 100; i += 30)
                {
                    Repeats = 6;
                    AddNote(tones, 129 - i, 1);
                }
            }

            AddPause(tones, 60);
        }

        return PlayIfSound(tones);
    }

    /// <summary>GAME 14100: a long climb.</summary>
    private Task WinnerTune()
    {
        if (Sound == 0)
        {
            return Task.CompletedTask;
        }

        var tones = new List<Tone>();
        for (int j = 1; j <= 50; j++)
        {
            for (int i = 30; i <= 100; i += 30)
            {
                Repeats = 5;
                AddNote(tones, 250 - (j * 3) - i, 1);
            }
        }

        return PlayIfSound(tones);
    }

    /// <summary>GAME 14220-14320: the troll's clicks, quickening, slowing and running on.</summary>
    private Task TrollLaughs()
    {
        if (Sound == 0)
        {
            return Task.CompletedTask;
        }

        var tones = new List<Tone>();
        Repeats = 1;
        for (int j = 12; j >= 9; j--)
        {
            for (int i = 1; i <= 12; i++)
            {
                AddNote(tones, 255, 1);
                AddPause(tones, j);
            }
        }

        for (int j = 8; j <= 11; j++)
        {
            for (int i = 1; i <= 12; i++)
            {
                AddNote(tones, 255, 1);
                AddPause(tones, j);
            }
        }

        for (int i = 1; i <= 80; i++)
        {
            AddNote(tones, 255, 1);
            AddPause(tones, 12);
        }

        return PlayIfSound(tones);
    }

    /// <summary>GAME 14500: a shorter climb, for the last treasure but one.</summary>
    private Task OneLeftTune()
    {
        if (Sound == 0)
        {
            return Task.CompletedTask;
        }

        var tones = new List<Tone>();
        for (int j = 1; j <= 20; j++)
        {
            for (int i = 30; i <= 100; i += 30)
            {
                Repeats = 4;
                AddNote(tones, 250 - (j * 2) - i, 1);
            }
        }

        return PlayIfSound(tones);
    }
}
