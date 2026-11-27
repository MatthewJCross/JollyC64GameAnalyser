namespace JollyC64GameAnalyser.Models.Analysis;
public sealed record AnalysisHit(int Address, string Kind, string Detail)
{
    public string Location => $"${Address:X4}";
}
public sealed record Annotation(ushort Address, string Label, string Kind, string Note)
{
    public string Location => $"${Address:X4}";
}
public sealed record AnalysisSession(int Version, byte[] Memory, Annotation[] Annotations);
