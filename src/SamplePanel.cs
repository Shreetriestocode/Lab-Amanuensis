using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Collections.Generic;

sealed partial class App
{
    List<SampleBook> tables = new List<SampleBook> { new SampleBook() };
    readonly List<TabPage> tableTabs = new List<TabPage>();
    readonly Dictionary<SampleBook, string> rememberedSamples = new Dictionary<SampleBook, string>();
    int currentTable;
    SampleBook samples { get { return tables[currentTable]; } }
    string selectedSample;
    bool loadingSample, switchingViews;
    readonly TabControl views = new TabControl { Dock = DockStyle.Fill };
    readonly TabPage notebookTab = new TabPage("Notebook");
    TabPage sampleTab { get { return tableTabs[currentTable]; } }
    TableLayoutPanel sampleLayout;
    readonly ComboBox formats = new ComboBox { Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly Label sampleStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    readonly TextBox sampleName = new TextBox { Dock = DockStyle.Fill, Enabled = false };
    readonly TextBox description = SampleField(), sampleObservation = SampleField(), reading = SampleField();
    readonly CheckBox flagged = new CheckBox { Text = "Flag for follow-up", Dock = DockStyle.Fill };
    readonly DataGridView sampleGrid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, VirtualMode = true,
        AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, MultiSelect = false,
        SelectionMode = DataGridViewSelectionMode.CellSelect, RowHeadersWidth = 44, BackgroundColor = Color.White,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize };

