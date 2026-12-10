namespace Daventry.Adl.Educational;

/// <summary>
/// Draws the pictures of Sierra's 1983 Apple II educational games, made with Penguin Software's
/// Graphics Magician, by running the drawer the games load from their disks (PICDRAWF, at $8C00)
/// on a 6502. The drawer calls four Applesoft ROM routines, which are supplied here: HCOLOR=
/// ($F6EC), HPOSN ($F411), HGLIN ($F53A) and BKGND ($F3F4), with the ROM's zero-page variables,
/// colour table, bit masks and colour shift on odd bytes. The line is ScummVM's
/// GraphicsMan_v1::drawLine, its port of the same routine.
/// </summary>
internal sealed class PictureDrawer
{
    /// <summary>Where the games load the drawer.</summary>
    public const ushort LoadAddress = 0x8C00;

    /// <summary>Clears the screen to white, then draws the picture.</summary>
    public const ushort DrawCleared = 0x8E30;

    /// <summary>Draws the picture over what is on the screen.</summary>
    public const ushort DrawOver = 0x8E35;

    /// <summary>Where the drawer finds the address of the picture data.</summary>
    private const ushort PicturePointer = 0x8E00;

    private const ushort HiResPage1 = 0x2000;
    private const int HiResSize = 0x2000;

    // Applesoft's zero-page variables for hi-res graphics
    private const int Gbasl = 0x26;
    private const int Hmask = 0x30;
    private const int Hcolor1 = 0x1C;
    private const int HgrX = 0xE0;
    private const int HgrY = 0xE2;
    private const int HgrColor = 0xE4;
    private const int Hndx = 0xE5;
    private const int Hpag = 0xE6;

    // what the ROM routines take, roughly, in clock cycles: HGLIN steps from byte to byte rather
    // than setting the position afresh for every point, as the port does
    private const int HColorCycles = 20;
    private const int HPosnCycles = 70;
    private const int LineStepCycles = 35;
    private const int BackgroundByteCycles = 18;

    private static readonly byte[] ColorTable = [0x00, 0x2A, 0x55, 0x7F, 0x80, 0xAA, 0xD5, 0xFF];
    private static readonly byte[] MaskTable = [0x81, 0x82, 0x84, 0x88, 0x90, 0xA0, 0xC0];

    private readonly Cpu6502 _cpu = new();

    /// <param name="drawer">PICDRAWF as BLOAD would load it, at <see cref="LoadAddress"/>.</param>
    public PictureDrawer(ReadOnlySpan<byte> drawer)
    {
        drawer.CopyTo(_cpu.Memory.AsSpan(LoadAddress));
        _cpu.Memory[Hpag] = HiResPage1 >> 8;
        _cpu.Hooks[0xF6EC] = HColor;
        _cpu.Hooks[0xF411] = c => HPosn(c, c.X | c.Y << 8, c.A);
        _cpu.Hooks[0xF53A] = HGLine;
        _cpu.Hooks[0xF3F4] = Background;
    }

    /// <summary>The 8 KB hi-res page 1, in the Apple II's interleaved order.</summary>
    public Span<byte> HiRes => _cpu.Memory.AsSpan(HiResPage1, HiResSize);

    /// <summary>Instructions run so far, for tests.</summary>
    public long Steps => _cpu.Steps;

    /// <summary>The Apple II's clock cycles the drawing has taken so far, roughly, the ROM routines included.</summary>
    public long Cycles => _cpu.Cycles;

    /// <summary>Loads picture data where the game loads it and draws it, from <see cref="DrawCleared"/> or <see cref="DrawOver"/>.</summary>
    public void Draw(ReadOnlySpan<byte> picture, ushort address, ushort entry)
    {
        Start(picture, address, entry);
        while (!Continue(1_000_000))
        {
        }
    }

