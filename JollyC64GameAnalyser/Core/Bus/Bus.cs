namespace JollyC64GameAnalyser.Core.Bus
{
    public interface IBus
    {
        byte Read(ushort address);
        void Write(ushort address, byte value);
    }
}
