using JollyC64GameAnalyser.Core.CPU;
namespace JollyC64GameAnalyser.Core.Tracing;
public sealed class RuntimeTrace
{
    public Dictionary<ushort, byte[]> ObservedInstructions { get; } = new();
    public HashSet<ushort> AmbiguousInstructions { get; } = new();
    public long[] Reads {get;} = new long[65536];
    public long[] Writes {get;} = new long[65536];
    public long[] Executions {get;} = new long[65536];
    public bool[] Code {get;} = new bool[65536];
    public bool[] ModifiedCode {get;} = new bool[65536];
    public byte[] Baseline {get;}
    public Dictionary<(ushort Pc, ushort Address, string Kind),long> References {get;} = new();
    public Queue<string> Recent {get;} = new();
    public long DroppedReferences {get;
        private set;}
    public Dictionary<(ushort Pc,string PcBank,ushort Address,string Bank,string Kind),long> BankReferences {get;}=new();
    string pcBank="RAM";
    ushort pc;
     bool active;
    public RuntimeTrace(byte[] memory) => Baseline=(byte[])memory.Clone();
    public void Begin(ushort address, byte[] memory, Func<ushort,byte>? peek=null,string bank="RAM")
    {
        pc=address;
         pcBank=bank;
         active=true;
         Executions[pc]++;
        byte opcode=peek?.Invoke(pc)??memory[pc];
        var op=InstructionSet.Instructions[opcode];
        if (bank == "RAM")
        {
            var bytes = new byte[op.Size];
            for (int i = 0; i < bytes.Length; i++)
            {
                ushort location = unchecked((ushort)(pc + i));
                bytes[i] = peek?.Invoke(location) ?? memory[location];
            }
            if (ObservedInstructions.TryGetValue(pc, out var previous))
            {
                if (!previous.AsSpan().SequenceEqual(bytes)) AmbiguousInstructions.Add(pc);
            }
            else ObservedInstructions.Add(pc, bytes);
        }
        else AmbiguousInstructions.Add(pc);
        for(int i=0;i<op.Size;i++) Code[unchecked((ushort)(pc+i))]=true;
        if(Recent.Count>=4096)Recent.Dequeue();
        Recent.Enqueue($"{pc:X4},{opcode:X2},{op.Mnemonic}");
    }
    public void End(ushort next, bool call) { if(call) Add(next,"Call");
         active=false; }
    public void Access(ushort address,bool write,bool changed=false,string bank="RAM")
    {
        if(!active)return;
        if(write){Writes[address]++;
            if(changed&&Code[address])ModifiedCode[address]=true;}else Reads[address]++;
        string kind=write?"Write":"Read";
         Add(address,kind);
        var key=(pc,pcBank,address,bank,kind);
        if(BankReferences.TryGetValue(key,out long count))BankReferences[key]=count+1;
        else if(BankReferences.Count<250000)BankReferences.Add(key,1);
    }
    void Add(ushort address,string kind)
    {
        var key=(pc,address,kind);
        if(References.TryGetValue(key,out long n))References[key]=n+1;
        else if(References.Count<250000)References.Add(key,1);
        else DroppedReferences++;
    }
}
