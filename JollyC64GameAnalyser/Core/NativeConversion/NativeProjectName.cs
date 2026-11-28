using System.IO;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

namespace JollyC64GameAnalyser.Core.NativeConversion;

public static class NativeProjectName
{
    public static bool IsValid(string name) => name.Length is > 0 and <= 80 &&
        Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$") && SyntaxFacts.IsValidIdentifier(name) &&
        SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None &&
        !Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase);

    public static string Suggest(string original)
    {
        string name = Regex.Replace(Path.GetFileNameWithoutExtension(original), @"\s*\(\d+\)$", "");
        name = string.Concat(Regex.Matches(name, "[A-Za-z0-9]+").Cast<Match>().Select(m => char.ToUpperInvariant(m.Value[0]) + m.Value[1..].ToLowerInvariant()));
        return "Jolly2D" + (name.Length == 0 ? "Game" : name[..Math.Min(name.Length, 73)]);
    }
}
