using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Hardware;

namespace JollyC64GameAnalyser.Core.Bus
{
    public static class C64Startup
    {
        // Validate the linked BASIC line chain, independently of any SYS expression.
        public static bool TryGetBasicEnd(byte[] prg, out int basicEnd)
        {
            basicEnd = 0;
            if (prg.Length < 8 || prg[0] != 1 || prg[1] != 8)
                return false;

            int offset = 2;
            int lines = 0;
            while (offset + 1 < prg.Length)
            {
                int next = prg[offset] | (prg[offset + 1] << 8);
                if (next == 0)
                {
                    basicEnd = 0x0801 + offset;
                    return lines > 0;
                }

                int nextOffset = next - 0x0801 + 2;
                if (nextOffset < offset + 5 || nextOffset + 1 >= prg.Length || prg[nextOffset - 1] != 0)
                    return false;

                if (Array.IndexOf(prg, (byte)0, offset + 4, nextOffset - offset - 5) >= 0)
                    return false;

                lines++;
                offset = nextOffset;
            }
            return false;
        }

        // Only a single unconditional literal SYS is safe to synchronise with.
        public static bool TryGetSimpleSys(byte[] prg, out ushort target)
        {
            target = 0;
            if (prg.Length < 8 || prg[0] != 1 || prg[1] != 8)
                return false;

            int next = (prg[2] | (prg[3] << 8)) - 0x0801 + 2;
            if (next < 7 || next + 1 >= prg.Length || prg[next - 1] != 0)
                return false;

            int i = 6;
            while (i < next - 1 && prg[i] == 32)
                i++;

            if (i >= next - 1 || prg[i++] != 0x9E)
                return false;

            while (i < next - 1 && prg[i] == 32)
                i++;

            bool parenthesised = i < next - 1 && prg[i] == 40;
            if (parenthesised)
            {
                i++;
                while (i < next - 1 && prg[i] == 32)
                    i++;
            }

            int first = i;
            int value = 0;
            while (i < next - 1 && prg[i] >= 48 && prg[i] <= 57)
            {
                value = value * 10 + prg[i++] - 48;
                if (value > 65535)
                    return false;
            }

            if (i == first || value < 0x0801)
                return false;

            if (parenthesised)
            {
                while (i < next - 1 && prg[i] == 32)
                    i++;
                if (i >= next - 1 || prg[i++] != 41)
                    return false;
            }

            // Trailing text is allowed by BASIC SYS (e.g. a loader credit),
            // but expressions, additional statements and quoted arguments are not.
            // A raw PETSCII slash in a credit is not the tokenised division operator ($AD).
            if (i < next - 1 && prg[i] != 32 && prg[i] != 58)
                return false;

            while (i < next - 1 && prg[i] == 32)
                i++;

            if (i < next - 1 && prg[i] == 58)
            {
                i++;
                while (i < next - 1 && prg[i] == 32)
                    i++;
                if (i >= next - 1 || prg[i] != 0x8F)
                    return false;
                i = next - 1;
            }

            for (; i < next - 1; i++)
            {
                if (prg[i] != 32 && prg[i] != 47 && (prg[i] < 65 || prg[i] > 90))
                    return false;
            }

            if (prg[next] != 0 || prg[next + 1] != 0)
            {
                int nextAddress = next - 2 + 0x0801;
                // A packed loader can execute its BASIC line header itself:
                // ANC #$08 (the link word), BCC to the linked machine code
                // (the line number). ANC always clears carry with this mask.
                bool headerTrampoline = value == 0x0801 && prg[2] == 0x0B && prg[3] == 0x08 &&
                    prg[4] == 0x90 && 0x0805 + unchecked((sbyte)prg[5]) == nextAddress;
                if (value != nextAddress && !headerTrampoline)
                    return false;
            }

            if (value >= 0x0801 + prg.Length - 2)
                return false;

            target = (ushort)value;
            return true;
        }

        // Some packed PRGs link the first BASIC line directly to machine code.
        // Recognise a standalone SYS expression without interpreting its value.
        public static bool HasSysExpressionLoader(byte[] prg)
        {
            if (prg.Length < 8 || prg[0] != 1 || prg[1] != 8)
                return false;

            int next = (prg[2] | (prg[3] << 8)) - 0x0801 + 2;
            if (next < 8 || next + 1 >= prg.Length || prg[next - 1] != 0)
                return false;

            int i = 6;
            while (i < next - 1 && prg[i] == 32)
                i++;

            if (i >= next - 1 || prg[i++] != 0x9E)
                return false;

            bool expression = false;
            bool operand = false;
            for (; i < next - 1; i++)
            {
                byte token = prg[i];
                if (token == 32)
                    continue;

                if (token >= 48 && token <= 57)
                    operand = true;
                else if (token == 0xFF)
                {
                    operand = true;
                    expression = true;
                }
                else if (token is 0xAA or 0xAB or 0xAC or 0xAD or 0xAE or 40 or 41 or 46)
                    expression = true;
                else
                    return false;
            }
            return expression && operand;
        }

