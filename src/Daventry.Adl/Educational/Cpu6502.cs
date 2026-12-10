namespace Daventry.Adl.Educational;

/// <summary>
/// A 6502 with the documented instructions and binary arithmetic: enough to run the machine code
/// that Sierra's 1983 Apple II educational games load from their disks, such as the Graphics
/// Magician's picture drawer. A subroutine call to an address in <see cref="Hooks"/> runs the hook
/// instead, which is how the Applesoft ROM routines that code calls are supplied.
/// </summary>
internal sealed class Cpu6502
{
    // opcode, mnemonic, addressing mode
    private const string Table =
        "00 BRK imp|01 ORA izx|05 ORA zp|06 ASL zp|08 PHP imp|09 ORA imm|0A ASL acc|0D ORA abs|" +
        "0E ASL abs|10 BPL rel|11 ORA izy|15 ORA zpx|16 ASL zpx|18 CLC imp|19 ORA aby|1D ORA abx|" +
        "1E ASL abx|20 JSR abs|21 AND izx|24 BIT zp|25 AND zp|26 ROL zp|28 PLP imp|29 AND imm|" +
        "2A ROL acc|2C BIT abs|2D AND abs|2E ROL abs|30 BMI rel|31 AND izy|35 AND zpx|36 ROL zpx|" +
        "38 SEC imp|39 AND aby|3D AND abx|3E ROL abx|40 RTI imp|41 EOR izx|45 EOR zp|46 LSR zp|" +
        "48 PHA imp|49 EOR imm|4A LSR acc|4C JMP abs|4D EOR abs|4E LSR abs|50 BVC rel|51 EOR izy|" +
        "55 EOR zpx|56 LSR zpx|58 CLI imp|59 EOR aby|5D EOR abx|5E LSR abx|60 RTS imp|61 ADC izx|" +
        "65 ADC zp|66 ROR zp|68 PLA imp|69 ADC imm|6A ROR acc|6C JMP ind|6D ADC abs|6E ROR abs|" +
        "70 BVS rel|71 ADC izy|75 ADC zpx|76 ROR zpx|78 SEI imp|79 ADC aby|7D ADC abx|7E ROR abx|" +
        "81 STA izx|84 STY zp|85 STA zp|86 STX zp|88 DEY imp|8A TXA imp|8C STY abs|8D STA abs|" +
        "8E STX abs|90 BCC rel|91 STA izy|94 STY zpx|95 STA zpx|96 STX zpy|98 TYA imp|99 STA aby|" +
        "9A TXS imp|9D STA abx|A0 LDY imm|A1 LDA izx|A2 LDX imm|A4 LDY zp|A5 LDA zp|A6 LDX zp|" +
        "A8 TAY imp|A9 LDA imm|AA TAX imp|AC LDY abs|AD LDA abs|AE LDX abs|B0 BCS rel|B1 LDA izy|" +
        "B4 LDY zpx|B5 LDA zpx|B6 LDX zpy|B8 CLV imp|B9 LDA aby|BA TSX imp|BC LDY abx|BD LDA abx|" +
        "BE LDX aby|C0 CPY imm|C1 CMP izx|C4 CPY zp|C5 CMP zp|C6 DEC zp|C8 INY imp|C9 CMP imm|" +
        "CA DEX imp|CC CPY abs|CD CMP abs|CE DEC abs|D0 BNE rel|D1 CMP izy|D5 CMP zpx|D6 DEC zpx|" +
        "D8 CLD imp|D9 CMP aby|DD CMP abx|DE DEC abx|E0 CPX imm|E1 SBC izx|E4 CPX zp|E5 SBC zp|" +
        "E6 INC zp|E8 INX imp|E9 SBC imm|EA NOP imp|EC CPX abs|ED SBC abs|EE INC abs|F0 BEQ rel|" +
        "F1 SBC izy|F5 SBC zpx|F6 INC zpx|F8 SED imp|F9 SBC aby|FD SBC abx|FE INC abx";

    private const ushort StopAddress = 0xFFFF;

    private static readonly (Op Op, Mode Mode)?[] Opcodes = BuildOpcodes();
    private static readonly byte[] BaseCycles = BuildCycles();

