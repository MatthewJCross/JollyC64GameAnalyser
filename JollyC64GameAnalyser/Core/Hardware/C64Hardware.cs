namespace JollyC64GameAnalyser.Core.Hardware
{
    // Instruction-level approximation; no cartridge; CIA keyboard switches and joystick pins are modelled as active-low.
    public sealed class C64Hardware(byte[] ram, byte[] basic, byte[] kernal, byte[] character)
    {
        public byte Ddr = 0x2f;
        public byte Port = 0x37;

        public byte[] Vic { get; } = new byte[64];
        public byte[] Sid { get; } = new byte[32];
        public byte[] Colour { get; } = new byte[1024];

        public ulong KeyboardMatrix { get; set; }
        public byte Joystick1 { get; set; }
        public byte Joystick2 { get; set; }

        public Cia Cia1 { get; } = new();
        public Cia Cia2 { get; } = new();

        public int Raster { get;
             private set; }

        public Action<int>? ScanlineCompleted { get; set; }
        public Action<int>? DisplayFetch { get; set; }
        public Action<int>? CyclesElapsed { get; set; }
        private int _cycle;
        public object CaptureNativeState() => new { Ddr, Port, Raster, Cycle = _cycle, TotalCycles, Vic = (byte[])Vic.Clone(), Sid = (byte[])Sid.Clone(), Colour = (byte[])Colour.Clone(), Cia1 = Cia1.CaptureNativeState(), Cia2 = Cia2.CaptureNativeState(), KeyboardMatrix, Joystick1, Joystick2 };
        public void RestoreNativeState(System.Text.Json.JsonElement state)
        {
            Ddr = state.GetProperty("Ddr").GetByte(); Port = state.GetProperty("Port").GetByte();
            Raster = state.GetProperty("Raster").GetInt32(); _cycle = state.GetProperty("Cycle").GetInt32();
            TotalCycles = state.GetProperty("TotalCycles").GetInt64();
            state.GetProperty("Vic").GetBytesFromBase64().CopyTo(Vic, 0);
            state.GetProperty("Sid").GetBytesFromBase64().CopyTo(Sid, 0);
            state.GetProperty("Colour").GetBytesFromBase64().CopyTo(Colour, 0);
            KeyboardMatrix = state.GetProperty("KeyboardMatrix").GetUInt64();
            Joystick1 = state.GetProperty("Joystick1").GetByte(); Joystick2 = state.GetProperty("Joystick2").GetByte();
            Cia1.RestoreNativeState(state.GetProperty("Cia1")); Cia2.RestoreNativeState(state.GetProperty("Cia2"));
        }
        public long TotalCycles { get; private set; }
        public global::JollyC64GameAnalyser.Core.Export.SidCapture? Capture { get; private set; }
        private long captureStart;
        public void StartCapture()
        {
            Capture = new global::JollyC64GameAnalyser.Core.Export.SidCapture(Sid);
            captureStart = TotalCycles;
        }
        public global::JollyC64GameAnalyser.Core.Export.SidCapture StopCapture()
        {
            var result = Capture ?? throw new InvalidOperationException("No active capture.");
            result.Duration = TotalCycles - captureStart;
            Capture = null;
            return result;
        }

        private int Pins => (Port & Ddr) | (~Ddr & 255);
        private bool Io => (Pins & 3) != 0 && (Pins & 4) != 0;

        public bool Irq => (Vic[25] & Vic[26] & 15) != 0 || Cia1.Irq;
        public bool Nmi => Cia2.Irq;

        public string Bank(ushort address, bool write = false)
        {
            if (address < 2)
                return "PORT";

            if (address >= 0xD000 && address < 0xE000 && Io)
            {
                if (address < 0xD400)
                    return "VIC";

                if (address < 0xD800)
                    return "SID";

                if (address < 0xDC00)
                    return "COLOUR";

                if (address < 0xDD00)
                    return "CIA1";

                if (address < 0xDE00)
                    return "CIA2";

                return "IO";
            }

            if (!write)
            {
                if (address >= 0xA000 && address < 0xC000 &&
                    (Pins & 3) == 3)
                    return "BASIC";

                if (address >= 0xE000 && (Pins & 2) != 0)
                    return "KERNAL";

                if (address >= 0xD000 && address < 0xE000 &&
                    (Pins & 3) != 0)
                    return "CHAR";
            }

            return "RAM";
        }

        public byte Read(ushort address, bool peek = false)
        {
            if (address == 0)
                return Ddr;

            if (address == 1)
                return (byte)Pins;

            if (address >= 0xA000 && address < 0xC000 &&
                (Pins & 3) == 3)
                return basic[address - 0xA000];

            if (address >= 0xE000 && (Pins & 2) != 0)
                return kernal[address - 0xE000];

            if (address >= 0xD000 && address < 0xE000 &&
                (Pins & 3) != 0)
            {
                if (!Io)
                    return character[address - 0xD000];

                if (address < 0xD400)
                {
                    int register = address & 63;

                    return register switch
                    {
                        17 => (byte)((Vic[17] & 127) |
                                     ((Raster >> 1) & 128)),

                        18 => (byte)Raster,

                        25 => (byte)(Vic[25] |
                                     ((Vic[25] & Vic[26] & 15) != 0
                                         ? 128
                                         : 0)),

                        30 or 31 => ReadCollision(register, peek),
                        _ => Vic[register]
                    };
                }

                if (address < 0xD800)
                    return Sid[address & 31];

                if (address < 0xDC00)
                    return Colour[address & 1023];

                if (address < 0xDD00)
                {
                    int register = address & 15;
                    byte value = Cia1.Read(register, peek);
                    if (register == 0 || register == 1)
                    {
                        int a = (Cia1.Read(0, true) | ~Cia1.Read(2, true)) & ~Joystick2 & 255;
                        int b = (Cia1.Read(1, true) | ~Cia1.Read(3, true)) & ~Joystick1 & 255;
                        // Propagate low levels through closed keyboard switches in either direction.
                        for (int pass = 0; pass < 16; pass++)
                        {
                            int previousA = a;
                            int previousB = b;
                            for (int row = 0; row < 8; row++)
                            for (int column = 0; column < 8; column++)
                            {
                                if ((KeyboardMatrix & (1UL << (row * 8 + column))) == 0)
                                    continue;
                                if ((a & (1 << row)) == 0)
                                    b &= ~(1 << column);
                                if ((b & (1 << column)) == 0)
                                    a &= ~(1 << row);
                            }
                            if (a == previousA && b == previousB)
                                break;
                        }
                        return (byte)(register == 0 ? a : b);
                    }
                    return value;
                }

                if (address < 0xDE00)
                    return Cia2.Read(address & 15, peek);

                return 255;
            }

            return ram[address];
        }

        public long SpriteCollisionEvents { get; private set; }
        public long BackgroundCollisionEvents { get; private set; }

        public void LatchCollision(int register, byte mask)
        {
            if (register is not (30 or 31)) throw new ArgumentOutOfRangeException(nameof(register));
            if (mask == 0) return;
            if (Vic[register] == 0)
            {
                Vic[25] |= (byte)(register == 30 ? 4 : 2);
                if (register == 30) SpriteCollisionEvents++;
                else BackgroundCollisionEvents++;
            }
            Vic[register] |= mask;
        }

        private byte ReadCollision(int register, bool peek)
        {
            byte value = Vic[register];
            if (!peek) Vic[register] = 0;
            return value;
        }

        public void Write(ushort address, byte value)
        {
            if (address == 0)
            {
                Ddr = value;
                return;
            }

            if (address == 1)
            {
                Port = value;
                return;
            }

            if (address >= 0xD000 && address < 0xE000 && Io)
            {
                if (address < 0xD400)
                {
                    int register = address & 63;

                    if (register == 25)
                        Vic[register] &= (byte)~(value & 15);
                    else if (register != 30 && register != 31)
                        Vic[register] = value;
                }
                else if (address < 0xD800)
                {
                    Sid[address & 31] = value;
                    if (Capture is not null && (address & 31) < 25) Capture.Writes.Add(new(TotalCycles - captureStart, address & 31, value));
                }
                else if (address < 0xDC00)
                {
                    Colour[address & 1023] = (byte)(value & 15);
                }
                else if (address < 0xDD00)
                {
                    Cia1.Write(address & 15, value);
                }
                else if (address < 0xDE00)
                {
                    Cia2.Write(address & 15, value);
                }

                return;
            }

            ram[address] = value;
        }

        public void Tick(int cycles)
        {
            if (cycles <= 0)
                return;

            CyclesElapsed?.Invoke(cycles);
            TotalCycles += cycles;
            Cia1.Tick(cycles);
            Cia2.Tick(cycles);

            while (cycles > 0)
            {
                int boundary = DisplayFetch != null && _cycle < 14 ? 14 : 63;
                int elapsed = Math.Min(cycles, boundary - _cycle);
                _cycle += elapsed;
                cycles -= elapsed;
                if (_cycle == 14 && boundary == 14)
                    DisplayFetch?.Invoke(Raster);
                if (_cycle != 63)
                    continue;
                _cycle = 0;
                ScanlineCompleted?.Invoke(Raster);
                Raster = (Raster + 1) % 312;
                int rasterCompare = Vic[18] | ((Vic[17] & 128) << 1);
                if (Raster == rasterCompare)
                    Vic[25] |= 1;
            }
        }

        public sealed class Cia
        {
            private readonly byte[] _regs = new byte[16];

            private readonly int[] _latch = { 65535, 65535 };
            private readonly int[] _timer = { 65535, 65535 };

            private int _flags;
            private int _mask;

            public bool CntHigh { get; set; } = true;
            public object CaptureNativeState() => new { Registers = (byte[])_regs.Clone(), Latches = (int[])_latch.Clone(), Timers = (int[])_timer.Clone(), Flags = _flags, Mask = _mask, CntHigh };

            public void RestoreNativeState(System.Text.Json.JsonElement state)
            {
                state.GetProperty("Registers").GetBytesFromBase64().CopyTo(_regs, 0);
                int i = 0; foreach (var value in state.GetProperty("Latches").EnumerateArray()) _latch[i++] = value.GetInt32();
                i = 0; foreach (var value in state.GetProperty("Timers").EnumerateArray()) _timer[i++] = value.GetInt32();
                _flags = state.GetProperty("Flags").GetInt32(); _mask = state.GetProperty("Mask").GetInt32();
                CntHigh = state.GetProperty("CntHigh").GetBoolean();
            }

            public bool Irq => (_flags & _mask) != 0;
            public string DiagnosticState => $"TA={_timer[0]:X4},TB={_timer[1]:X4},LA={_latch[0]:X4},LB={_latch[1]:X4},CRA={_regs[14]:X2},CRB={_regs[15]:X2},ICR={_flags:X2},mask={_mask:X2},IRQ={Irq}";

            public byte Read(int register, bool peek)
            {
                if (register == 13)
                {
                    byte value = (byte)(_flags | (Irq ? 128 : 0));

                    if (!peek)
                        _flags = 0;

                    return value;
                }

                if (register >= 4 && register <= 7)
                {
                    int index = (register - 4) / 2;
                    int shift = (register & 1) * 8;

                    return (byte)(_timer[index] >> shift);
                }

                return _regs[register];
            }

            public void Write(int register, byte value)
            {
                if (register == 13)
                {
                    if ((value & 128) != 0)
                        _mask |= value & 31;
                    else
                        _mask &= ~value;

                    return;
                }

                _regs[register] = value;

                if (register >= 4 && register <= 7)
                {
                    int index = (register - 4) / 2;

                    _latch[index] =
                        (_latch[index] &
                         (register % 2 == 0 ? 0xFF00 : 255)) |
                        (value << ((register & 1) * 8));

                    if ((register & 1) != 0 &&
                        (_regs[14 + index] & 1) == 0)
                    {
                        _timer[index] = _latch[index];
                    }
                }

                if (register >= 14 && (value & 16) != 0)
                {
                    _timer[register - 14] = _latch[register - 14];
                    _regs[register] &= 239;
                }
            }

            public void Tick(int cycles)
            {
                int underflows = 0;

                for (int i = 0; i < 2; i++)
                {
                    int mode =
                        (_regs[14 + i] >> 5) & (i == 0 ? 1 : 3);

                    if ((_regs[14 + i] & 1) == 0)
                        continue;

                    int ticks = mode == 0
                        ? cycles
                        : i == 1 && (mode == 2 || (mode == 3 && CntHigh))
                            ? underflows
                            : 0;

                    _timer[i] -= ticks;

                    while (_timer[i] < 0)
                    {
                        _flags |= 1 << i;

                        if (i == 0)
                            underflows++;

                        _timer[i] += _latch[i] + 1;

                        if ((_regs[14 + i] & 8) != 0)
                        {
                            _regs[14 + i] &= 254;
                            _timer[i] = _latch[i];
                            break;
                        }
                    }
                }
            }
        }
    }
}
