using JollyC64GameAnalyser.Models.Disk;
namespace JollyC64GameAnalyser.Core.Media;
public interface IProgramContainer
{
    List<DiskEntry> Directory();
    byte[] Extract(DiskEntry entry);
}
