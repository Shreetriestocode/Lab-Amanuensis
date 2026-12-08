using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

sealed class Terminology
{
    static readonly string[] BuiltIn =
    {
        "mass photography\tmass photometry", "spider in\tspidroin", "why two f\tY2F",
        "micro leaders\tmicroliters", "micro liters\tmicroliters", "milli leaders\tmilliliters",
        "milli grams\tmilligrams", "micro grams\tmicrograms", "p h\tpH",
        "sodium clothes ride\tsodium chloride", "sodium floor eyed\tsodium fluoride"
    };

    static readonly Dictionary<string, string> UnitSymbols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        { "microliter", "µL" }, { "microlitre", "µL" }, { "milliliter", "mL" }, { "millilitre", "mL" },
        { "microgram", "µg" }, { "milligram", "mg" }, { "nanometer", "nm" }, { "nanometre", "nm" }
    };
    static readonly Regex Measurement = new Regex(@"(?<![\w.,+−-])(?<number>[+−-]?[0-9]+(?:[.,][0-9]+)?)\s+(?<unit>"
        + String.Join("|", UnitSymbols.Keys.Select(Regex.Escape)) + @")s?\b", RegexOptions.IgnoreCase);

    readonly string personal;
    readonly Dictionary<string, string> rules = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> additions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public Terminology(string folder)
    {
        personal = Path.Combine(folder, "hands-free-terms.tsv");
        AddLines(rules, BuiltIn);
        ReadRules(rules, Path.Combine(folder, "terms.tsv"));
        ReadRules(additions, personal);
        foreach (var pair in additions) rules[pair.Key] = pair.Value;
    }

    public sealed class Suggestion
    {
        public readonly int Start;
        public readonly string Original, Replacement;

        public Suggestion(int start, string original, string replacement)
        { Start = start; Original = original; Replacement = replacement; }

        public override string ToString() { return Original + "  →  " + Replacement; }
    }

    public IEnumerable<Suggestion> Find(string text)
    {
        foreach (var rule in rules)
        {
            string pattern = @"(?<![\p{L}\p{N}_])" + Regex.Escape(rule.Key) + @"(?![\p{L}\p{N}_])";
            foreach (Match match in Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                if (match.Value != rule.Value) yield return new Suggestion(match.Index, match.Value, rule.Value);
        }
        foreach (Match match in Measurement.Matches(text))
        {
            string replacement = match.Groups["number"].Value + " " + UnitSymbols[match.Groups["unit"].Value];
            yield return new Suggestion(match.Index, match.Value, replacement);
        }
    }

    public void Teach(string original, string replacement)
    {
        if (String.IsNullOrWhiteSpace(original) || String.IsNullOrWhiteSpace(replacement)
            || original.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0 || replacement.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0)
            throw new ArgumentException("Enter two phrases on single lines.");
        original = original.Trim();
        replacement = replacement.Trim();
        if (original == replacement) throw new ArgumentException("Enter a different suggested spelling.");

        var next = new Dictionary<string, string>(additions, StringComparer.OrdinalIgnoreCase);
        next[original] = replacement;
        Directory.CreateDirectory(Path.GetDirectoryName(personal));
        string temporary = personal + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(temporary, next.Select(pair => pair.Key + "\t" + pair.Value));
            if (File.Exists(personal)) File.Replace(temporary, personal, null);
            else File.Move(temporary, personal);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        additions[original] = replacement;
        rules[original] = replacement;
    }

    static void ReadRules(Dictionary<string, string> target, string path)
    {
        try { if (File.Exists(path)) AddLines(target, File.ReadLines(path)); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static void AddLines(Dictionary<string, string> target, IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            var parts = line.Split('\t');
            if (parts.Length == 2 && !String.IsNullOrWhiteSpace(parts[0]) && !String.IsNullOrWhiteSpace(parts[1]))
                target[parts[0].Trim()] = parts[1].Trim();
        }
    }
}
