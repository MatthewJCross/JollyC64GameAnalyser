using System.IO;

namespace JollyC64GameAnalyser.Core.Export;

public sealed record SidWrite(long Cycle, int Register, byte Value);

public sealed class SidCapture
{
    public const int Clock = 985248;
    public byte[] Initial { get; }
    public List<SidWrite> Writes { get; } = [];
    public long Duration { get; set; }

    public SidCapture(byte[] initial) => Initial = (byte[])initial.Clone();

    // Approximate oscillator renderer: not a cycle-accurate SID emulator.
    public void SaveWave(string path)
    {
        const int rate = 44100;
        int count = checked((int)(Duration * rate / Clock));
        if (count <= 0 || count > rate * 300) throw new InvalidOperationException("Capture must be between one sample and five minutes.");
        byte[] regs = (byte[])Initial.Clone();
        double[] phase = new double[3];
        double[] envelope = new double[3];
        bool[] releasing = new bool[3];
        bool[] gates = new bool[3];
        var random = new Random(1);
        int next = 0;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8);
        writer.Write(36 + count * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(count * 2);
        double[] attack = [2,8,16,24,38,56,68,80,100,250,500,800,1000,3000,5000,8000];
        double[] decay = [6,24,48,72,114,168,204,240,300,750,1500,2400,3000,9000,15000,24000];
        for (int i = 0; i < count; i++)
        {
            while (next < Writes.Count && Writes[next].Cycle <= (long)i * Clock / rate)
            {
                var change = Writes[next++];
                regs[change.Register] = change.Value;
            }
            double mix = 0;
            for (int v = 0; v < 3; v++)
            {
                int b = v * 7;
                int control = regs[b + 4];
                bool gate = (control & 1) != 0;
                if (gate && !gates[v]) releasing[v] = false;
                gates[v] = gate;
                double sustain = (regs[b + 6] >> 4) / 15.0;
                if (!gate) envelope[v] = Math.Max(0, envelope[v] - 1000 / (rate * decay[regs[b + 6] & 15]));
                else if (!releasing[v])
                {
                    envelope[v] = Math.Min(1, envelope[v] + 1000 / (rate * attack[regs[b + 5] >> 4]));
                    if (envelope[v] >= 1) releasing[v] = true;
                }
                else envelope[v] = Math.Max(sustain, envelope[v] - 1000 / (rate * decay[regs[b + 5] & 15]));
                phase[v] = (phase[v] + (regs[b] | regs[b + 1] << 8) * (double)Clock / (16777216.0 * rate)) % 1;
                double p = phase[v];
                double sample = 0;
                if ((control & 128) != 0) sample = random.NextDouble() * 2 - 1;
                else if ((control & 64) != 0) sample = p < (regs[b + 2] | (regs[b + 3] & 15) << 8) / 4096.0 ? 1 : -1;
                else if ((control & 32) != 0) sample = 2 * p - 1;
                else if ((control & 16) != 0) sample = 1 - 4 * Math.Abs(p - .5);
                if ((control & 8) == 0) mix += sample * envelope[v];
            }
            writer.Write((short)Math.Clamp(mix / 3 * (regs[24] & 15) / 15 * 30000, -32768, 32767));
        }
    }
}