    private enum Op
    {
        ADC,
        AND,
        ASL,
        BCC,
        BCS,
        BEQ,
        BIT,
        BMI,
        BNE,
        BPL,
        BRK,
        BVC,
        BVS,
        CLC,
        CLD,
        CLI,
        CLV,
        CMP,
        CPX,
        CPY,
        DEC,
        DEX,
        DEY,
        EOR,
        INC,
        INX,
        INY,
        JMP,
        JSR,
        LDA,
        LDX,
        LDY,
        LSR,
        NOP,
        ORA,
        PHA,
        PHP,
        PLA,
        PLP,
        ROL,
        ROR,
        RTI,
        RTS,
        SBC,
        SEC,
        SED,
        SEI,
        STA,
        STX,
        STY,
        TAX,
        TAY,
        TSX,
        TXA,
        TXS,
        TYA,
    }

    private enum Mode
    {
        Imp,
        Acc,
        Imm,
        Zp,
        Zpx,
        Zpy,
        Abs,
        Abx,
        Aby,
        Ind,
        Izx,
        Izy,
        Rel,
    }

    private bool _c, _z, _i, _d, _v, _n;

    /// <summary>The 64 KB address space; there is no I/O.</summary>
    public byte[] Memory { get; } = new byte[0x10000];

    public byte A { get; set; }

    public byte X { get; set; }

    public byte Y { get; set; }

    public byte S { get; set; } = 0xFF;

    public ushort PC { get; set; }

    /// <summary>Instructions run since the CPU was made.</summary>
    public long Steps { get; private set; }

    /// <summary>Subroutines supplied in code, by address: a JSR to one runs it and goes on with the next instruction.</summary>
    public Dictionary<ushort, Action<Cpu6502>> Hooks { get; } = [];

    /// <summary>Clock cycles run, roughly: each instruction's documented count, without page crossings.</summary>
    public long Cycles { get; set; }

    /// <summary>True while a subroutine started with <see cref="Start"/> has not returned.</summary>
    public bool Running => PC != StopAddress;

    /// <summary>Calls a subroutine and runs until it returns; throws past <paramref name="limit"/> instructions.</summary>
    public void Call(ushort address, long limit = 50_000_000)
    {
        Start(address);
        long end = Steps + limit;
        while (Running)
        {
            if (Steps >= end)
            {
                throw new InvalidOperationException($"The 6502 code at ${address:X4} did not return within {limit} instructions.");
            }

            Step();
        }
    }

    /// <summary>Starts a subroutine call, for <see cref="Run"/> to carry out.</summary>
    public void Start(ushort address)
    {
        // a return address of $FFFF ends the run: RTS adds one to what was pushed
        Push((StopAddress - 1) >> 8);
        Push((StopAddress - 1) & 0xFF);
        PC = address;
    }

    /// <summary>Runs the started subroutine until it returns or <see cref="Cycles"/> reaches <paramref name="untilCycles"/>; true once it has returned.</summary>
    public bool Run(long untilCycles)
    {
        while (Running && Cycles < untilCycles)
        {
            Step();
        }

        return !Running;
    }

