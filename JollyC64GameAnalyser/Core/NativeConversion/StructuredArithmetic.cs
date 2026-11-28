using System.Text;

namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class StructuredArithmetic
{
    internal static bool WritesCode(Instruction i, ISet<int> codeBytes, bool guarded = false)
    {
        if (i.Operation is not (Operation.Assign or Operation.Add or Operation.Subtract or Operation.And or Operation.Or or Operation.Xor or Operation.Shift)) return false;
        return i.Destination switch
        {
            { Kind: OperandKind.Memory } d => codeBytes.Contains(d.Value),
            { Kind: OperandKind.IndexedMemory } d => Enumerable.Range(d.Value, 256).Any(codeBytes.Contains),
            { Kind: OperandKind.ZeroPageIndexed } => codeBytes.Any(a => a < 256),
            { Kind: OperandKind.IndexedIndirect or OperandKind.IndirectIndexed } => !guarded,
            _ => false
        };
    }

    // Optional shared ordinary-RAM contract; mapped hardware is deliberately excluded.
    // Structured single-entry loops and bounded branch expansion; no instruction dispatch.
    public static string? TryGenerate(IReadOnlyList<Instruction> instructions, bool linked = false, bool memory = false, bool graphics = false, bool audio = false, bool timing = false, ISet<int>? protectedCode = null, ISet<(int Pc, int Address)>? bankedRam = null, Action<string>? rejection = null, bool labels = false, bool interrupt = false, bool resumable = false, bool partial = false, bool sharedProtection = false)
    {
        if (partial && (!resumable || instructions.Count != 1 || !System.Text.RegularExpressions.Regex.IsMatch(instructions[0].Assembly, @";\s*[1-9]\d*\s+base cycles"))) return null;
        if (instructions.Any(i => i.Operation == Operation.Unsupported)) return null;
        if (instructions.Any(i => i.Condition is "CLI" or "SEI" or "RTI") && !timing) { rejection?.Invoke("Interrupt flag operations require a timing context."); return null; }
        if (instructions.Any(i => i.Condition == "RTI") && !interrupt) { rejection?.Invoke("RTI requires a recognised interrupt entry."); return null; }
        if (!partial && interrupt && (!instructions.Any(i => i.Condition == "RTI") || instructions.Any(i => i.Condition is "PHP" or "PLP") || instructions.Any(i => i.Operation == Operation.Return && i.Condition != "RTI"))) return null;

        if (instructions.Count == 0 || (!linked && !instructions.Any(i => i.Operation is Operation.AddCarry or Operation.SubtractCarry or Operation.Branch or Operation.SetFlag or Operation.Shift or Operation.BitTest))) return null;
        // Timed batches use explicit compiled labels so every executed instruction has a boundary.
        bool timed = timing && linked && memory;
        if (timed) labels = true;
        if (resumable && !timed) return null;
        var map = instructions.ToDictionary(i => i.Address);
        var code = new StringBuilder();
        var codeBytes = instructions.SelectMany(i => Enumerable.Range(i.Address, i.Size)).ToHashSet();
        if (protectedCode != null) codeBytes.UnionWith(protectedCode);
        bool GuardIndexed(Instruction i) => partial && i.Operation == Operation.Assign && i.Destination is { Kind: OperandKind.IndexedMemory, Value: >= 0x0002 and <= 0x00FF or >= 0x0200 and <= 0x9F00 or >= 0xC000 and <= 0xCF00, Name: "x" or "y" };
        if (instructions.Any(i => i.Destination is { Kind: OperandKind.IndexedMemory, Value: >= 2 and <= 255 } && !GuardIndexed(i))) return null;
        if (instructions.Any(i => WritesCode(i, codeBytes, memory) && !GuardIndexed(i))) return null;
        string? Condition(Instruction i) => i.Condition switch { "BEQ" => "zero", "BNE" => "!zero", "BCC" => "!carry", "BCS" => "carry", "BMI" => "negative", "BPL" => "!negative", "BVC" => "!overflow", "BVS" => "overflow", _ => null };
        var latches = instructions.Where(i => (i.Operation is Operation.Branch or Operation.Jump) && i.Target is int t && t <= i.Address).GroupBy(i => i.Target!.Value).ToDictionary(g => g.Key, g => g.ToArray());
        // An indirect latch must not bypass its runtime pointer guard.
        if (!labels && latches.Values.SelectMany(x => x).Any(i => i.Condition == "IndirectJump"))
            return linked && memory ? TryGenerate(instructions, linked, memory, graphics, audio, timing, protectedCode, bankedRam, rejection, labels: true, interrupt: interrupt, sharedProtection: sharedProtection) : null;
        int budget = 1024;
        bool stack = instructions.Any(i => i.Operation == Operation.Stack);
        if (stack && !memory) return null; // Indirect accesses already exclude the physical stack page.
        // Prove identical typed stack shape at every join and balanced returns.
        var stackAt = new Dictionary<int, string>();
        if (stack && !partial)
        {
            var pending = new Queue<(int Address, string Shape)>();
            pending.Enqueue((instructions[0].Address, ""));
            while (pending.TryDequeue(out var item))
            {
                if (stackAt.TryGetValue(item.Address, out var previous)) { if (previous != item.Shape) return null; continue; }
                if (!map.TryGetValue(item.Address, out var node)) return null;
                stackAt.Add(item.Address, item.Shape);
                string shape = item.Shape;
                if (node.Operation == Operation.Stack)
                {
                    if (node.Condition is "PHA" or "PHP") { if (shape.Length >= 256) return null; shape += node.Condition == "PHA" ? "A" : "P"; }
                    else if (node.Condition is "PLA" or "PLP") { if (shape.Length == 0 || shape[^1] != (node.Condition == "PLA" ? 'A' : 'P')) return null; shape = shape[..^1]; }
                    else return null;
                }
                if (node.Operation == Operation.Return) { if (shape.Length != 0) return null; continue; }
                if (node.Operation is Operation.Branch or Operation.Jump) { if (node.Target is not int target) return null; pending.Enqueue((target, shape)); }
                if (node.Operation != Operation.Jump) pending.Enqueue((node.Address + node.Size, shape));
            }
            if (stackAt.Count != instructions.Count) return null;
            if (!labels && linked) return TryGenerate(instructions, linked, memory, graphics, audio, timing, protectedCode, bankedRam, rejection, labels: true, interrupt: interrupt, sharedProtection: sharedProtection);
        }
        void Line(int depth, string text) => code.AppendLine(new string(' ', depth * 4) + text);
        string? Read(Operand? operand, int pc) => operand switch
        {
            { Kind: OperandKind.Constant, Value: >= 0 and <= 255 } => operand.Value.ToString(),
            { Kind: OperandKind.Local, Name: "a" or "x" or "y" } => operand.Name,
            { Kind: OperandKind.Memory, Value: >= 0x0002 and < 0x0100 or >= 0x0200 and < 0xA000 or >= 0xC000 and < 0xD000 } when memory => $"ram[0x{operand.Value:X4}]",
            { Kind: OperandKind.Memory } when memory && bankedRam?.Contains((pc, operand.Value)) == true => $"ram[0x{operand.Value:X4}]",
            { Kind: OperandKind.IndexedMemory, Value: >= 0x0002 and <= 0x00FF, Name: "x" or "y" } when memory && timed => $"ram[timing.ResolveRamAddress(0x{operand.Value:X4} + {operand.Name}, false)]",
            { Kind: OperandKind.IndexedMemory, Value: >= 0x0200 and <= 0x9F00 or >= 0xC000 and <= 0xCF00, Name: "x" or "y" } when memory => $"ram[0x{operand.Value:X4} + {operand.Name}]",
            { Kind: OperandKind.IndexedMemory, Value: >= 0xA000 and <= 0xBF00 or >= 0xE000 and <= 0xFF00, Name: "x" or "y" } when memory && map[pc].Destination != operand && bankedRam?.Any(pair => pair.Pc == pc && pair.Address >= operand.Value && pair.Address <= operand.Value + 255) == true => $"ram[0x{operand.Value:X4} + {operand.Name}]",
            { Kind: OperandKind.ZeroPageIndexed, Name: "x" or "y" } when memory => $"ram[CheckedRam((0x{operand.Value:X2} + {operand.Name}) & 255)]",
            { Kind: OperandKind.IndexedIndirect } when memory => $"ram[CheckedRam(ReadPointer((0x{operand.Value:X2} + x) & 255))]",
            { Kind: OperandKind.IndirectIndexed } when memory => $"ram[CheckedRam((ReadPointer(0x{operand.Value:X2}) + y) & 65535)]",
            _ => null
        };
        bool Emit(int address, int depth, HashSet<int> path, bool binary = false, int? stop = null, int? activeHeader = null, int? exit = null, bool emitLabel = false)
        {
            if (labels && !emitLabel)
            {
                if (!partial && !map.ContainsKey(address)) return false;
                Line(depth, resumable ? $"return (0x{address:X4}, a, x, y, carry, zero, negative, overflow, decimalMode);" : $"goto L_{address:X4};"); return true;
            }
            if (labels)
            {
                Line(depth, $"L_{address:X4}:");
                if (resumable) Line(depth, "{");
                Line(depth, "if (--loopBudget < 0) throw new System.InvalidOperationException(\"Native control flow budget exceeded.\");");
            }
            if (address == stop) return true;
            if (address == exit) { Line(depth, "break;"); return true; }
            if (!labels && latches.TryGetValue(address, out var ends) && address != activeHeader)
            {
                if (ends.Length != 1 || depth > 20 || path.Contains(address)) return false;
                var latch = ends[0];
                int after = latch.Address + latch.Size;
                if (stop.HasValue && after > stop.Value) return false;
                var region = instructions.Where(n => n.Address >= address && n.Address <= latch.Address).OrderBy(n => n.Address).ToArray();
                if (region.Length == 0 || region.Zip(region.Skip(1)).Any(p => p.First.Address + p.First.Size != p.Second.Address)) return false;
                if (region.Any(n => n.Operation == Operation.Return)) return false;
                if (instructions.Any(n => (n.Address < address || n.Address > latch.Address) && (n.Operation is Operation.Branch or Operation.Jump) && n.Target is int t && t > address && t <= latch.Address)) return false;
                if (region.Any(n => (n.Operation is Operation.Branch or Operation.Jump) && n.Target is int t && (t < address || t > after))) return false;
                bool stableBinary = binary && !region.Any(n => n.Operation == Operation.Call || n.Condition == "SED");
                if (latch.Operation == Operation.Branch)
                {
                    string? test = Condition(latch);
                    if (test == null) return false;
                    Line(depth, "do"); Line(depth, "{");
                    Line(depth + 1, "if (--loopBudget < 0) throw new System.InvalidOperationException(\"Native loop budget exhausted.\");");
                    if (!Emit(address, depth + 1, new(path), stableBinary, latch.Address, address, after)) return false;
                    Line(depth, $"}} while ({test});");
                }
                else
                {
                    if (!region.Any(n => n.Operation == Operation.Branch && n.Target == after)) return false;
                    Line(depth, "while (true)"); Line(depth, "{");
                    Line(depth + 1, "if (--loopBudget < 0) throw new System.InvalidOperationException(\"Native loop budget exhausted.\");");
                    if (!Emit(address, depth + 1, new(path), stableBinary, latch.Address, address, after)) return false;
                    Line(depth, "}");
                }
                path.Add(address);
                return Emit(after, depth, path, stableBinary, stop, activeHeader, exit);
            }
            if (activeHeader.HasValue && (address < activeHeader.Value || address > stop!.Value)) return false;
            if (--budget < 0 || depth > 24 || !map.TryGetValue(address, out var i) || !path.Add(address)) return false;
            int next = i.Address + i.Size;
            string? d = Read(i.Destination, i.Address), s = Read(i.Source, i.Address);
            if (timed && s != null && i.Source?.Kind is OperandKind.IndexedIndirect or OperandKind.IndirectIndexed)
                s = $"timing.ReadMapped(ram, {s[4..^1].Replace("CheckedRam(", "(")})";
            // ROM overlays affect reads, not direct stores to underlying RAM.
            if (memory && i.Operation == Operation.Assign && i.Destination is { Kind: OperandKind.Memory, Value: >= 0xA000 and < 0xC000 or >= 0xE000 and <= 0xFFFF } store)
                d = $"ram[0x{store.Value:X4}]";
            bool local = i.Destination?.Kind == OperandKind.Local && d != null;
            bool writable = local || (memory && (i.Destination?.Kind is OperandKind.Memory or OperandKind.IndexedMemory or OperandKind.ZeroPageIndexed or OperandKind.IndexedIndirect or OperandKind.IndirectIndexed) && d != null);
            if (writable && i.Destination?.Kind is OperandKind.IndexedIndirect or OperandKind.IndirectIndexed)
                d = d!.Replace("CheckedRam(", "CheckedWrite(");
            void NZ(string value) { Line(depth, $"zero = {value} == 0;"); Line(depth, $"negative = ({value} & 128) != 0;"); }
            if (timed)
            {
                var match = System.Text.RegularExpressions.Regex.Match(i.Assembly, @";\s*(\d+)\s+base cycles");
                int cycles = match.Success ? int.Parse(match.Groups[1].Value) : 0;
                string cost = cycles.ToString();
                if (i.Operation == Operation.Branch && i.Target is int branchTarget && Condition(i) is string branchTest)
                    cost += $" + ({branchTest} ? {((next & 0xFF00) == (branchTarget & 0xFF00) ? 1 : 2)} : 0)";
                // Only read instructions with variable indexed timing receive the extra cycle.
                if (i.Source is { Kind: OperandKind.IndexedMemory, Name: "x" or "y" } indexedRead && i.Operation is Operation.Assign or Operation.AddCarry or Operation.SubtractCarry or Operation.And or Operation.Or or Operation.Xor or Operation.Compare)
                    cost += $" + timing.IndexedPenalty(((0x{indexedRead.Value:X4} & 255) + {indexedRead.Name}) > 255 ? 1 : 0)";
                if (i.Source is { Kind: OperandKind.IndirectIndexed } indirectRead && i.Operation is Operation.Assign or Operation.AddCarry or Operation.SubtractCarry or Operation.And or Operation.Or or Operation.Xor or Operation.Compare)
                    cost += $" + timing.IndexedPenalty((ram[0x{indirectRead.Value:X2}] + y) > 255 ? 1 : 0)";
                Line(depth, $"timing.BeginInstruction(0x{address:X4}, {cost});");
            }
            switch (i.Operation)
            {
                case Operation.Return:
                    if (stack && !partial && stackAt[address].Length != 0) return false;
                    if (timed) Line(depth, "timing.EndInstruction();");
                    if (resumable)
                    {
                        if (i.Condition == "RTI")
                        {
                            Line(depth, "byte status = timing.PopStack();");
                            foreach (var (name, mask) in new[] { ("carry", 1), ("zero", 2), ("decimalMode", 8), ("overflow", 64), ("negative", 128) })
                                Line(depth, $"{name} = (status & {mask}) != 0;");
                            Line(depth, "timing.SetInterruptDisabled((status & 4) != 0);");
                        }
                        Line(depth, "int returnAddress = timing.PopStack() | (timing.PopStack() << 8);");
                        Line(depth, $"return ((returnAddress + {(i.Condition == "RTI" ? 0 : 1)}) & 65535, a, x, y, carry, zero, negative, overflow, decimalMode);");
                        return true;
                    }
                    if (i.Condition == "RTI")
                    {
                        Line(depth, $"byte restoredStatus_{address:X4} = timing.ReturnFromInterrupt();");
                        foreach (var (name, mask) in new[] { ("carry", 1), ("zero", 2), ("decimalMode", 8), ("overflow", 64), ("negative", 128) })
                            Line(depth, $"{name} = (restoredStatus_{address:X4} & {mask}) != 0;");
                    }
                    if (timed && i.Condition != "RTI") { Line(depth, "timing.PopStack();"); Line(depth, "timing.PopStack();"); }
                    Line(depth, "return (a, x, y, carry, zero, negative, overflow, decimalMode);"); return true;
                case Operation.NoOperation: break;
                case Operation.Stack:
                    if (partial)
                    {
                        switch (i.Condition)
                        {
                            case "TXS": Line(depth, "timing.SetStackPointer(x);"); break;
                            case "TSX": Line(depth, "x = timing.ReadStackPointer();"); NZ("x"); break;
                            case "PHA": Line(depth, "timing.PushStack(a);"); break;
                            case "PHP": Line(depth, "timing.PushStack(timing.StackStatus((byte)((carry ? 1 : 0) | (zero ? 2 : 0) | (decimalMode ? 8 : 0) | (overflow ? 64 : 0) | (negative ? 128 : 0))));"); break;
                            case "PLA": Line(depth, "a = timing.PopStack();"); NZ("a"); break;
                            case "PLP":
                                Line(depth, "byte poppedStatus = timing.PopStack();");
                                foreach (var (name, mask) in new[] { ("carry", 1), ("zero", 2), ("decimalMode", 8), ("overflow", 64), ("negative", 128) })
                                    Line(depth, $"{name} = (poppedStatus & {mask}) != 0;");
                                Line(depth, "timing.SetInterruptDisabled((poppedStatus & 4) != 0);"); break;
                            default: return false;
                        }
                        break;
                    }
                    int stackDepth = stackAt[address].Length;
                    if (i.Condition is "PHA" or "PHP")
                    {
                        if (stackDepth >= 256) return false;
                        string value = i.Condition == "PHA" ? "a" : "(byte)((carry ? 1 : 0) | (zero ? 2 : 0) | (decimalMode ? 8 : 0) | (overflow ? 64 : 0) | (negative ? 128 : 0))";
                        Line(depth, timed ? $"timing.PushStack({(i.Condition == "PHP" ? $"timing.StackStatus({value})" : value)});" : $"saved[{stackDepth}] = {value};");
                    }
                    else if (i.Condition is "PLA" or "PLP")
                    {
                        if (stackDepth == 0) return false;
                        --stackDepth;
                        if (timed) Line(depth, $"saved[{stackDepth}] = timing.PopStack();");
                        if (i.Condition == "PLA") { Line(depth, $"a = saved[{stackDepth}];"); NZ("a"); }
                        else
                        {
                            foreach (var (name, mask) in new[] { ("carry", 1), ("zero", 2), ("decimalMode", 8), ("overflow", 64), ("negative", 128) })
                                Line(depth, $"{name} = (saved[{stackDepth}] & {mask}) != 0;");
                            if (timed) Line(depth, $"timing.SetInterruptDisabled((saved[{stackDepth}] & 4) != 0);");
                            binary = false;
                        }
                    }
                    else return false;
                    break;
                case Operation.Call when linked && i.Target is int target:
                    if (timed) { Line(depth, $"timing.PushStack(0x{((next - 1) >> 8):X2});"); Line(depth, $"timing.PushStack(0x{((next - 1) & 255):X2});"); Line(depth, "timing.EndInstruction();"); }
                    if (resumable) { Line(depth, $"return (0x{target:X4}, a, x, y, carry, zero, negative, overflow, decimalMode);"); return true; }
                    Line(depth, $"(a, x, y, carry, zero, negative, overflow, decimalMode) = Routine_{target:X4}({(memory ? "ram, " : "")}{(graphics ? "graphics, " : "")}{(audio ? "audio, " : "")}{(timing ? "timing, " : "")}a, x, y, carry, zero, negative, overflow, decimalMode);");
                    binary = false;
                    break;
                case Operation.SetFlag:
                    string? flag = i.Condition switch { "CLC" => "carry = false;", "SEC" => "carry = true;", "CLD" => "decimalMode = false;", "SED" => "decimalMode = true;", "CLV" => "overflow = false;", "CLI" => "timing.SetInterruptDisabled(false);", "SEI" => "timing.SetInterruptDisabled(true);", _ => null };
                    if (flag == null) return false;
                    Line(depth, flag);
                    if (i.Condition is "CLD" or "SED") binary = i.Condition == "CLD";
                    break;
                case Operation.Assign when graphics && local && i.Source is { Kind: OperandKind.Memory } vicInput && NativeVic.Read(vicInput.Value) is string vicRead:
                    Line(depth, $"{d} = {vicRead};"); NZ(d!); break;
                case Operation.Assign when timing && local && i.Source is { Kind: OperandKind.Memory } input && NativeTiming.Read(input.Value) is string inputRead:
                    if (input.Value == 0xD011 && !graphics) return false;
                    Line(depth, $"{d} = {inputRead};"); NZ(d!); break;
                case Operation.Assign when timing && s != null && i.Destination is { Kind: OperandKind.Memory } timer && NativeTiming.Write(timer.Value, s) is string timingCommand:
                    if (timer.Value == 0xD011)
                    {
                        if (!graphics) return false;
                        Line(depth, $"graphics.SetDisplayControl({s});");
                    }
                    Line(depth, timingCommand); break;
                case Operation.Assign when graphics && s != null && i.Destination is { Kind: OperandKind.Memory } vic && vic.Value != 0xD011 && NativeVic.Write(vic.Value, s) is string command:
                    Line(depth, command); break;
                case Operation.Assign when audio && s != null && i.Destination is { Kind: OperandKind.Memory } sid && NativeSid.Write(sid.Value, s) is string audioCommand:
                    Line(depth, audioCommand); break;
                case Operation.Assign when s != null && i.Destination is { Kind: OperandKind.IndexedMemory, Name: "x" or "y" } indexed && ((audio && NativeSid.Write(indexed.Value, s) != null) || (graphics && NativeVic.Write(indexed.Value, s) != null)):
                    Line(depth, $"switch (0x{indexed.Value:X4} + {indexed.Name})"); Line(depth, "{");
                    for (int register = indexed.Value; register < indexed.Value + 256; register++)
                    {
                        string? mapped = (audio ? NativeSid.Write(register, s) : null) ?? (graphics ? NativeVic.Write(register, s) : null);
                        if (register == 0xD011) mapped = timing && graphics ? $"graphics.SetDisplayControl({s}); timing.SetRasterCompareHigh({s});" : null;
                        if (mapped != null) Line(depth + 1, $"case 0x{register:X4}: {mapped} break;");
                    }
                    Line(depth + 1, "default: throw new System.NotSupportedException(\"Indexed hardware register outside supported range.\");");
                    Line(depth, "}"); break;
                case Operation.Assign when timed && writable && s != null && i.Destination?.Kind is OperandKind.IndexedIndirect or OperandKind.IndirectIndexed:
                    Line(depth, $"timing.WriteMapped(ram, {d![4..^1].Replace("CheckedWrite(", "CheckedMappedWrite(")}, {s});"); break;
                case Operation.Assign when writable && s != null && GuardIndexed(i):
                    Line(depth, $"ram[CheckedIndexedWrite(0x{i.Destination!.Value:X4} + {i.Destination.Name})] = {s};"); break;
                case Operation.Assign when writable && s != null:
                    Line(depth, $"{d} = {s};"); if (local) NZ(d!); break;
                case Operation.Add or Operation.Subtract or Operation.And or Operation.Or or Operation.Xor when writable && s != null:
                    string op = i.Operation switch { Operation.Add => "+", Operation.Subtract => "-", Operation.And => "&", Operation.Or => "|", _ => "^" };
                    Line(depth, $"{d} = unchecked((byte)({d} {op} {s}));"); NZ(d!); break;
                case Operation.Shift when writable:
                    Line(depth, "{");
                    Line(depth + 1, $"int oldValue = {d};");
                    string shifted = i.Condition switch { "ASL" => "oldValue << 1", "LSR" => "oldValue >> 1", "ROL" => "(oldValue << 1) | (carry ? 1 : 0)", "ROR" => "(oldValue >> 1) | (carry ? 128 : 0)", _ => throw new InvalidOperationException("Unknown shift") };
                    Line(depth + 1, $"{d} = unchecked((byte)({shifted}));");
                    Line(depth + 1, $"carry = (oldValue & {(i.Condition is "ASL" or "ROL" ? 128 : 1)}) != 0;");
                    Line(depth, "}"); NZ(d!); break;
                case Operation.BitTest when s != null:
                    Line(depth, "{");
                    Line(depth + 1, $"int bits = {s};");
                    Line(depth + 1, "zero = (a & bits) == 0;");
                    Line(depth + 1, "negative = (bits & 128) != 0;");
                    Line(depth + 1, "overflow = (bits & 64) != 0;");
                    Line(depth, "}"); break;
                case Operation.Compare when local && s != null:
                    Line(depth, $"carry = {d} >= {s};"); NZ($"unchecked((byte)({d} - {s}))"); break;
                case Operation.AddCarry or Operation.SubtractCarry when d == "a" && s != null:
                    bool add = i.Operation == Operation.AddCarry;
                    Line(depth, "{");
                    Line(depth + 1, $"int operand = {s};");
                    Line(depth + 1, "int c = carry ? 1 : 0;");
                    Line(depth + 1, add ? "int result = a + operand + c;" : "int result = a - operand - (1 - c);");
                    Line(depth + 1, "int binaryResult = result, flagsResult = result;");
                    Line(depth + 1, add ? "carry = result > 255;" : "carry = result >= 0;");
                    Line(depth + 1, "if (decimalMode)"); Line(depth + 1, "{");
                    if (add)
                    {
                        Line(depth + 2, "int low = (a & 15) + (operand & 15) + c;");
                        Line(depth + 2, "if (low >= 10) low = ((low + 6) & 15) + 16;");
                        Line(depth + 2, "flagsResult = (a & 240) + (operand & 240) + low;");
                        Line(depth + 2, "result = flagsResult >= 160 ? flagsResult + 96 : flagsResult;");
                        Line(depth + 2, "carry = result > 255;");
                    }
                    else
                    {
                        Line(depth + 2, "int low = (a & 15) - (operand & 15) - (1 - c);");
                        Line(depth + 2, "int high = (a >> 4) - (operand >> 4);");
                        Line(depth + 2, "if (low < 0) { low -= 6; high--; }");
                        Line(depth + 2, "if (high < 0) high -= 6;");
                        Line(depth + 2, "result = (high << 4) | (low & 15);");
                    }
                    Line(depth + 1, "}");
                    Line(depth + 1, add ? "overflow = ((~(a ^ operand) & (a ^ flagsResult)) & 128) != 0;" : "overflow = (((a ^ operand) & (a ^ flagsResult)) & 128) != 0;");
                    Line(depth + 1, "zero = (binaryResult & 255) == 0;");
                    Line(depth + 1, "negative = (flagsResult & 128) != 0;");
                    Line(depth + 1, "a = unchecked((byte)result);"); Line(depth, "}"); break;
                case Operation.Jump when i.Target.HasValue:
                    if (i.Condition == "IndirectJump")
                    {
                        if (!memory || i.Source is not { Kind: OperandKind.Memory } pointer) return false;
                        int low = pointer.Value, high = (low & 0xFF00) | ((low + 1) & 255);
                        bool Ordinary(int n) => n is >= 2 and < 256 or >= 512 and < 0xA000 or >= 0xC000 and < 0xD000;
                        if (!Ordinary(low) || !Ordinary(high)) return false;
                        Line(depth, $"if ((ram[0x{low:X4}] | (ram[0x{high:X4}] << 8)) != 0x{i.Target.Value:X4}) throw new System.NotSupportedException(\"Unobserved indirect jump destination.\");");
                    }
                    if (timed) Line(depth, "timing.EndInstruction();");
                    return Emit(i.Target.Value, depth, path, binary, stop, activeHeader, exit);
                case Operation.Branch when i.Target.HasValue:
                    string? condition = Condition(i);
                    if (condition == null) return false;
                    if (timed) Line(depth, "timing.EndInstruction();");
                    Line(depth, $"if ({condition})"); Line(depth, "{");
                    if (!Emit(i.Target.Value, depth + 1, new(path), binary, stop, activeHeader, exit)) return false;
                    Line(depth, "}"); Line(depth, "else"); Line(depth, "{");
                    if (!Emit(next, depth + 1, new(path), binary, stop, activeHeader, exit)) return false;
                    Line(depth, "}"); return true;
                default: rejection?.Invoke($"${i.Address:X4}: unsupported operand or operation ({i.Assembly})."); return false;
            }
            if (timed && i.Operation != Operation.Call) Line(depth, "timing.EndInstruction();");
            return Emit(next, depth, path, binary, stop, activeHeader, exit);
        }
        Line(0, "public static class NativeRoutines"); Line(0, "{");
        Line(1, $"public static ({(resumable ? "int pc, " : "")}byte a, byte x, byte y, bool carry, bool zero, bool negative, bool overflow, bool decimalMode) {(resumable ? "Resume" : "Routine")}_{instructions[0].Address:X4}({(resumable ? "int pc, " : "")}{(memory ? "byte[] ram, " : "")}{(graphics ? "INativeGraphics graphics, " : "")}{(audio ? "INativeAudio audio, " : "")}{(timing ? "INativeTiming timing, " : "")}byte a, byte x, byte y, bool carry, bool zero, bool negative, bool overflow, bool decimalMode)");
        Line(1, "{");
        if (labels || latches.Count > 0) Line(2, "int loopBudget = 65536;");
        if (stack && !partial) Line(2, "var saved = new byte[256];");
        if (memory) Line(2, "if (ram.Length < 0x10000) throw new System.ArgumentException(\"RAM buffer too small.\");");
        if (memory && instructions.Any(i => i.Source?.Kind is OperandKind.ZeroPageIndexed or OperandKind.IndexedIndirect or OperandKind.IndirectIndexed || i.Destination?.Kind is OperandKind.ZeroPageIndexed or OperandKind.IndexedIndirect or OperandKind.IndirectIndexed))
        {
            Line(2, timed ? "int CheckedRam(int address) => timing.ResolveRamAddress(address, false);" : "static int CheckedRam(int address) => address is >= 2 and < 256 or >= 512 and < 0xA000 or >= 0xC000 and < 0xD000 ? address : throw new System.NotSupportedException($\"Dynamic read outside ordinary RAM: ${address:X4}.\");");
            if (instructions.Any(i => i.Destination?.Kind is OperandKind.IndexedIndirect or OperandKind.IndirectIndexed))
            {
                Line(2, timed ? "int CheckedWrite(int address)" : "static int CheckedWrite(int address)"); Line(2, "{");
                Line(3, timed ? "timing.ResolveRamAddress(address, true);" : "CheckedRam(address);");
                if (sharedProtection) Line(3, "EnsureWritableCodeAddress(address); ");
                else
                    foreach (var group in codeBytes.OrderBy(a => a).GroupBy(a => a >> 8))
                        Line(3, $"if (address is {string.Join(" or ", group.Select(a => $"0x{a:X4}"))}) throw new System.NotSupportedException(\"Dynamic write to reconstructed code.\");");
                Line(3, "return address;"); Line(2, "}");
                if (timed)
                {
                    Line(2, "int CheckedMappedWrite(int address)"); Line(2, "{");
                    if (sharedProtection) Line(3, "EnsureWritableCodeAddress(address); ");
                    else
                        foreach (var group in codeBytes.OrderBy(a => a).GroupBy(a => a >> 8))
                            Line(3, $"if (address is {string.Join(" or ", group.Select(a => $"0x{a:X4}"))}) throw new System.NotSupportedException(\"Dynamic write to reconstructed code.\");");
                    Line(3, "return address;"); Line(2, "}");
                }
            }
            if (instructions.Any(i => i.Source?.Kind is OperandKind.IndexedIndirect or OperandKind.IndirectIndexed || i.Destination?.Kind is OperandKind.IndexedIndirect or OperandKind.IndirectIndexed))
                Line(2, "int ReadPointer(int address) => ram[CheckedRam(address)] | (ram[CheckedRam((address + 1) & 255)] << 8);");
        }
        if (instructions.Any(GuardIndexed))
        {
            Line(2, "int CheckedIndexedWrite(int address)"); Line(2, "{");
            if (sharedProtection) Line(3, "EnsureWritableCodeAddress(address); ");
            else
                foreach (var group in codeBytes.OrderBy(a => a).GroupBy(a => a >> 8))
                    Line(3, $"if (address is {string.Join(" or ", group.Select(a => $"0x{a:X4}"))}) throw new System.NotSupportedException(\"Indexed write to reconstructed code.\");");
            Line(3, "return timing.ResolveRamAddress(address, true);"); Line(2, "}");
        }
        if (labels)
        {
            if (resumable)
            {
                Line(2, "switch (pc)"); Line(2, "{");
                foreach (var instruction in instructions) Line(3, $"case 0x{instruction.Address:X4}: goto L_{instruction.Address:X4};");
                Line(3, "default: throw new System.NotSupportedException($\"Unknown continuation ${pc:X4}.\");"); Line(2, "}");
            }
            foreach (var instruction in instructions)
            {
                if (!Emit(instruction.Address, 2, new(), emitLabel: true)) return null;
                if (resumable) Line(2, "}");
            }
        }
        else if (!Emit(instructions[0].Address, 2, new()))
        {
            if (linked && memory) return TryGenerate(instructions, linked, memory, graphics, audio, timing, protectedCode, bankedRam, rejection, labels: true, interrupt: interrupt, sharedProtection: sharedProtection);
            return null;
        }
        Line(1, "}"); Line(0, "}"); return code.ToString();
    }
}
