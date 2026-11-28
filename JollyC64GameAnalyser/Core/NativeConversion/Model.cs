namespace JollyC64GameAnalyser.Core.NativeConversion;

public enum Operation { Assign, Add, Subtract, And, Or, Xor, Compare, Jump, Branch, Call, Return, NoOperation, AddCarry, SubtractCarry, SetFlag, Shift, BitTest, Stack, Unsupported }
public enum OperandKind { Constant, Local, Memory, IndexedMemory, ZeroPageIndexed, IndexedIndirect, IndirectIndexed }
public sealed record Operand(OperandKind Kind, int Value = 0, string Name = "", int Width = 8);
public sealed record Instruction(int Address, int Size, Operation Operation, Operand? Destination, Operand? Source, string Assembly, int? Target = null, string Condition = "", string Diagnostic = "");
public sealed record BasicBlock(int Address, IReadOnlyList<Instruction> Instructions, IReadOnlyList<int> Successors);
public sealed record ConversionResult(string Assembly, string Intermediate, string CSharp, string Diagnostics, bool Complete);