    /// <summary>Loads picture data and starts drawing it, for <see cref="Continue"/> to carry on.</summary>
    public void Start(ReadOnlySpan<byte> picture, ushort address, ushort entry)
    {
        picture.CopyTo(_cpu.Memory.AsSpan(address));
        _cpu.Memory[PicturePointer] = (byte)address;
        _cpu.Memory[PicturePointer + 1] = (byte)(address >> 8);
        _cpu.Start(entry);
    }

    /// <summary>Draws for about <paramref name="cycles"/> of the Apple II's clock cycles; true once the picture is finished.</summary>
    public bool Continue(long cycles) => _cpu.Run(_cpu.Cycles + cycles);

    /// <summary>HCOLOR=, from the colour number in X.</summary>
    private static void HColor(Cpu6502 c)
    {
        c.Memory[HgrColor] = ColorTable[c.X & 7];
        c.Cycles += HColorCycles;
    }

    /// <summary>Applesoft's COLOR.SHIFT: the colours whose two top bits differ are inverted in odd bytes.</summary>
    private static void ColorShift(Cpu6502 c)
    {
        byte shifted = (byte)(c.Memory[Hcolor1] << 1);
        if (shifted is >= 0x40 and < 0xC0)
        {
            c.Memory[Hcolor1] ^= 0x7F;
        }
    }

    /// <summary>HPOSN: the current point, its byte, bit mask and the colour for that byte.</summary>
    private static void HPosn(Cpu6502 c, int x, int y)
    {
        var m = c.Memory;
        m[HgrX] = (byte)x;
        m[HgrX + 1] = (byte)(x >> 8);
        m[HgrY] = (byte)y;
        int baseAddress = m[Hpag] << 8 | (y & 0x07) << 10 | (y & 0x38) << 4 | (y >> 6) * 40;
        m[Gbasl] = (byte)baseAddress;
        m[Gbasl + 1] = (byte)(baseAddress >> 8);
        m[Hndx] = (byte)(x / 7);
        m[Hmask] = MaskTable[x % 7];
        m[Hcolor1] = m[HgrColor];
        c.Cycles += HPosnCycles;
        if ((x / 7 & 1) != 0)
        {
            ColorShift(c);
        }
    }

    private static void Plot(Cpu6502 c)
    {
        var m = c.Memory;
        int address = (m[Gbasl] | m[Gbasl + 1] << 8) + m[Hndx];
        m[address] ^= (byte)((m[Hcolor1] ^ m[address]) & m[Hmask]);
    }

    /// <summary>HGLIN: a four-connected line from the current point to (A + 256 X, Y), which becomes the current point.</summary>
    private static void HGLine(Cpu6502 c)
    {
        int x2 = c.A | c.X << 8;
        int y2 = c.Y;
        int x = c.Memory[HgrX] | c.Memory[HgrX + 1] << 8;
        int y = c.Memory[HgrY];

        int dx = x2 - x;
        int xStep = 1;
        if (dx < 0)
        {
            dx = -dx;
            xStep = -1;
        }

        int dy = y2 - y;
        int yStep = -1;
        if (dy > 0)
        {
            dy = -dy;
            yStep = 1;
        }

        int steps = dx - dy + 1;
        int err = dx + dy;
        while (true)
        {
            HPosn(c, x, y);
            Plot(c);
            c.Cycles += LineStepCycles - HPosnCycles;
            if (--steps == 0)
            {
                break;
            }

            if (err < 0)
            {
                y += yStep;
                err += dx;
            }
            else
            {
                x += xStep;
                err += dy;
            }
        }

        HPosn(c, x2, y2);
    }

    /// <summary>BKGND: fills the page with the colour byte in A, shifted in every odd byte.</summary>
    private static void Background(Cpu6502 c)
    {
        var m = c.Memory;
        m[Hcolor1] = c.A;
        int page = m[Hpag] << 8;
        for (int i = 0; i < HiResSize; i++)
        {
            m[page + i] = m[Hcolor1];
            ColorShift(c);
        }

        c.Cycles += HiResSize * BackgroundByteCycles;
    }
}
