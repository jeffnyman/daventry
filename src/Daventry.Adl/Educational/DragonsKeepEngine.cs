using Daventry.Core.Hosting;
using Daventry.Core.Storage;

namespace Daventry.Adl.Educational;

/// <summary>
/// Dragon's Keep (Sierra On-Line, 1983), programmed by Al Lowe: free the sixteen animals the magic
/// dragon has trapped in the house, picking one of three choices with the space bar and Return.
/// A port of its Applesoft programs HELLO, DRAGON HELLO, TEACH and GAME, dated 4/7/83; what it
/// shares with Troll's Tale is in <see cref="EducationalEngine"/>.
/// </summary>
internal sealed class DragonsKeepEngine(IHost host, IGameContainer game, EducationalDetectedGame detected, DisplayOptions options)
    : EducationalEngine(host, game, detected, options)
{
    // where GAME BLOADs the pictures: the dragon, the animal and the room (12020)
    private const int DragonAddress = 32768;
    private const int AnimalAddress = 33968;
    private const int RoomAddress = 35168;

    private const int Rooms = 42;

    private int _dragon;
    private int _freed;

    protected override (int Row, string Presents) HelloTexts => (8, "PRESENTS");

    // ---- DRAGON HELLO 3000-3005 ----

    protected override async Task Credits()
    {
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
        await PressReturn(23, PromptEnd.NextLine);
        HiResFullScreen();

        // 390
        Home();
        Print();
    }

    // ---- TEACH 3000-4060, 1000-1140 ----

    protected override async Task TeachPages()
    {
        await PlotPage(1, "ANIMALS ARE TRAPPED IN THE HOUSE BY THE", string.Empty, "MAGIC DRAGON.");
        await PlotPage(3, "YOU SHOULD LET ALL OF THE ANIMALS GO.");
        await PlotPage(5, "YOU CAN'T LET AN ANIMAL GO IF THE DRAGON", "IS IN THE SAME PICTURE AS THE ANIMAL.");
        await PlotPage(8, "TO MAKE THE DRAGON GO AWAY YOU HAVE TO", string.Empty, "MAKE THE PICTURE CHANGE.");
        await PlotPage(11, "DURING THE GAME, TO SEE A LIST OF THE", string.Empty, "ANIMALS THAT ARE FREE, PRESS <F>.");
        await PlotPage(14, "DURING THE GAME, YOU CAN TURN THE SOUND", string.Empty, "ON OR OFF BY PRESSING THE <S> KEY, WHILE", "HOLDING DOWN THE <CTRL> KEY.");

        Home();
        Print("THESE ANIMALS NEED TO BE LET GO:");
        Print();
        for (int i = 1; i <= Items; i++)
        {
            Print(ItemNames[i]);
        }

        await PressReturn(23, PromptEnd.NextLine);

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
        _freed = 0;
        Room = 1;
        _dragon = 0;
        LoadGame(Rooms, messages: 29, itemFlags: Items);

        // 200
        LoadRoomText();
        Hgr();
        await DrawRoom();

        // 4000-6260
        while (!ShouldQuit)
        {
            ShowChoices();
            var picked = await Pick();
            if (picked == Picked.Quit)
            {
                return;
            }

            if (picked == Picked.Inventory)
            {
                await Inventory();
                continue;
            }

            Home();
            int result = ChoiceResult;
            if (result < 0)
            {
                // 7000
                VTab(21);
                Print(Messages[-result], newline: false);
                await PressReturn(24, PromptEnd.Home, ringFirst: false);
            }
            else if (result > 0)
            {
                // 8000
                Room = result;
                Choice = 1;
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
        if (_freed == Items)
        {
            await Winner();
            return true;
        }

        // 10060
        Print(TakenTexts[ItemInRoom[Room]]);
        await AnimalFreedTune();
        await FreeAnimalHere();
        await PressReturn(24, PromptEnd.Home, ringFirst: false);

        // 10080-10990
        Home();
        VTab(21);
        HTab(1);
        if (_freed == Items - 1)
        {
            Print("THERE IS ", newline: false);
            Flash();
            Print("ONLY 1 MORE", newline: false);
            Normal();
            Print(" ANIMAL LEFT!!");
            await (Sound != 0 ? Bell(7) : Task.CompletedTask);
            await FreeAnimalHere();
            await PressReturn(24, PromptEnd.Home, ringFirst: false);
        }

        // after the last but one, this goes to the top of the page, which the picture hides
        Print(_freed > Items - 6
            ? $"YOU ONLY HAVE {Items - _freed} ANIMALS LEFT TO FREE!"
            : $"THERE ARE STILL {Items - _freed} MORE ANIMALS TO HELP.");
        await PressReturn(24, PromptEnd.Home, ringFirst: false);
        return false;
    }

    private async Task FreeAnimalHere()
    {
        Choice = 1;
        ItemInRoom[Room] = 0;
        ItemThere[ItemCheck[Room]] = 0;
        await DrawRoom();
        LoadText("GONE");
    }

    private async Task Winner()
    {
        // 11000-11040
        Choice = 1;
        ItemInRoom[Room] = 0;
        ItemThere[ItemCheck[Room]] = 0;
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
        for (int i = 1; i <= Items; i++)
        {
            if (ItemThere[i] != 1)
            {
                Print(ItemNames[i]);
            }
        }

        VTab(12);
        HTab(16);
        PrintCount(_freed, "ANIMAL", " LET GO;");
        VTab(13);
        HTab(16);
        PrintCount(Items - _freed, "ANIMAL", " STILL TO HELP.");
        await PressReturn(24, PromptEnd.Home, ringFirst: false);
        HiResMixed();
        Home();
    }

    /// <summary>GAME 3000-3060: the room, its animal while it is trapped, and the dragon one time in eight.</summary>
    private async Task DrawRoom()
    {
        await DrawPicture(Bload($"ROOM{Room}.SPC"), RoomAddress, PictureDrawer.DrawCleared);
        if (ItemInRoom[Room] > 0)
        {
            await DrawPicture(Bload($"ITEM{ItemInRoom[Room]}.SPC"), AnimalAddress, PictureDrawer.DrawOver);
        }

        if (_dragon == 1)
        {
            await DrawPicture(Bload("ITEM0.SPC"), DragonAddress, PictureDrawer.DrawOver);
        }
    }

    // ---- sounds ----

    /// <summary>GAME 14000: a rising and falling warble, three times.</summary>
    private Task AnimalFreedTune()
    {
        if (Sound == 0)
        {
            return Task.CompletedTask;
        }

        var tones = new List<Tone>();
        for (int j = 1; j <= 3; j++)
        {
            for (int i = 88; i <= 121; i += 2)
            {
                Repeats = 4;
                AddNote(tones, 129 - i, 1);
                Repeats = 1;
                AddNote(tones, 128 + i, 1);
            }
        }

        return PlayIfSound(tones);
    }

    /// <summary>GAME 14100: twelve runs down the scale.</summary>
    private Task WinnerFanfare()
    {
        if (Sound == 0)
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

        return PlayIfSound(tones);
    }

    /// <summary>GAME 14400: Beulah the dragon sings, in clicks that slow down.</summary>
    private Task BeulahSings()
    {
        if (Sound == 0)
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
                AddPause(tones, j);
            }
        }

        for (int i = 1; i <= 25; i++)
        {
            AddNote(tones, 255, 1);
            AddPause(tones, j - 1);
        }

        return PlayIfSound(tones);
    }
}
