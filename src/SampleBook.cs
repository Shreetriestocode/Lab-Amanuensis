using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

sealed class SampleLayout
{
    public const int EntryLimit = 100000;
    public static readonly SampleLayout[] All = {
        new SampleLayout("table", "Sample table", 1, EntryLimit), new SampleLayout("flask", "T-flask", 1, EntryLimit),
        new SampleLayout("6", "6-well plate", 2, 3), new SampleLayout("12", "12-well plate", 3, 4),
        new SampleLayout("24", "24-well plate", 4, 6), new SampleLayout("48", "48-well plate", 6, 8),
        new SampleLayout("96", "96-well plate", 8, 12), new SampleLayout("384", "384-well plate", 16, 24),
        new SampleLayout("1536", "1536-well plate", 32, 48)
    };

    public readonly string Key, Name;
    public readonly int Columns, Rows;
    public bool IsPlate { get { return Columns > 1; } }

    SampleLayout(string key, string name, int columns, int rows)
    { Key = key; Name = name; Columns = columns; Rows = rows; }

    public string Column(int column)
    {
        if (!IsPlate) return "Sample name";
        return column < 26 ? ((char)('A' + column)).ToString() : "A" + (char)('A' + column - 26);
    }

    public string At(int column, int row)
    {
        return (IsPlate ? Column(column) : Key == "flask" ? "F" : "") + (row + 1).ToString(CultureInfo.InvariantCulture);
    }

    public bool Locate(string address, out int column, out int row)
    {
        column = row = -1;
        var match = Regex.Match(address ?? "", @"^([A-Z]*)([1-9][0-9]{0,5})$");
        if (!match.Success) return false;
        row = Int32.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) - 1;
        string letters = match.Groups[1].Value;
        if (!IsPlate) column = letters == (Key == "flask" ? "F" : "") ? 0 : -1;
        else for (int i = 0; i < Columns; i++) if (Column(i) == letters) { column = i; break; }
        return column >= 0 && row >= 0 && row < Rows;
    }

    public override string ToString() { return Name; }
}

sealed class SampleEntry
{
    public string Name = "", Description = "", Observation = "", Value = "";
    public bool Flagged, Allocated;
    public bool HasContent { get { return !String.IsNullOrWhiteSpace(Name) || Description.Length != 0 || Observation.Length != 0 || Value.Length != 0 || Flagged; } }
    public bool IsEmpty { get { return !Allocated && !HasContent; } }

    public string DisplayName(string address)
    { return String.IsNullOrWhiteSpace(Name) ? address : Name.Trim() + " [" + address + "]"; }
}

sealed class SampleBook
{
    const int InitialRows = 3;
    readonly Dictionary<string, SampleEntry> records = new Dictionary<string, SampleEntry>();
    public SampleLayout Layout { get; private set; }
    public int RowCount { get; private set; }
    public bool HasEntries { get { return records.Values.Any(e => !e.IsEmpty); } }
    public IEnumerable<KeyValuePair<string, SampleEntry>> Entries
    { get { return records.Where(item => !item.Value.IsEmpty).OrderBy(item => SortOrder(item.Key)); } }

    public SampleBook() { Layout = SampleLayout.All[0]; RowCount = InitialRows; }

    public bool ChangeLayout(SampleLayout layout)
    {
        if (Layout == layout) return true;
        if (HasEntries) return false;
        records.Clear();
        Layout = layout;
        RowCount = layout.IsPlate ? layout.Rows : InitialRows;
        return true;
    }

    public SampleEntry Get(string address)
    {
        SampleEntry result;
        return address != null && records.TryGetValue(address, out result) ? result : null;
    }

    public void Set(string address, SampleEntry entry)
    {
        int column, row;
        if (!Locate(address, out column, out row)) throw new ArgumentException("Invalid sample address.");
        var previous = Get(address);
        if (previous != null && previous.Allocated) entry.Allocated = true;
        if (entry.IsEmpty) records.Remove(address);
        else
        {
            records[address] = entry;
            RowCount = Math.Max(RowCount, row + 1);
        }
    }

    public string CreateEntry()
    {
        int count = Layout.IsPlate ? RowCount - Layout.Rows : RowCount;
        if (count >= SampleLayout.EntryLimit) return null;
        string address = AddressAt(0, RowCount);
        Set(address, new SampleEntry { Allocated = true });
        return address;
    }

    public string AddressAt(int column, int row)
    {
        if (!Layout.IsPlate || row < Layout.Rows) return Layout.At(column, row);
        // Additional entries have numeric IDs, leaving physical plate addresses intact.
        return column == 0 ? (row - Layout.Rows + 1).ToString(CultureInfo.InvariantCulture) : null;
    }

    public bool Locate(string address, out int column, out int row)
    {
        if (Layout.Locate(address, out column, out row)) return true;
        int number;
        if (Layout.IsPlate && Int32.TryParse(address, NumberStyles.None, CultureInfo.InvariantCulture, out number)
            && number > 0 && number <= SampleLayout.EntryLimit && address == number.ToString(CultureInfo.InvariantCulture))
        {
            column = 0;
            row = Layout.Rows + number - 1;
            return true;
        }
        return false;
    }

