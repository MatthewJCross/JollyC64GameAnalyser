using System.IO;
using System.Text;
using JollyC64GameAnalyser.Core.Disk;
using JollyC64GameAnalyser.Core.Tape;
using JollyC64GameAnalyser.Models.Disk;
namespace JollyC64GameAnalyser.Core.Media;
public static class MediaFactory
{
    public static IProgramContainer Open(string path)
    {
        var b=File.ReadAllBytes(path);
         var ext=Path.GetExtension(path).ToLowerInvariant();
        bool Magic(string s)=>b.AsSpan().StartsWith(Encoding.ASCII.GetBytes(s));
        if(Magic("C64 tape image") || Magic("C64S tape image")) return new T64TapeImage(b);
        if(Magic("C64File\0")) return new SingleProgram(Path.GetFileNameWithoutExtension(path),b.Length>=28?b[26..]:throw new InvalidDataException("Truncated P00."));
        if(Magic("C64 CARTRIDGE   ")) throw new NotSupportedException("CRT requires cartridge banking; not supported yet.");
        if(Magic("C64-TAPE-RAW")) throw new NotSupportedException("TAP requires pulse decoding; not supported yet.");
        return ext switch { ".prg"=>new SingleProgram(Path.GetFileName(path),b), ".t64"=>new T64TapeImage(b), ".d64"=>new D64DiskImage(b), ".d71"=>new ExtendedDisk(b,false), ".d81"=>new ExtendedDisk(b,true), _=>b.Length switch {349696 or 351062=>new ExtendedDisk(b,false),819200 or 822400=>new ExtendedDisk(b,true),174848 or 175531 or 196608 or 197376 or 205312 or 206114=>new D64DiskImage(b),_=>throw new InvalidDataException("Unknown media format.")} };
    }
    private sealed class SingleProgram(string name,byte[] data):IProgramContainer
    {
        public List<DiskEntry> Directory()=>[new(name,0,0,(data.Length+253)/254,2)];
        public byte[] Extract(DiskEntry entry)=>data.Length>=2?data.ToArray():throw new InvalidDataException("Missing load address.");
    }
}
