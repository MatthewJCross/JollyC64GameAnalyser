using JollyC64GameAnalyser.Core.Bus;
using JollyC64GameAnalyser.Core.CPU;
namespace JollyC64GameAnalyser.Core.Unpacking;
public static class ExecutableUnpacker
{
    public static ushort DetectEntry(byte[] memory, int start, int length)
    {
        // Recognise a BASIC SYS token in the first linked BASIC line.
        int end = start + length;
        if (start == 0x801 && length >= 6)
        {
            int next = memory[start] | memory[start+1] << 8;
            if (next > start+4 && next <= end)
                for (int i=start+4; i<next && memory[i]!=0; i++)
                    if (memory[i]==0x9e)
                    {
                        int j=i+1;
                 while(j<next && memory[j]==32) j++;
                        int first=j, value=0;
                        while(j<next && memory[j]>=48 && memory[j]<=57)
                        { value=value*10+memory[j++]-48;
                     if(value>65535) break; }
                        if(j>first && value<=65535) return (ushort)value;
                    }
        }
        return (ushort)start;
    }
    public static string Run(Cpu6502 cpu, AnalysisBus bus, int limit, ushort? stop, CancellationToken token)
    {
        for(int i=0;i<limit;i++)
        {
            if(token.IsCancellationRequested) return $"Cancelled after {i:N0} instructions";
            if(cpu.PC==stop) return $"Stop address reached after {i:N0} instructions";
            if(cpu.IsHalted) return $"CPU halted after {i:N0} instructions";
            bus.Execute(cpu);
        }
        return cpu.PC==stop ? "Stop address reached at instruction limit" : "Instruction limit reached; unpacking not confirmed";
    }
    public static string Compare(byte[] before, byte[] after)
    {
        var lines=new List<string>();
         int count=0;
        for(int i=0;i<65536;i++)
        {
            if(before[i]==after[i]) continue;
            int start=i;
             while(i+1<65536 && before[i+1]!=after[i+1]) i++;
            count+=i-start+1;
            if(lines.Count<2048) lines.Add($"${start:X4}–${i:X4}  {i-start+1:N0} bytes");
        }
        return $"{count:N0} changed bytes (net differences)\n"+string.Join(Environment.NewLine,lines)+(lines.Count==2048?"\nRange display capped at 2048.":"");
    }
}