    static TextBox SampleField()
    { return new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Enabled = false }; }

    Control RecordViews()
    {
        var notebook = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(10) };
        Row(notebook, Caption("Experiment title", 11), 26);
        Row(notebook, title, 56);
        Row(notebook, Caption("Content", 11), 29);
        Row(notebook, observations, 0);
        notebookTab.Controls.Add(notebook);

        sampleLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(8) };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var clear = new Button { Text = "Select notebook", AutoSize = true };
        var open = new Button { Text = "Open record…", AutoSize = true };
        var add = new Button { Text = "Create table", AutoSize = true };
        var addSample = new Button { Text = "Add sample", AutoSize = true };
        actions.Controls.AddRange(new Control[] { formats, add, addSample, clear, open });
        Row(sampleLayout, actions, 37);
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 59));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 41));
        split.Controls.Add(sampleGrid, 0, 0);
        var details = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(8, 0, 0, 0) };
        Row(details, sampleStatus, 26);
        Row(details, Caption("Sample name", 10), 23);
        Row(details, sampleName, 32);
        Row(details, Caption("Description / mixture", 10), 23);
        Row(details, description, 0);
        Row(details, Caption("Observation", 10), 23);
        Row(details, sampleObservation, 0);
        Row(details, Caption("Reading/value", 10), 23);
        Row(details, reading, 0);
        Row(details, flagged, 28);
        split.Controls.Add(details, 1, 0);
        Row(sampleLayout, split, 0);
        views.TabPages.Add(notebookTab);
        ResetTables(tables);
        views.Selecting += (sender, args) =>
        {
            if (!switchingViews && session.Active != Section.None && views.SelectedTab != args.TabPage)
            {
                args.Cancel = true;
                ShowStatus("Say Stop recording before changing tabs.");
            }
        };
        views.SelectedIndexChanged += delegate
        {
            if (switchingViews) return;
            int index = tableTabs.IndexOf(views.SelectedTab);
            if (index >= 0 && index != currentTable) LoadTable(index);
            ShowStatus();
        };

        formats.Items.AddRange(SampleLayout.All);
        formats.SelectedItem = samples.Layout;
        formats.SelectedIndexChanged += delegate
        {
            if (loadingSample) return;
            var layout = formats.SelectedItem as SampleLayout;
            if (layout == null) return;
            if (session.Active == Section.None && !processing && samples.ChangeLayout(layout))
            {
                ShowSample(null);
                BuildSampleGrid();
                if (File.Exists(path)) Changed();
            }
            else
            {
                loadingSample = true;
                formats.SelectedItem = samples.Layout;
                loadingSample = false;
                ShowStatus(samples.HasEntries ? "This table already contains samples. Create a new table to use another layout."
                    : "Stop recording before changing the sample layout.");
            }
        };
        clear.Click += delegate { MoveToNotebook(); };
        open.Click += delegate { OpenRecord(); };
        add.Click += delegate { CreateTable(); };
        addSample.Click += delegate { CreateSampleEntry(); };
        sampleGrid.CellValueNeeded += (sender, args) =>
        {
            string address = GridAddress(args.ColumnIndex, args.RowIndex);
            if (address == null) return;
            var entry = samples.Get(address);
            if (!samples.Layout.IsPlate && args.ColumnIndex > 0)
            {
                args.Value = SampleFieldValue(entry, args.ColumnIndex);
                return;
            }
            bool physicalSlot = samples.Layout.IsPlate && args.RowIndex < samples.Layout.Rows;
            string label = entry == null || physicalSlot ? address : entry.DisplayName(address);
            args.Value = label + (entry == null ? "" : entry.Flagged ? " ⚑" : entry.HasContent ? " •" : "");
        };
        sampleGrid.CellClick += (sender, args) =>
        {
            if (args.ColumnIndex < 0 || args.RowIndex < 0) return;
            string address = GridAddress(args.ColumnIndex, args.RowIndex);
            if (address != null) SelectSample(address);
        };
        sampleGrid.RowPostPaint += (sender, args) => TextRenderer.DrawText(args.Graphics,
            samples.Layout.IsPlate && args.RowIndex >= samples.Layout.Rows ? "+" : (args.RowIndex + 1).ToString(), Font,
            new Rectangle(args.RowBounds.Left, args.RowBounds.Top, sampleGrid.RowHeadersWidth - 4, args.RowBounds.Height),
            ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        sampleName.TextChanged += delegate { StoreSample(); };
        description.TextChanged += delegate { StoreSample(); };
        sampleObservation.TextChanged += delegate { StoreSample(); };
        reading.TextChanged += delegate { StoreSample(); };
        flagged.CheckedChanged += delegate { StoreSample(); };
        sampleName.MouseClick += delegate { SelectSection(Section.SampleName); };
        description.MouseClick += delegate { SelectSection(Section.Description); };
        sampleObservation.MouseClick += delegate { SelectSection(Section.SampleObservation); };
        reading.MouseClick += delegate { SelectSection(Section.Value); };
        return views;
    }

    void ResetTables(List<SampleBook> books)
    {
        switchingViews = true;
        views.SelectedTab = notebookTab;
        if (sampleLayout.Parent != null) sampleLayout.Parent.Controls.Remove(sampleLayout);
        foreach (var tab in tableTabs) { views.TabPages.Remove(tab); tab.Dispose(); }
        tableTabs.Clear();
        rememberedSamples.Clear();
        tables = books;
        currentTable = 0;
        foreach (var unused in tables) AddTableTab();
        switchingViews = false;
        LoadTable(0);
    }

    void AddTableTab()
    {
        var tab = new TabPage("Sample table " + (tableTabs.Count + 1));
        tableTabs.Add(tab);
        views.TabPages.Add(tab);
    }

    void LoadTable(int index)
    {
        currentTable = index;
        sampleTab.Controls.Add(sampleLayout);
        loadingSample = true;
        formats.SelectedItem = samples.Layout;
        loadingSample = false;
        BuildSampleGrid();
        string address;
        rememberedSamples.TryGetValue(samples, out address);
        ShowSample(address);
    }

    void ShowView(TabPage tab)
    {
        switchingViews = true;
        views.SelectedTab = tab;
        switchingViews = false;
    }

    bool MoveToNotebook()
    {
        if (session.Active != Section.None) { ShowStatus("Say Stop recording before moving to the notebook."); return false; }
        ShowView(notebookTab);
        ShowStatus();
        return true;
    }

    bool MoveToTable(int number)
    {
        if (session.Active != Section.None) { ShowStatus("Say Stop recording before changing tables."); return false; }
        if (number < 1 || number > tables.Count) { ShowStatus("That sample table does not exist. Say Create new table to add one."); return false; }
        if (currentTable != number - 1) LoadTable(number - 1);
        ShowView(sampleTab);
        ShowStatus();
        return true;
    }

    bool CreateTable()
    {
        if (session.Active != Section.None) { ShowStatus("Say Stop recording before creating a table."); return false; }
        if (path == null) { ShowStatus("Select a folder before creating a table."); return false; }
        tables.Add(new SampleBook());
        AddTableTab();
        MoveToTable(tables.Count);
        Changed();
        return Save();
    }

    bool CreateSampleEntry()
    {
        if (session.Active != Section.None) { ShowStatus("Say Stop recording before adding a sample entry."); return false; }
        if (path == null) { ShowStatus("Select a folder before adding a sample entry."); return false; }
        if (views.SelectedTab == notebookTab) { ShowStatus("Move to a sample table before adding an entry."); return false; }
        string address = samples.CreateEntry();
        if (address == null) { ShowStatus("This table has reached its row limit. Create a new table to continue."); return false; }
        sampleGrid.RowCount = samples.RowCount;
        SelectSample(address);
        Changed();
        return Save();
    }

    void BuildSampleGrid()
    {
        sampleGrid.Columns.Clear();
        if (samples.Layout.IsPlate)
            for (int i = 0; i < samples.Layout.Columns; i++)
                sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "sample" + i, HeaderText = samples.Layout.Column(i),
                    SortMode = DataGridViewColumnSortMode.NotSortable, Width = 62 });
        else
            foreach (string field in new[] { "Sample name", "Description", "Observation", "Reading/value" })
                sampleGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = field, MinimumWidth = 82,
                    AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, SortMode = DataGridViewColumnSortMode.NotSortable });
        sampleGrid.RowCount = samples.RowCount;
        sampleGrid.ClearSelection();
    }

    string GridAddress(int column, int row)
    { return samples.AddressAt(samples.Layout.IsPlate ? column : 0, row); }

    static string SampleFieldValue(SampleEntry entry, int column)
    {
        if (entry == null) return "";
        switch (column)
        {
            case 1: return entry.Description;
            case 2: return entry.Observation;
            case 3: return entry.Value;
            default: return "";
        }
    }

    bool SelectSample(string address)
    {
        if (session.Active != Section.None)
        {
            ShowStatus("Say Stop recording before changing samples.");
            return false;
        }
        int column, row;
        if (address != null && (!samples.Locate(address, out column, out row) || row >= samples.RowCount))
        {
            ShowStatus("That sample entry does not exist in this table. Say Create new sample entry to add a row.");
            return false;
        }
        ShowSample(address);
        ShowView(address == null ? notebookTab : sampleTab);
        ShowStatus();
        return true;
    }

    void ShowSample(string address)
    {
        selectedSample = address;
        if (address == null) rememberedSamples.Remove(samples);
        else rememberedSamples[samples] = address;
        var entry = samples.Get(address) ?? new SampleEntry();
        loadingSample = true;
        sampleName.Text = entry.Name;
        description.Text = entry.Description;
        sampleObservation.Text = entry.Observation;
        reading.Text = entry.Value;
        flagged.Checked = entry.Flagged;
        loadingSample = false;
        sampleName.Enabled = description.Enabled = sampleObservation.Enabled = reading.Enabled = flagged.Enabled = address != null;
        sampleStatus.Text = address == null ? "Select a sample" : "Sample " + address;
        sampleGrid.ClearSelection();
        int column, row;
        if (address != null && samples.Locate(address, out column, out row) && row < sampleGrid.RowCount)
        {
            sampleGrid.CurrentCell = sampleGrid[column, row];
            sampleGrid.CurrentCell.Selected = true;
        }
        UpdateReviewButton();
    }

    void StoreSample()
    {
        if (selectedSample == null || loadingSample) return;
        samples.Set(selectedSample, new SampleEntry { Name = sampleName.Text, Description = description.Text, Observation = sampleObservation.Text,
            Value = reading.Text, Flagged = flagged.Checked });
        int column, row;
        if (samples.Locate(selectedSample, out column, out row)) sampleGrid.InvalidateRow(row);
        Changed();
    }

    void OpenRecord()
    {
        if (processing || session.Active != Section.None) { ShowStatus("Stop recording before opening another record."); return; }
        if (dirty && !Save()) return;
        bool wasListening = recorder != null;
        if (wasListening) Disarm();
        using (var picker = new OpenFileDialog { Title = "Open a Lab Amanuensis record", Filter = "Word document|*.docx",
            InitialDirectory = path == null ? "" : Path.GetDirectoryName(path) })
        {
            if (picker.ShowDialog(this) == DialogResult.OK)
            {
                try
                {
                    string savedTitle, savedObservations;
                    var loaded = Notes.LoadTables(picker.FileName, out savedTitle, out savedObservations);
                    path = picker.FileName;
                    ResetTables(loaded);
                    title.Text = savedTitle;
                    observations.Text = savedObservations;
                    autosave.Stop();
                    dirty = false;
                    ShowView(notebookTab);
                    if (wasListening) Arm(); else ShowStatus();
                    return;
                }
                catch (Exception error) { if (wasListening) Arm(); ShowStatus(error.Message); return; }
            }
        }
        if (wasListening) Arm();
    }

    TextBox Target(Section section)
    {
        switch (section)
        {
            case Section.Title: return title;
            case Section.Content: return observations;
            case Section.Description: return description;
            case Section.SampleObservation: return sampleObservation;
            case Section.Value: return reading;
            case Section.SampleName: return sampleName;
            default: return null;
        }
    }
}

