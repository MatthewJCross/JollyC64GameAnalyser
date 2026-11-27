using JollyC64GameAnalyser.Core.CPU;
using JollyC64GameAnalyser.Core.Export;
using JollyC64GameAnalyser.Core.Tracing;

string root = Path.GetFullPath(args[0]);
Directory.CreateDirectory(Path.Combine(root, "Game"));
var memory = new byte[65536];
var trace = new RuntimeTrace(memory);
foreach (var op in InstructionSet.Instructions)
{
    ushort pc = (ushort)(0x4000 + op.Opcode * 4);
    memory[pc] = op.Opcode;
    memory[pc + 1] = 0xFF;
    memory[pc + 2] = 0x20;
    trace.Begin(pc, memory);
    trace.End(pc, false);
}
CodeTranslation.Write(root, "DifferentialGenerated", trace);