    private void Step()
    {
        ushort at = PC;
        byte opcode = Fetch();
        var (op, mode) = Opcodes[opcode] ?? throw new InvalidOperationException($"Undocumented 6502 opcode ${opcode:X2} at ${at:X4}.");
        Steps++;
        Cycles += BaseCycles[opcode];

        switch (op)
        {
            case Op.LDA: A = Nz(Read(mode)); break;
            case Op.LDX: X = Nz(Read(mode)); break;
            case Op.LDY: Y = Nz(Read(mode)); break;
            case Op.STA: Memory[Address(mode)] = A; break;
            case Op.STX: Memory[Address(mode)] = X; break;
            case Op.STY: Memory[Address(mode)] = Y; break;
            case Op.ADC: Add(Read(mode)); break;
            case Op.SBC: Add((byte)~Read(mode)); break;
            case Op.AND: A = Nz((byte)(A & Read(mode))); break;
            case Op.ORA: A = Nz((byte)(A | Read(mode))); break;
            case Op.EOR: A = Nz((byte)(A ^ Read(mode))); break;
            case Op.CMP: Compare(A, Read(mode)); break;
            case Op.CPX: Compare(X, Read(mode)); break;
            case Op.CPY: Compare(Y, Read(mode)); break;
            case Op.BIT:
                byte bits = Read(mode);
                _z = (A & bits) == 0;
                _n = (bits & 0x80) != 0;
                _v = (bits & 0x40) != 0;
                break;
            case Op.ASL: Modify(mode, v => { _c = (v & 0x80) != 0; return (byte)(v << 1); }); break;
            case Op.LSR: Modify(mode, v => { _c = (v & 1) != 0; return (byte)(v >> 1); }); break;
            case Op.ROL: Modify(mode, v => { int c = _c ? 1 : 0; _c = (v & 0x80) != 0; return (byte)((v << 1) | c); }); break;
            case Op.ROR: Modify(mode, v => { int c = _c ? 0x80 : 0; _c = (v & 1) != 0; return (byte)((v >> 1) | c); }); break;
            case Op.INC: Modify(mode, v => (byte)(v + 1)); break;
            case Op.DEC: Modify(mode, v => (byte)(v - 1)); break;
            case Op.INX: X = Nz((byte)(X + 1)); break;
            case Op.INY: Y = Nz((byte)(Y + 1)); break;
            case Op.DEX: X = Nz((byte)(X - 1)); break;
            case Op.DEY: Y = Nz((byte)(Y - 1)); break;
            case Op.TAX: X = Nz(A); break;
            case Op.TAY: Y = Nz(A); break;
            case Op.TXA: A = Nz(X); break;
            case Op.TYA: A = Nz(Y); break;
            case Op.TSX: X = Nz(S); break;
            case Op.TXS: S = X; break;
            case Op.PHA: Push(A); break;
            case Op.PLA: A = Nz(Pull()); break;
            case Op.PHP: Push(Status); break;
            case Op.PLP: Status = Pull(); break;
            case Op.CLC: _c = false; break;
            case Op.SEC: _c = true; break;
            case Op.CLD: _d = false; break;
            case Op.SED: _d = true; break;
            case Op.CLI: _i = false; break;
            case Op.SEI: _i = true; break;
            case Op.CLV: _v = false; break;
            case Op.NOP: break;
            case Op.BPL: Branch(!_n); break;
            case Op.BMI: Branch(_n); break;
            case Op.BVC: Branch(!_v); break;
            case Op.BVS: Branch(_v); break;
            case Op.BCC: Branch(!_c); break;
            case Op.BCS: Branch(_c); break;
            case Op.BNE: Branch(!_z); break;
            case Op.BEQ: Branch(_z); break;
            case Op.JMP:
                ushort target = FetchWord();
                if (mode == Mode.Ind)
                {
                    // the indirect jump's pointer does not carry into its high byte
                    target = (ushort)(Memory[target] | Memory[(target & 0xFF00) | ((target + 1) & 0xFF)] << 8);
                }

                PC = target;
                break;
            case Op.JSR:
                ushort sub = FetchWord();
                if (Hooks.TryGetValue(sub, out var hook))
                {
                    hook(this);
                    break;
                }

                ushort ret = (ushort)(PC - 1);
                Push((byte)(ret >> 8));
                Push((byte)ret);
                PC = sub;
                break;
            case Op.RTS:
                byte lo = Pull();
                PC = (ushort)(((Pull() << 8) | lo) + 1);
                break;
            default:
                throw new InvalidOperationException($"6502 {op} at ${at:X4} is not supported.");
        }
    }

    private byte Status
    {
        get => (byte)((_n ? 0x80 : 0) | (_v ? 0x40 : 0) | 0x30 | (_d ? 8 : 0) | (_i ? 4 : 0) | (_z ? 2 : 0) | (_c ? 1 : 0));
        set
        {
            _n = (value & 0x80) != 0;
            _v = (value & 0x40) != 0;
            _d = (value & 8) != 0;
            _i = (value & 4) != 0;
            _z = (value & 2) != 0;
            _c = (value & 1) != 0;
        }
    }