        public static string Launch(Cpu6502 cpu, C64Hardware hardware, byte[] ram, byte[] prg, ushort entry)
        {
            int start = prg[0] | (prg[1] << 8);
            int end = start + prg.Length - 2;
            bool linkedBasic = TryGetBasicEnd(prg, out int basicEnd);
            bool simpleSys = TryGetSimpleSys(prg, out ushort sysTarget);
            bool expressionSys = HasSysExpressionLoader(prg);
            bool oversized = end > 0xA000;
            if (end > 0x10000 || (oversized && linkedBasic && basicEnd > 0xA000) || (!linkedBasic && !simpleSys && !expressionSys) || (oversized && (!simpleSys || sysTarget != entry)))
                throw new InvalidOperationException("ROM startup requires a valid BASIC loader or an oversized literal SYS loader.");

            Array.Clear(ram);
            cpu.Reset();
            bool nmi = false;
            void Step()
            {
                bool edge = hardware.Nmi && !nmi;
                nmi = hardware.Nmi;
                int cycles = edge ? cpu.NonMaskableInterrupt() : hardware.Irq && (cpu.P & 4) == 0 ? cpu.InterruptRequest() : cpu.ExecuteInstruction();
                if (cycles <= 0 || cpu.IsHalted)
                    throw new InvalidOperationException($"ROM startup halted at ${cpu.PC:X4}.");
                hardware.Tick(cycles);
            }

            int count = 0;
            while (cpu.PC != 0xA474 && count++ < 3000000)
                Step();
            if (cpu.PC != 0xA474)
                throw new InvalidOperationException($"BASIC READY not reached; PC=${cpu.PC:X4}.");

            if ((ram[0x0314] | ram[0x0315]) == 0 || (ram[0x0316] | ram[0x0317]) == 0)
                throw new InvalidOperationException("BASIC READY reached with uninitialised IRQ/BRK vectors.");

            Array.Copy(prg, 2, ram, start, prg.Length - 2);
            void Word(int address, int value)
            {
                ram[address] = (byte)value;
                ram[address + 1] = (byte)(value >> 8);
            }
            // KERNAL LOAD leaves the exclusive payload end in $AE/$AF.
            // Machine-code loaders may use it independently of BASIC workspace.
            Word(0xAE, end);
            Word(0x2B, start);
            // Oversized machine-code payloads are not BASIC variable storage.
            // Keep the BASIC workspace below ROM while retaining all payload bytes in RAM.
            int workspaceEnd = oversized ? (linkedBasic ? basicEnd : (prg[2] | (prg[3] << 8))) : end;
            Word(0x2D, workspaceEnd);
            Word(0x2F, workspaceEnd);
            Word(0x31, workspaceEnd);
            Word(0x7A, start - 1);
            byte[] command = [82, 85, 78, 13];
            Array.Copy(command, 0, ram, 0x0277, command.Length);
            ram[0xC6] = (byte)command.Length;
            if (TryGetSimpleSys(prg, out ushort target) && target == entry)
            {
                count = 0;
                while (cpu.PC != entry && count++ < 3000000)
                    Step();

                if (cpu.PC != entry)
                    throw new InvalidOperationException($"BASIC RUN did not reach ${entry:X4}; PC=${cpu.PC:X4}.");

                return $"ROM startup reached ${entry:X4}; A={cpu.A:X2} X={cpu.X:X2} Y={cpu.Y:X2} SP={cpu.SP:X2} P={cpu.P:X2}; workspace=${workspaceEnd:X4}; payloadEnd=${end:X5}; CIA1={hardware.Cia1.DiagnosticState}";
            }
            // RUN is consumed by the ROM during normal execution. Do not require
            // a guessed SYS target or skip BASIC loops and input waits.
            return $"ROM startup ready at ${cpu.PC:X4}; BASIC RUN queued; loader={(expressionSys ? "computed SYS" : "linked BASIC")}; PRG end=${end:X4}; entry hint=${entry:X4}";
        }
    }
}
