namespace JollyC64GameAnalyser.Models.Disk;
public sealed record DiskEntry(string Name,int Track,int Sector,int Blocks,int Type) { public override string ToString()=> $"{Name}   ({Blocks} blocks, type {Type})"; }
