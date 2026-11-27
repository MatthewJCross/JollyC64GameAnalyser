using System.IO;
using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Hardware;

namespace JollyC64GameAnalyser.Core.Bus
{
    public sealed class VirtualDisk(byte[] image, Action<string>? log = null)
    {
        private int Offset(int track, int sector)
        {
            int Sectors(int t) => t <= 17 ? 21 : t <= 24 ? 19 : t <= 30 ? 18 : 17;
            if (track < 1 || track > 42 || sector < 0 || sector >= Sectors(track))
                throw new InvalidDataException("Invalid disk sector");

            int offset = (Enumerable.Range(1, track - 1).Sum(Sectors) + sector) * 256;
            if (offset + 256 > image.Length)
                throw new InvalidDataException("Sector outside disk");

            return offset;
        }

        private byte[] Find(string name)
        {
            if (_overlay.TryGetValue(name, out byte[]? saved))
                return saved;
            int track = 18, sector = 1;
            var seen = new HashSet<int>();
            while (track != 0)
            {
                int p = Offset(track, sector);
                if (!seen.Add(p)) 
                    throw new InvalidDataException("Directory loop");

                for (int i = 0; i < 8; i++)
                {
                    int a = p + i * 32;
                    if ((image[a + 2] & 7) is not (1 or 2 or 3))
                        continue;

                    string candidate = new string(image.AsSpan(a + 5, 16).ToArray().Select(b => (char)b).ToArray()).TrimEnd((char)160, ' ');
                    string pattern = "^" + System.Text.RegularExpressions.Regex.Escape(name).Replace("\\*", ".*").Replace("\\?", ".") + "$";
                    if (!System.Text.RegularExpressions.Regex.IsMatch(candidate, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        continue;

                    var data = new List<byte>();
                    var chain = new HashSet<int>();
                    int t = image[a + 3], s = image[a + 4];
                    while (t != 0)
                    {
                        int q = Offset(t, s);
                        if (!chain.Add(q)) throw new InvalidDataException("File chain loop");
                        t = image[q];
                        s = image[q + 1];
                        int count = t == 0 ? s - 1 : 254;
                        if (count < 0 || count > 254)
                            throw new InvalidDataException("Invalid file sector");

                        data.AddRange(image.AsSpan(q + 2, count).ToArray());
                    }

                    return data.ToArray();
                }

                track = image[p];
                sector = image[p + 1];
            }

            throw new FileNotFoundException(name);
        }

        private readonly Dictionary<string, byte[]> _overlay = new(StringComparer.OrdinalIgnoreCase);
        private sealed class LogicalFile(string name, int secondary, byte[] data, bool write)
        {
            public string Name = name;
            public int Secondary = secondary;
            public byte[] Data = data;
            public bool Write = write;
            public int Position;
            public List<byte> Output = new();
        }

        private readonly Dictionary<int, LogicalFile> _files = new();
        private int _input = -1;
        private int _output = -1;
        private string _driveStatus = "00, OK,00,00\r";

        private static string Filename(C64Hardware hardware, byte[] ram)
        {
            int pointer = ram[0xBB] | ram[0xBC] << 8;
            return new string(Enumerable.Range(0, ram[0xB7]).Select(i => (char)hardware.Read((ushort)(pointer + i), true)).ToArray());
        }

        private static string Normalise(string name)
        {
            name = name.Split(',')[0];
            if (name.StartsWith("@"))
                name = name[1..];
            if (name.StartsWith("0:"))
                name = name[2..];
            return name;
        }

        private void Command(string command)
        {
            string value = command.TrimEnd('\r').ToUpperInvariant();
            _driveStatus = value is "" or "I" or "I0" or "UJ" ? "00, OK,00,00\r" : "30, SYNTAX ERROR,00,00\r";
            log?.Invoke($"IEC COMMAND {command.TrimEnd('\r')}: {_driveStatus.TrimEnd('\r')}");
        }

        private bool TryLogical(Cpu6502 cpu, C64Hardware hardware, byte[] ram)
        {
            int pc = cpu.PC;
            int number = cpu.X;
            byte error = 0;
            try
            {
                switch (pc)
                {
                    case 0xFFC0 when ram[0xBA] == 8:
                        number = ram[0xB8];
                        if (_files.ContainsKey(number)) { error = 2; break; }
                        string raw = Filename(hardware, ram);
                        int secondary = ram[0xB9];
                        string name = Normalise(raw);
                        bool write = raw.EndsWith(",W", StringComparison.OrdinalIgnoreCase) || secondary == 1;
                        byte[] data = secondary == 15 || write ? [] : Find(name);
                        if (secondary == 15 && raw.Length != 0)
                            Command(raw);
                        _files[number] = new LogicalFile(name, secondary, data, write);
                        break;
                    case 0xFFC3 when _files.Remove(cpu.A, out LogicalFile? closed):
                        if (closed.Write && closed.Secondary != 15)
                            _overlay[closed.Name] = closed.Output.ToArray();
                        if (closed.Secondary == 15 && closed.Output.Count != 0)
                            Command(new string(closed.Output.Select(b => (char)b).ToArray()));
                        if (_input == cpu.A) { _input = -1; ram[0x99] = 0; }
                        if (_output == cpu.A) { _output = -1; ram[0x9A] = 3; }
                        break;
                    case 0xFFC6 when _files.TryGetValue(number, out LogicalFile? input):
                        _input = number;
                        ram[0x99] = 8;
                        if (input.Secondary == 15)
                        {
                            input.Data = System.Text.Encoding.ASCII.GetBytes(_driveStatus);
                            input.Position = 0;
                        }
                        break;
                    case 0xFFC9 when _files.ContainsKey(number):
                        _output = number;
                        ram[0x9A] = 8;
                        break;
                    case 0xFFCC when _input >= 0 || _output >= 0:
                        if (_files.TryGetValue(_output, out LogicalFile? command) && command.Secondary == 15 && command.Output.Count != 0)
                        {
                            Command(new string(command.Output.Select(b => (char)b).ToArray()));
                            command.Output.Clear();
                        }
                        _input = _output = -1;
                        ram[0x99] = 0;
                        ram[0x9A] = 3;
                        break;
                    case 0xFFCF when _files.TryGetValue(_input, out LogicalFile? reader):
                        cpu.A = reader.Position < reader.Data.Length ? reader.Data[reader.Position++] : (byte)0;
                        ram[0x90] = reader.Position >= reader.Data.Length ? (byte)0x40 : (byte)0;
                        cpu.P = (byte)((cpu.P & 0x7D) | (cpu.A == 0 ? 2 : 0) | (cpu.A & 0x80));
                        Return(cpu, ram);
                        return true;
                    case 0xFFD2 when _files.TryGetValue(_output, out LogicalFile? writer):
                        writer.Output.Add(cpu.A);
                        Return(cpu, ram);
                        return true;
                    case 0xFFD8 or 0xF5DD when ram[0xBA] == 8:
                        int start = ram[cpu.A] | ram[(byte)(cpu.A + 1)] << 8;
                        int end = cpu.X | cpu.Y << 8;
                        if (end < start) { error = 5; break; }
                        byte[] saved = new byte[end - start + 2];
                        saved[0] = (byte)start;
                        saved[1] = (byte)(start >> 8);
                        Array.Copy(ram, start, saved, 2, end - start);
                        _overlay[Normalise(Filename(hardware, ram))] = saved;
                        break;
                    default:
                        return false;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                error = ex is FileNotFoundException ? (byte)4 : (byte)5;
                _driveStatus = "62, FILE NOT FOUND,00,00\r";
            }
            ram[0x90] = error == 0 ? (byte)0 : (byte)0x80;
            cpu.P = (byte)((cpu.P & 0xFE) | (error == 0 ? 0 : 1));
            if (error != 0)
                cpu.A = error;
            log?.Invoke($"KERNAL FILE PC=${pc:X4} logical={number} error={error}");
            Return(cpu, ram);
            return true;
        }

        private int _listener = -1;
        private int _talker = -1;
        private int _channel;
        private bool _opening;
        private readonly List<byte> _filename = new();
        private readonly Dictionary<int, byte[]> _channels = new();
        private int _position;

        private bool TrySerial(Cpu6502 cpu, byte[] ram)
        {
            int pc = cpu.PC;
            int operation = pc switch
            {
                0xFFB1 or 0xED0C => 1,
                0xFFB4 or 0xED09 => 2,
                0xFF93 or 0xEDB9 => 3,
                0xFF96 or 0xEDC7 => 4,
                0xFFA8 or 0xEDDD => 5,
                0xFFA5 or 0xEE13 => 6,
                0xFFAE or 0xEDFE => 7,
                0xFFAB or 0xEDEF => 8,
                _ => 0
            };

            if (operation == 0) 
                return false;

            byte value = cpu.A;
            if (operation == 1 || operation == 2)
            {
                if ((value & 31) != 8)
                    return false;
            }
            else if (_listener != 8 && _talker != 8 && operation is not (7 or 8))
                return false;

            cpu.P &= 0xFE;
            switch (operation)
            {
                case 1:
                    _listener = 8;
                    ram[0x90] = 0;
                    break;

                case 2:
                    _talker = 8;
                    ram[0x90] = 0;
                    break;

                case 3:
                    _channel = value & 15;
                    _opening = (value & 0xF0) == 0xF0;
                    if (_opening)
                        _filename.Clear();

                    if ((value & 0xF0) == 0xE0) 
                        _channels.Remove(_channel);
                    break;

                case 4:
                    _channel = value & 15;
                    _position = 0;
                    if (_channel == 15)
                        _channels[15] = System.Text.Encoding.ASCII.GetBytes(_driveStatus);
                    break;

                case 5:
                    if (_opening || _channel == 15)
                        _filename.Add(value);
                    else 
                        ram[0x90] = 0x80;
                    break;

                case 6:
                    if (_channels.TryGetValue(_channel, out byte[]? data) && _position < data.Length)
                    {
                        cpu.A = data[_position++];
                        if (_position == data.Length)
                            ram[0x90] |= 0x40;
                    }
                    else
                    {
                        cpu.A = 0;
                        ram[0x90] |= 0x40;
                    }
                    cpu.P = (byte)((cpu.P & 0x7D) | (cpu.A == 0 ? 2 : 0) | (cpu.A & 0x80));
                    break;

                case 7:
                    if (_opening || (_channel == 15 && _filename.Count != 0))
                    {
                        string name = new string(_filename.Select(b => (char)b).ToArray());
                        try
                        {
                            if (_channel == 15)
                            {
                                Command(name);
                                _channels[_channel] = System.Text.Encoding.ASCII.GetBytes(_driveStatus);
                            }
                            else
                                _channels[_channel] = Find(Normalise(name));
                            log?.Invoke($"IEC OPEN channel={_channel} {name} bytes={_channels[_channel].Length}");
                        }
                        catch (Exception ex) when (ex is IOException or InvalidDataException)
                        {
                            _channels.Remove(_channel);
                            ram[0x90] = 0x80;
                            log?.Invoke($"IEC OPEN {name}: {ex.Message}");
                        }
                    }
                    _filename.Clear();
                    _opening = false;
                    _listener = -1;
                    break;
                case 8:
                    _talker = -1;
                    break;
            }

            if (operation != 5 && operation != 6) 
                log?.Invoke($"IEC PC=${pc:X4} op={operation} A=${value:X2} channel={_channel} status=${ram[0x90]:X2}");

            Return(cpu, ram);
            return true;
        }

        private static void Return(Cpu6502 cpu, byte[] ram)
        {
            cpu.SP++;
            int lo = ram[0x100 + cpu.SP];
            cpu.SP++;
            cpu.PC = (ushort)((lo | ram[0x100 + cpu.SP] << 8) + 1);
            cpu.Cycles += 6;
            cpu.Instructions++;
        }

        public bool TryLoad(Cpu6502 cpu, C64Hardware hardware, byte[] ram)
        {
            if (hardware.Bank(cpu.PC) != "KERNAL") return false;
            if (TryLogical(cpu, hardware, ram)) return true;
            if (TrySerial(cpu, ram)) return true;
            if (cpu.PC is not (0xFFD5 or 0xF49E) || ram[0xBA] != 8) return false;
            int pointer = ram[0xBB] | ram[0xBC] << 8;
            string name = new string(Enumerable.Range(0, ram[0xB7]).Select(i => (char)hardware.Read((ushort)(pointer + i), true)).ToArray());

            try
            {
                byte[] data = Find(Normalise(name));
                if (data.Length < 2) throw new InvalidDataException("Missing PRG header");
                int start = ram[0xB9] == 0 ? cpu.X | cpu.Y << 8 : data[0] | data[1] << 8;
                int end = start + data.Length - 2;
                if (end > 65536) throw new InvalidDataException("PRG exceeds RAM");
                bool verify = cpu.A != 0;
                if (verify && !ram.AsSpan(start, data.Length - 2).SequenceEqual(data.AsSpan(2))) throw new InvalidDataException("Verify mismatch");
                if (!verify) Array.Copy(data, 2, ram, start, data.Length - 2);
                cpu.X = (byte)end;
                cpu.Y = (byte)(end >> 8);
                cpu.P &= 0xFE;
                ram[0x90] = 0;
                log?.Invoke($"{(verify ? "VERIFY" : "LOAD")} {name} ${start:X4}-${end - 1:X4} bytes={data.Length - 2}");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                cpu.A = ex is FileNotFoundException ? (byte)4 : (byte)5;
                cpu.P |= 1;
                ram[0x90] = 0x80;
                log?.Invoke($"LOAD {name}: {ex.Message}");
            }

            Return(cpu, ram);
            return true;
        }
    }
}