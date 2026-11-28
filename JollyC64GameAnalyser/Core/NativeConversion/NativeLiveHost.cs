using System.IO;
using System.Text;

namespace JollyC64GameAnalyser.Core.NativeConversion;

internal static class NativeLiveHost
{
    public static void Write(Action<string,string> add, string name, bool graphics, bool audio)
    {
        using var stream = typeof(NativeLiveHost).Assembly.GetManifestResourceStream("Runtime.C64Hardware.cs") ?? throw new InvalidOperationException("Missing hardware source.");
        using var reader = new StreamReader(stream);
        string hardware = reader.ReadToEnd().Replace("namespace JollyC64GameAnalyser.Core.Hardware", "namespace " + name);
        int start = hardware.IndexOf("        public global::JollyC64GameAnalyser.Core.Export.SidCapture? Capture", StringComparison.Ordinal);
        int end = hardware.IndexOf("        private int Pins", start, StringComparison.Ordinal);
        hardware = hardware.Remove(start, end - start);
        hardware = string.Join("\n", hardware.Split('\n').Where(line => !line.Contains("Capture.Writes.Add", StringComparison.Ordinal)));
        add(name + "/Game/C64Hardware.cs", hardware);
        var cases = new StringBuilder();
        var audioSync = new StringBuilder();
        var audioWrites = new StringBuilder();
        for (int address = 0xD000; address <= 0xD418; address++)
        {
            string? command = address < 0xD040 ? NativeVic.Write(address, "VALUE") : address >= 0xD400 ? NativeSid.Write(address, "VALUE") : null;
            if (command == null) continue;
            int startName = command.IndexOf('.') + 1, endName = command.IndexOf('(');
            string method = command[startName..endName];
            string parameters = command[(endName + 1)..command.IndexOf(')')];
            string condition = parameters == "VALUE" ? "" : " && Arg(0) == " + parameters.Split(',')[0];
            cases.AppendLine($"if (targetMethod?.Name == \"{method}\"{condition}) {{ Write({address}, Arg({(parameters == "VALUE" ? 0 : 1)})); return null; }}");
            if (audio && address >= 0xD400) { audioSync.AppendLine(command.Replace("audio.", "_audio!.").Replace("VALUE", $"_hw.Sid[{address - 0xD400}]")); audioWrites.AppendLine($"case {address - 0xD400}: {command.Replace("audio.", "_audio!.").Replace("VALUE", "value")} break;"); }
        }
        add(name + "/Game/LiveHardwareProxy.cs", "using System.Reflection;\nnamespace " + name + ";\n" + Proxy.Replace("/*REGISTER_CASES*/", cases.ToString()));
        add(name + "/Game/LiveContinuation.cs", Live.Replace("/*NS*/", name).Replace("/*AUDIO*/", audio ? "NativeAudioAdapter" : "object").Replace("/*GRAPHICS_ARG*/", graphics ? "_g!, " : "").Replace("/*AUDIO_ARG*/", audio ? "_s!, " : "").Replace("/*GRAPHICS_FIELD*/", graphics ? "private INativeGraphics? _g;" : "").Replace("/*AUDIO_FIELD*/", audio ? "private INativeAudio? _s;" : "").Replace("/*GRAPHICS_INIT*/", graphics ? "_g = Create<INativeGraphics>();" : "").Replace("/*AUDIO_INIT*/", audio ? "_s = Create<INativeAudio>();" : "").Replace("/*AUDIO_SYNC*/", audioSync.ToString()).Replace("/*AUDIO_WRITES*/", audioWrites.ToString()));
    }
    private const string Proxy = """
public class LiveHardwareProxy : DispatchProxy
{
    public Action<int, byte>? SidWritten { get; set; }
    public byte Status { get; set; }
    public C64Hardware? Hardware { get; set; }
    public bool Returned { get; private set; }
    public byte[] Ram { get; set; } = [];
    public byte SP { get; set; }
    public int ReturnPC { get; private set; }
    private void Push(byte value) { Ram[0x100 | SP] = value; SP = unchecked((byte)(SP - 1)); }
    private byte Pop() { SP = unchecked((byte)(SP + 1)); return Ram[0x100 | SP]; }
    private bool disabled = true;
    public bool Continuous { get; set; }
    public bool InterruptDisabled { get => disabled; set => disabled = value; }
    public void PushPhysical(byte value) => Push(value);
    private int pendingCycles;
    private int instructionAddress;
    
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var hw = Hardware ?? throw new InvalidOperationException("Missing hardware snapshot.");
        int Arg(int i) => Convert.ToInt32(args![i]);
        byte Read(int address) { if (hw.Bank((ushort)address) is not ("VIC" or "CIA1" or "CIA2")) throw new NotSupportedException("I/O mapping differs."); return hw.Read((ushort)address); }
        void Write(int address, int value) { if (hw.Bank((ushort)address, true) is not ("VIC" or "SID" or "CIA1" or "CIA2")) throw new NotSupportedException("I/O mapping differs."); hw.Write((ushort)address, (byte)value); if (address >= 0xD400 && address <= 0xD418) SidWritten?.Invoke(address - 0xD400, (byte)value); }
        int Cia(int chip) => chip == 0 ? 0xDC00 : 0xDD00;
        switch (targetMethod?.Name)
        {
            case "ReadMapped":
            case "WriteMapped":
                int mapped = Arg(1);
                bool storing = targetMethod.Name == "WriteMapped";
                if (mapped < 2 || mapped > 65535 || mapped is >= 0x100 and < 0x200 || hw.Bank((ushort)mapped, storing) is not ("RAM" or "COLOUR"))
                    throw new NotSupportedException($"Unsupported mapped access at ${instructionAddress:X4}: ${mapped:X4}.");
                if (storing) { hw.Write((ushort)mapped, (byte)Arg(2)); return null; }
                return hw.Read((ushort)mapped);
            case "ResolveRamAddress":
                int effective = Arg(0);
                bool write = (bool)args![1]!;
                if (effective < 0 || effective > 65535) throw new NotSupportedException($"Invalid effective address {effective} at ${instructionAddress:X4}.");
                string bank = hw.Bank((ushort)effective, write);
                if (bank != "RAM" || effective < 2 || effective is >= 0x100 and < 0x200)
                    throw new NotSupportedException($"Dynamic {(write ? "write" : "read")} at ${instructionAddress:X4}: effective ${effective:X4}, bank {bank}, port ${hw.Port:X2}, DDR ${hw.Ddr:X2}.");
                return effective;
            case "IndexedPenalty":
                // The analysis CPU FetchAddress does not charge indexed read penalties.
                return 0;
            case "ReadStackPointer": return SP;
            case "SetStackPointer": SP = (byte)Arg(0); return null;
            case "ReadVicCollision": return Read(0xD000 + Arg(0));
            case "PushStack": Push((byte)Arg(0)); return null;
            case "PopStack": return Pop();
            case "StackStatus": return (byte)(Arg(0) | 0x30 | (disabled ? 4 : 0));
            case "BeginInstruction":
                instructionAddress = Arg(0);
                if (pendingCycles != 0) throw new InvalidOperationException("Previous native instruction not completed.");
                pendingCycles = Arg(1);
                if (pendingCycles <= 0) throw new NotSupportedException($"Missing cycle metadata at ${Arg(0):X4}.");
                return null;
            case "EndInstruction":
                if (pendingCycles <= 0) throw new InvalidOperationException("No pending native instruction.");
                hw.Tick(pendingCycles); pendingCycles = 0; return null;
            case "SetInterruptDisabled":
                disabled = (bool)args![0]!;
                return null;
            case "ReturnFromInterrupt":
                if (Returned) throw new InvalidOperationException("Repeated RTI.");
                Returned = true; byte restored = Pop(); ReturnPC = Pop() | (Pop() << 8); disabled = (restored & 4) != 0; return restored;
            case "ReadPort": return Read(Cia(Arg(0)) + Arg(1));
            case "WritePort": Write(Cia(Arg(0)) + Arg(1), Arg(2)); return null;
            case "SetPortDirection": Write(Cia(Arg(0)) + 2 + Arg(1), Arg(2)); return null;
            case "SetTimerLatch": Write(Cia(Arg(0)) + 4 + 2 * Arg(1) + Arg(2), Arg(3)); return null;
            case "SetTimerControl": Write(Cia(Arg(0)) + 14 + Arg(1), Arg(2)); return null;
            case "SetCiaInterruptMask": Write(Cia(Arg(0)) + 13, Arg(1)); return null;
            case "ReadCiaInterrupt": return Read(Cia(Arg(0)) + 13);
            case "ReadVicInterrupt": return Read(0xD019);
            case "ReadRasterLow": return Read(0xD012);
            case "ReadRasterHigh": return Read(0xD011);
            case "ReadDisplayControl": return hw.Vic[17];
            case "ReadBorderColour": return Read(0xD020);
            case "SetRasterCompareHigh": case "SetDisplayControl": Write(0xD011, Arg(0)); return null;
            case "SetRasterCompareLow": Write(0xD012, Arg(0)); return null;
            case "AcknowledgeRasterInterrupt": Write(0xD019, Arg(0)); return null;
            case "SetVicInterruptMask": Write(0xD01A, Arg(0)); return null;
            default:
                /*REGISTER_CASES*/
                throw new NotSupportedException("Unsupported hardware operation: " + targetMethod?.Name);
        }
    }
}

""";
    private const string Live = """
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Linq;
namespace /*NS*/;
public sealed class LiveContinuation
{
    private readonly C64Hardware _hw;
    private readonly byte[] _ram;
    private readonly GraphicsAdapter _graphics;
    private readonly NativeInputAdapter _input;
    private readonly /*AUDIO*/? _audio;
    private readonly INativeTiming _timing;
    private readonly LiveHardwareProxy _ctx;
    /*GRAPHICS_FIELD*/
    /*AUDIO_FIELD*/
    private (int pc, byte a, byte x, byte y, bool carry, bool zero, bool negative, bool overflow, bool decimalMode) _state;
    private long _deadline;
    private bool _previousNmi;
    private readonly int[] _recent = new int[128];
    private int _recentCount;
    private int _lastPc;
    public long Frames { get; private set; }
    public byte Colour(int cell) => _hw.Colour[cell];
    public int Bank => ((~(_hw.Cia2.Read(0, true) | ~_hw.Cia2.Read(2, true))) & 3) * 16384;
    public LiveContinuation(string root, byte[] ram, GraphicsAdapter graphics, NativeInputAdapter input, /*AUDIO*/? audio)
    {
        _ram = ram; _graphics = graphics; _input = input; _audio = audio;
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "ValidatedInitialState.json")));
        var state = doc.RootElement;
        var data = File.ReadAllBytes(Path.Combine(root, "ValidatedInitialRam.bin"));
        if (data.Length != 65536 || Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)) != state.GetProperty("RamSha256").GetString()) throw new InvalidDataException("Invalid native RAM snapshot.");
        data.CopyTo(ram, 0);
        _hw = new C64Hardware(ram, new byte[8192], new byte[8192], new byte[4096]);
        _hw.RestoreNativeState(state.GetProperty("Hardware"));
        if (_hw.Nmi) throw new InvalidDataException("Ambiguous initial NMI state.");
        var entry = state.GetProperty("Entry");
        byte p = entry.GetProperty("P").GetByte();
        _state = (entry.GetProperty("Target").GetInt32(), entry.GetProperty("A").GetByte(), entry.GetProperty("X").GetByte(), entry.GetProperty("Y").GetByte(), (p & 1)!=0, (p & 2)!=0, (p & 128)!=0, (p & 64)!=0, (p & 8)!=0);
        _timing = Create<INativeTiming>(); _ctx = (LiveHardwareProxy)(object)_timing;
        _ctx.SP = entry.GetProperty("SP").GetByte(); _ctx.InterruptDisabled = (p & 4)!=0;
        /*GRAPHICS_INIT*/
        /*AUDIO_INIT*/
        _deadline = _hw.TotalCycles;
        Sync();
        if (_audio != null) { /*AUDIO_SYNC*/ }
    }
    private T Create<T>() where T : class
    {
        var result = DispatchProxy.Create<T, LiveHardwareProxy>();
        var proxy = (LiveHardwareProxy)(object)result;
        proxy.Hardware = _hw; proxy.Ram = _ram; proxy.Continuous = true;
        proxy.SidWritten = (register, value) => { if (_audio != null) switch (register) { /*AUDIO_WRITES*/ } };
        return result;
    }
    private int? Enter(int pc, byte flags)
    {
        bool edge = _hw.Nmi && !_previousNmi; _previousNmi = _hw.Nmi;
        if (edge || (_hw.Irq && !_ctx.InterruptDisabled))
        {
            int vector = edge ? 0xFFFA : 0xFFFE;
            if (_hw.Bank((ushort)vector) != "RAM" || _hw.Bank((ushort)(vector+1)) != "RAM") throw new NotSupportedException("Interrupt vector mapped to ROM.");
            _ctx.PushPhysical((byte)(pc >> 8)); _ctx.PushPhysical((byte)pc); _ctx.PushPhysical((byte)(flags | 32 | (_ctx.InterruptDisabled ? 4 : 0)));
            _ctx.InterruptDisabled = true; pc = _hw.Read((ushort)vector) | (_hw.Read((ushort)(vector+1)) << 8); _hw.Tick(7);
        }
        _lastPc = pc;
        _recent[_recentCount++ & 127] = pc;
        if (_hw.Bank((ushort)pc) != "RAM") throw new NotSupportedException($"Continuation ${pc:X4} mapped outside RAM.");
        return pc;
    }
    public void Tick()
    {
        var input = _input.SampleNative(); _hw.Joystick1 = input.Item1; _hw.Joystick2 = input.Item2; _hw.KeyboardMatrix = input.Item3;
        _deadline += 19656;
        try { _state = NativeRoutines.RunContinuous(_state, _ram, /*GRAPHICS_ARG*//*AUDIO_ARG*/_timing, () => _hw.TotalCycles, _deadline, Enter, 20000, state => _state = state); }
        catch (Exception ex)
        {
            string recent = string.Join(", ", Enumerable.Range(Math.Max(0, _recentCount - 128), Math.Min(128, _recentCount)).Select(i => $"${_recent[i & 127]:X4}"));
            string message = $"Native frame {Frames}, clock {_hw.TotalCycles}, PC ${_lastPc:X4}: {ex.Message}\nRecent PCs: {recent}";
            try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "NativeExecutionErrors.log"), $"{DateTime.Now:O} {message}\n{ex}\n"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            try
            {
                string folder = Path.Combine(AppContext.BaseDirectory, "NativeFailureEvidence");
                Directory.CreateDirectory(folder);
                string stem = Path.Combine(folder, Guid.NewGuid().ToString("N"));
                File.WriteAllBytes(stem + ".bin", _ram);
                File.WriteAllText(stem + ".json", JsonSerializer.Serialize(new
                {
                    Schema = 1, Frames, Clock = _hw.TotalCycles, PC = _lastPc,
                    Entry = new { Target = _state.pc, A = _state.a, X = _state.x, Y = _state.y, SP = _ctx.SP,
                        P = (byte)(32 | (_state.carry ? 1 : 0) | (_state.zero ? 2 : 0) | (_ctx.InterruptDisabled ? 4 : 0) | (_state.decimalMode ? 8 : 0) | (_state.overflow ? 64 : 0) | (_state.negative ? 128 : 0)) },
                    Hardware = _hw.CaptureNativeState(), PreviousNmi = _previousNmi,
                    RamSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(_ram)),
                    Recent = recent, Error = ex.ToString(),
                    // Only an unlinked dispatch is known to have failed before instruction side effects.
                    BeforeInstruction = ex is NotSupportedException && ex.Message.StartsWith("Unlinked continuation", StringComparison.Ordinal)
                }, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw new InvalidOperationException(message, ex);
        }
        Frames++; Sync();
    }
    private void Sync()
    {
        _hw.Vic.CopyTo(_graphics.Vic, 0);
        for (int i=0;i<8;i++) _graphics.Seed(i, _hw.Vic[i*2] | ((_hw.Vic[16] >> i & 1)<<8), _hw.Vic[i*2+1], (_hw.Vic[21] & (1<<i))!=0, (_hw.Vic[29] & (1<<i))!=0, (_hw.Vic[23] & (1<<i))!=0);
    }
}

""";
}