sealed class InputMeter : Control
{
    double level, offset;
    bool ready;

    public InputMeter()
    {
        DoubleBuffered = true;
        AccessibleName = "Microphone level and calibrated noise offset";
    }

    public static double Decibels(double rms) { return 20 * Math.Log10(Math.Max(1, rms) / 32768); }

    public void Set(double current, double baseline, bool calibrated)
    {
        level = current;
        offset = baseline;
        ready = calibrated;
        AccessibleDescription = ready ? "Noise offset " + Decibels(offset).ToString("0") + " dBFS" : "Noise offset pending";
        Invalidate();
    }

    int Position(double rms, int width)
    { return (int)Math.Round(width * Math.Max(0, Math.Min(1, (Decibels(rms) + 90) / 90))); }

    protected override void OnPaint(PaintEventArgs args)
    {
        base.OnPaint(args);
        int width = Math.Max(1, ClientSize.Width - 2), y = Math.Max(0, (ClientSize.Height - 13) / 2);
        args.Graphics.FillRectangle(Brushes.Gainsboro, 0, y, width, 13);
        if (level > 0)
            using (var green = new SolidBrush(Color.FromArgb(50, 165, 88)))
                args.Graphics.FillRectangle(green, 0, y, Position(level, width), 13);
        if (ready)
        {
            int marker = Math.Max(1, Math.Min(width - 1, Position(offset, width)));
            using (var dark = new Pen(Color.FromArgb(0, 76, 45), 3))
                args.Graphics.DrawLine(dark, marker, y - 3, marker, y + 16);
        }
    }
}