    private byte Fetch() => Memory[PC++];

    private ushort FetchWord()
    {
        byte lo = Fetch();
        return (ushort)(lo | Fetch() << 8);
    }

    private ushort ZeroPageWord(int zp) => (ushort)(Memory[zp & 0xFF] | Memory[(zp + 1) & 0xFF] << 8);

    private ushort Address(Mode mode) => mode switch
    {
        Mode.Zp => Fetch(),
        Mode.Zpx => (byte)(Fetch() + X),
        Mode.Zpy => (byte)(Fetch() + Y),
        Mode.Abs => FetchWord(),
        Mode.Abx => (ushort)(FetchWord() + X),
        Mode.Aby => (ushort)(FetchWord() + Y),
        Mode.Izx => ZeroPageWord((byte)(Fetch() + X)),
        Mode.Izy => (ushort)(ZeroPageWord(Fetch()) + Y),
        Mode.Imm => PC++,
        _ => throw new InvalidOperationException($"No address for mode {mode}."),
    };

    private byte Read(Mode mode) => Memory[Address(mode)];

    private void Modify(Mode mode, Func<byte, byte> f)
    {
        if (mode == Mode.Acc)
        {
            A = Nz(f(A));
            return;
        }

        ushort address = Address(mode);
        Memory[address] = Nz(f(Memory[address]));
    }

    private byte Nz(byte v)
    {
        _z = v == 0;
        _n = (v & 0x80) != 0;
        return v;
    }

    private void Add(byte v)
    {
        if (_d)
        {
            throw new InvalidOperationException("6502 decimal mode is not supported.");
        }

        int r = A + v + (_c ? 1 : 0);
        _v = ((A ^ r) & (v ^ r) & 0x80) != 0;
        _c = r > 0xFF;
        A = Nz((byte)r);
    }

    private void Compare(byte register, byte v)
    {
        _c = register >= v;
        Nz((byte)(register - v));
    }

    private void Branch(bool taken)
    {
        sbyte offset = (sbyte)Fetch();
        if (taken)
        {
            Cycles++;
            PC = (ushort)(PC + offset);
        }
    }

    private void Push(int v)
    {
        Memory[0x100 + S] = (byte)v;
        S--;
    }

    private byte Pull()
    {
        S++;
        return Memory[0x100 + S];
    }

    private static byte[] BuildCycles()
    {
        var cycles = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            if (Opcodes[i] is not var (op, mode))
            {
                continue;
            }

            bool store = op is Op.STA or Op.STX or Op.STY;
            bool modify = op is Op.ASL or Op.LSR or Op.ROL or Op.ROR or Op.INC or Op.DEC;
            cycles[i] = (op, mode) switch
            {
                (Op.JSR or Op.RTS or Op.RTI, _) => 6,
                (Op.BRK, _) => 7,
                (Op.JMP, Mode.Abs) => 3,
                (Op.JMP, _) => 5,
                (Op.PHA or Op.PHP, _) => 3,
                (Op.PLA or Op.PLP, _) => 4,
                (_, Mode.Imp or Mode.Acc or Mode.Imm or Mode.Rel) => 2,
                (_, Mode.Zp) => (byte)(modify ? 5 : 3),
                (_, Mode.Zpx or Mode.Zpy) => (byte)(modify ? 6 : 4),
                (_, Mode.Abs) => (byte)(modify ? 6 : 4),
                (_, Mode.Abx or Mode.Aby) => (byte)(modify ? 7 : store ? 5 : 4),
                (_, Mode.Izx) => 6,
                (_, Mode.Izy) => (byte)(store ? 6 : 5),
                _ => 2,
            };
        }

        return cycles;
    }

    private static (Op, Mode)?[] BuildOpcodes()
    {
        var opcodes = new (Op, Mode)?[256];
        foreach (var entry in Table.Split('|'))
        {
            var parts = entry.Split(' ');
            opcodes[Convert.ToInt32(parts[0], 16)] = (Enum.Parse<Op>(parts[1]), Enum.Parse<Mode>(parts[2], ignoreCase: true));
        }

        return opcodes;
    }
}
