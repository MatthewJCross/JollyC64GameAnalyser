using System.IO;
using System.Buffers.Binary;
namespace JollyC64GameAnalyser.Core.Media;
public static class RawMedia
{
    public static byte[] Cartridge(byte[] b)
    {
        if(b.Length<64||!b.AsSpan(0,16).SequenceEqual("C64 CARTRIDGE   "u8))throw new InvalidDataException("Truncated CRT header.");
        int p=checked((int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(16)));
        if(p<64||p>b.Length||BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(22))!=0)throw new NotSupportedException("Only normal CRT cartridges supported.");
        var ram=new byte[65536];
         var used=new bool[65536];
        while(p<b.Length){if(b.Length-p<16||!b.AsSpan(p,4).SequenceEqual("CHIP"u8))throw new InvalidDataException("Invalid CHIP packet.");
            int len=checked((int)BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(p+4)));
            int bank=BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p+10));
            int addr=BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p+12));
            int size=BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(p+14));
            if(bank!=0||len<16+size||len>b.Length-p||size>65536-addr)throw new InvalidDataException("Unsupported CHIP packet.");
            for(int i=0;i<size;i++){if(used[addr+i])throw new InvalidDataException("Overlapping CHIP packets.");
                used[addr+i]=true;
                ram[addr+i]=b[p+16+i];}p+=len;}
        return ram;
    }
    public static IEnumerable<int> TapePulses(byte[] b)
    {
        ValidateTape(b);
        return DecodePulses(b);
    }
    private static void ValidateTape(byte[] b)
    {
        if(b.Length<20||!b.AsSpan(0,12).SequenceEqual("C64-TAPE-RAW"u8)||b[12]>1)throw new InvalidDataException("Expected TAP version 0 or 1.");
        int size=checked((int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(16)));
        if(size!=b.Length-20)throw new InvalidDataException("TAP length mismatch.");
    }
    private static IEnumerable<int> DecodePulses(byte[] b)
    {
        for(int p=20;p<b.Length;p++){int v=b[p];
            if(v!=0){yield return v*8;
                continue;}if(b[12]==0){yield return 2048;
                continue;}if(b.Length-p<4)throw new InvalidDataException("Truncated TAP pulse.");
            yield return b[p+1]|b[p+2]<<8|b[p+3]<<16;
            p+=3;}
    }
}
