using System;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using System.Linq;
using System.Collections.Generic;

static class Notes
{
    static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    public static void Save(string path, string title, string observations, SampleBook samples = null)
    { SaveTables(path, title, observations, samples == null ? null : new[] { samples }); }

    public static void SaveTables(string path, string title, string observations, IList<SampleBook> tables)
    {
        var body = new XElement(Word + "body");
        AddSection(body, "Experiment title", title);
        AddSection(body, "Content", observations);
        for (int index = 0; tables != null && index < tables.Count; index++)
        {
            var samples = tables[index];
            AddHeading(body, "Sample table " + (index + 1));
            var borderNames = new[] { "top", "left", "bottom", "right", "insideH", "insideV" };
            var table = new XElement(Word + "tbl", new XElement(Word + "tblPr", new XElement(Word + "tblW",
                new XAttribute(Word + "w", "0"), new XAttribute(Word + "type", "auto")),
                new XElement(Word + "tblBorders", borderNames.Select(name => new XElement(Word + name,
                    new XAttribute(Word + "val", "single"), new XAttribute(Word + "sz", "4"), new XAttribute(Word + "color", "B6C9C1"))))),
                new XElement(Word + "tblGrid", Enumerable.Range(0, 5).Select(i => new XElement(Word + "gridCol",
                    new XAttribute(Word + "w", i == 4 ? 900 : i == 0 ? 1650 : 2100)))),
                TableRow(true, "Sample name", "Description / mixture", "Observation", "Reading/value", "Flag"));
            foreach (var item in samples.Entries)
                table.Add(TableRow(false, item.Value.DisplayName(item.Key), item.Value.Description, item.Value.Observation,
                    item.Value.Value, item.Value.Flagged ? "Flagged" : ""));
            body.Add(table);
        }

        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                Write(zip, "[Content_Types].xml", "<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'><Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/><Default Extension='xml' ContentType='application/xml'/><Override PartName='/word/document.xml' ContentType='application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml'/></Types>");
                Write(zip, "_rels/.rels", "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='rId1' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument' Target='word/document.xml'/></Relationships>");
                Write(zip, "word/document.xml", new XElement(Word + "document", body).ToString());
                if (tables != null)
                {
                    Write(zip, "word/_rels/document.xml.rels", "<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'><Relationship Id='labNotes' Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml' Target='../customXml/lab-notes.xml'/></Relationships>");
                    Write(zip, "customXml/lab-notes.xml", new XElement("lab-notebook", new XAttribute("version", "2"),
                        new XElement("title", title), new XElement("observations", observations),
                        tables.Select(samples => samples.Serialize("", ""))).ToString());
                }
            }
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public static SampleBook Load(string path, out string title, out string observations)
    { return LoadTables(path, out title, out observations)[0]; }

    public static List<SampleBook> LoadTables(string path, out string title, out string observations)
    {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            var entry = zip.GetEntry("customXml/lab-notes.xml");
            if (entry == null) return new List<SampleBook> { LoadNotebook(zip, out title, out observations) };
            if (entry.Length > 64 * 1024 * 1024) throw new InvalidOperationException("The Lab Amanuensis record is too large to open.");
            using (var data = entry.Open())
            {
                var root = XElement.Load(data);
                if (root.Name == "lab-notes") return new List<SampleBook> { SampleBook.Read(root, out title, out observations) };
                if (root.Name != "lab-notebook" || (string)root.Attribute("version") != "2")
                    throw new InvalidOperationException("Unknown Lab Amanuensis record version.");
                title = SampleBook.ReadText(root.Element("title"));
                observations = SampleBook.ReadText(root.Element("observations"));
                var books = new List<SampleBook>();
                foreach (var element in root.Elements("lab-notes"))
                {
                    string unusedTitle, unusedNotes;
                    books.Add(SampleBook.Read(element, out unusedTitle, out unusedNotes));
                }
                if (books.Count == 0) books.Add(new SampleBook());
                return books;
            }
        }
    }

    static SampleBook LoadNotebook(ZipArchive zip, out string title, out string observations)
    {
        var entry = zip.GetEntry("word/document.xml");
        if (entry == null || entry.Length > 64 * 1024 * 1024)
            throw new InvalidOperationException("Choose a Word record saved by Lab Amanuensis.");
        using (var data = entry.Open())
        {
            var root = XElement.Load(data);
            var body = root.Element(Word + "body");
            if (body == null) throw new InvalidOperationException("This Word record has no notebook.");
            var paragraphs = body.Elements(Word + "p").ToArray();
            var values = paragraphs.Select(p => String.Concat(p.Descendants(Word + "t").Select(t => t.Value))).ToArray();
            int second = Array.FindIndex(paragraphs, p => p.Descendants(Word + "b").Any() && (p.Value == "Content" || p.Value == "Observations"));
            if (values.Length == 0 || values[0] != "Experiment title" || second <= 0 || body.Elements(Word + "tbl").Any())
                throw new InvalidOperationException("Choose a Word record saved by Lab Amanuensis.");
            title = String.Join(Environment.NewLine, values.Skip(1).Take(second - 1));
            observations = String.Join(Environment.NewLine, values.Skip(second + 1));
            return new SampleBook();
        }
    }

    static XElement TableRow(bool heading, params string[] cells)
    {
        return new XElement(Word + "tr", heading ? new XElement(Word + "trPr", new XElement(Word + "tblHeader")) : null,
            cells.Select(text => new XElement(Word + "tc",
            text.Replace("\r", "").Split('\n').Select(line => new XElement(Word + "p", new XElement(Word + "r",
                heading ? new XElement(Word + "rPr", new XElement(Word + "b")) : null,
                new XElement(Word + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), line)))))));
    }

    static void AddHeading(XElement body, string name)
    {
        body.Add(new XElement(Word + "p", new XElement(Word + "r",
            new XElement(Word + "rPr", new XElement(Word + "b")), new XElement(Word + "t", name))));
    }

    static void AddSection(XElement body, string name, string content)
    {
        AddHeading(body, name);
        foreach (string line in content.Replace("\r", "").Split('\n'))
            body.Add(new XElement(Word + "p", new XElement(Word + "r",
                new XElement(Word + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), line))));
    }

    static void Write(ZipArchive zip, string name, string content)
    {
        using (var writer = new StreamWriter(zip.CreateEntry(name).Open())) writer.Write(content);
    }
}
