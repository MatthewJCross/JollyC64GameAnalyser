namespace JollyC64GameAnalyser.Models.Disassembly;
public sealed record DisassemblyLine(ushort Address,string Bytes,string Mnemonic,string Operand,int Cycles,ushort? Target,bool IsCurrent)
{
    public string Location=>$"${Address:X4}";
    public string Assembly=>$"{Location}  {Bytes,-8} {Mnemonic,-4} {Operand,-12} ; {Cycles} base cycles";
}