    int SortOrder(string address)
    {
        int column, row;
        Locate(address, out column, out row);
        return row * Layout.Columns + column;
    }

    public XElement Serialize(string title, string observations)
    {
        return new XElement("lab-notes", new XAttribute("version", "1"), new XAttribute("layout", Layout.Key),
            new XElement("title", title), new XElement("observations", observations), Entries.Select(item =>
                new XElement("sample", new XAttribute("id", item.Key), new XAttribute("flagged", item.Value.Flagged),
                    item.Value.Allocated ? new XAttribute("allocated", true) : null,
                    new XElement("name", item.Value.Name),
                    new XElement("description", item.Value.Description), new XElement("observation", item.Value.Observation),
                    new XElement("value", item.Value.Value))));
    }

    public static SampleBook Read(XElement root, out string title, out string observations)
    {
        if (root == null || root.Name != "lab-notes" || (string)root.Attribute("version") != "1")
            throw new InvalidOperationException("This document does not contain a supported Lab Amanuensis record.");
        var layout = SampleLayout.All.FirstOrDefault(item => item.Key == (string)root.Attribute("layout"));
        if (layout == null) throw new InvalidOperationException("Unknown sample layout.");
        var book = new SampleBook();
        book.ChangeLayout(layout);
        title = ReadText(root.Element("title"));
        observations = ReadText(root.Element("observations"));
        foreach (var entry in root.Elements("sample"))
            book.Set((string)entry.Attribute("id"), new SampleEntry { Flagged = (bool?)entry.Attribute("flagged") ?? false,
                Allocated = (bool?)entry.Attribute("allocated") ?? false,
                Name = ReadText(entry.Element("name")), Description = ReadText(entry.Element("description")), Observation = ReadText(entry.Element("observation")),
                Value = ReadText(entry.Element("value")) });
        return book;
    }

    internal static string ReadText(XElement element)
    { return ((string)element ?? "").Replace("\r\n", "\n").Replace("\n", Environment.NewLine); }
}

static class SampleSpeech
{
    static readonly string[] Units = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
        "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen" };
    static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };
    static readonly string[] LetterSounds = { "ay", "bee", "see", "dee", "ee", "eff", "gee", "aitch", "eye", "jay", "kay", "ell", "em",
        "en", "oh", "pee", "cue", "are", "ess", "tee", "you", "vee", "double u", "ex", "why", "zee" };

    public static bool IsSelection(string phrase)
    { return Regex.IsMatch(phrase, @"^(?:select|go to|move to) (?:sample|flask) (?!table\b)\S"); }

    public static string Address(string phrase, SampleLayout layout)
    {
        var selection = Regex.Match(phrase, @"^(?:select|go to|move to) (sample|flask) (?:entry )?(.+)$");
        if (!selection.Success) return null;
        string raw = Regex.Replace(selection.Groups[2].Value, @"\b([a-z])\.(?=\s|[0-9])", "$1");
        if (selection.Groups[1].Value == "flask" && layout.Key != "flask") return null;
        var typed = Regex.Match(raw, @"^([a-z]{0,2})\s*[- ]?\s*([1-9][0-9]{0,5})$");
        if (typed.Success)
        {
            string letters = typed.Groups[1].Value.ToUpperInvariant();
            return (letters.Length == 0 && layout.Key == "flask" ? "F" : letters) + typed.Groups[2].Value;
        }

        int entryNumber = Number(raw);
        if (entryNumber > 0) return (layout.Key == "flask" ? "F" : "") + entryNumber.ToString(CultureInfo.InvariantCulture);
        if (!layout.IsPlate) return null;

        for (int i = 0; i < layout.Columns; i++)
        {
            string column = layout.Column(i).ToLowerInvariant();
            var forms = new[] { column, i < LetterSounds.Length ? LetterSounds[i] : String.Join(" ", column.ToCharArray()),
                column == "b" ? "be" : column == "c" ? "sea" : column == "q" ? "queue" : column == "t" ? "tea" : column };
            foreach (string form in forms)
            {
                if (!raw.StartsWith(form + " ", StringComparison.Ordinal)) continue;
                int number = Number(raw.Substring(form.Length + 1));
                if (number > 0) return column.ToUpperInvariant() + number.ToString(CultureInfo.InvariantCulture);
            }
        }
        return null;
    }

    public static int Number(string text)
    {
        switch (text)
        {
            case "won": return 1;
            case "to": case "too": return 2;
            case "for": return 4;
            case "ate": return 8;
        }
        int numeric;
        if (Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out numeric)) return numeric;
        string[] words = text.Replace('-', ' ').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 1) return Math.Max(Array.IndexOf(Units, words[0]), Array.IndexOf(Tens, words[0]) * 10);
        if (words.Length != 2) return -1;
        int tens = Array.IndexOf(Tens, words[0]);
        int rest = Array.IndexOf(Units, words[1]);
        return tens >= 2 && rest >= 1 && rest <= 9 ? tens * 10 + rest : -1;
    }
}
