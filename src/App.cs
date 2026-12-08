using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed partial class App : Form
{
    readonly Label status = new Label { Dock = DockStyle.Fill, ForeColor = Color.FromArgb(0, 104, 94) };
    readonly Label destination = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
    readonly TextBox title = new TextBox { Dock = DockStyle.Fill, Multiline = true };
    readonly TextBox observations = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical };
    readonly Button microphone = new Button { Text = "Mic on", AutoSize = true, Enabled = false };
    readonly Button handy = new Button { Text = "Connect Handy", AutoSize = true };
    readonly Button save = new Button { Text = "Save now", AutoSize = true, Enabled = false };
    readonly Button review = new Button { Text = "Review terms", AutoSize = true };
    readonly Button calibrate = new Button { Text = "Calibrate noise", Dock = DockStyle.Fill, Enabled = false };
    sealed class InputWork
    {
        public byte[] Audio;
        public Section Section;
        public int VoiceStep = -1;
    }

    readonly Queue<InputWork> pending = new Queue<InputWork>();
    readonly Dictionary<uint, VoiceProfile> checkedInputs = new Dictionary<uint, VoiceProfile>();
    readonly Session session = new Session();
    readonly Timer autosave = new Timer { Interval = 500 };
    readonly Timer meterTimer = new Timer { Interval = 100 };
    readonly ComboBox inputs = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly InputMeter meter = new InputMeter { Dock = DockStyle.Fill };
    readonly Label inputStatus = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    static readonly string HandySetting = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LabAmanuensis", "handy-path.txt");
    static readonly string MicrophoneSetting = Path.Combine(Path.GetDirectoryName(HandySetting), "microphone.txt");
    readonly Terminology terms = new Terminology(Path.GetDirectoryName(HandySetting));
    Recorder recorder;
    Recognition speech;
    string path;
    bool processing, dirty, restartingInput, confirmingClose;
    readonly bool audible;
    DateTime armedAt;
    DateTime voicePromptAt;
    int voiceStep = -1;
    byte[] firstVoiceClip;
    VoiceProfile voiceProfile;

    public App(bool audible = true)
    {
        this.audible = audible;
        Text = "Lab Amanuensis — Hands-free 0.9";
        Font = new Font("Segoe UI", 11);
        BackColor = Color.FromArgb(245, 249, 248);
        ForeColor = Color.FromArgb(26, 48, 49);
        ClientSize = new Size(980, 720);
        MinimumSize = new Size(735, 690);
        StartPosition = FormStartPosition.CenterScreen;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(22) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Row(layout, Caption("Lab Amanuensis", 24), 54);
        Row(layout, status, 30);
        Row(layout, destination, 30);
        Row(layout, MicrophoneLayout(), 63);
        Row(layout, RecordViews(), 0);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var folder = new Button { Text = "New record…", AutoSize = true };
        folder.Click += delegate { ChooseFolder(); };
        microphone.Click += delegate { if (recorder == null) Arm(); else Disarm(); };
        handy.Click += delegate { ConnectHandy(); };
        save.Click += delegate { Save(force: true); };
        review.Click += delegate { ReviewTerms(); };
        buttons.Controls.AddRange(new Control[] { folder, microphone, handy, save, review });
        Row(layout, buttons, 40);
        Row(layout, CommandGuide(), 105);
        Controls.Add(layout);

        title.TextChanged += delegate { Changed(); };
        observations.TextChanged += delegate { Changed(); };
        title.MouseClick += delegate { SelectSection(Section.Title); };
        observations.MouseClick += delegate { SelectSection(Section.Content); };
        autosave.Tick += delegate { autosave.Stop(); Save(); };
        meterTimer.Tick += delegate { UpdateMeter(); };
        meterTimer.Start();
        Shown += delegate { ChooseFolder(); };
        FormClosing += HandleClosing;
        ShowStatus();
    }

    static Control CommandGuide()
    {
        var guide = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3,
            Padding = new Padding(7, 3, 7, 3), BackColor = Color.FromArgb(233, 242, 238) };
        guide.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
        guide.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        AddCommandGroup(guide, 0, 22, "Notebook", "Start title  ·  Start content");
        AddCommandGroup(guide, 1, 49, "Sample tables", "Create new table  ·  Create new sample entry  ·  Select sample 3\n"
            + "Start sample name  ·  Start description  ·  Start observation  ·  Start readings  ·  Flag sample");
        AddCommandGroup(guide, 2, 22, "Common", "Move to notebook  ·  Move to sample table 1  ·  Next line  ·  Stop recording");
        return guide;
    }

    static void AddCommandGroup(TableLayoutPanel guide, int row, int height, string title, string text)
    {
        guide.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        guide.Controls.Add(Caption(title, 9), 0, row);
        guide.Controls.Add(new Label { Dock = DockStyle.Fill, Text = text, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 9), Margin = new Padding(2, 0, 2, 0) }, 1, row);
    }

    static Label Caption(string text, float size)
    {
        return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", size, FontStyle.Bold) };
    }

    void HandleClosing(object sender, FormClosingEventArgs args)
    {
        if (confirmingClose)
        {
            args.Cancel = true;
            return;
        }
        if (recorder != null && session.Active != Section.None)
        {
            recorder.FinishPhrase();
            if (processing)
            {
                args.Cancel = true;
                ShowStatus("Finishing transcription. Close again after it completes.");
                return;
            }
        }

        autosave.Stop();
        confirmingClose = true;
        try
        {
            args.Cancel = !ConfirmUnsavedChanges(() => MessageBox.Show(this, "Save your changes before closing?", Text,
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button3), SaveBeforeClosing);
            if (!args.Cancel) { Disarm(); autosave.Dispose(); meterTimer.Dispose(); }
        }
        finally
        {
            confirmingClose = false;
            if (args.Cancel && dirty && path != null) autosave.Start();
        }
    }

    bool ConfirmUnsavedChanges(Func<DialogResult> prompt, Func<bool> write)
    {
        if (!dirty) return true;
        var answer = prompt();
        return answer == DialogResult.No || (answer == DialogResult.Yes && write());
    }

    bool SaveBeforeClosing()
    {
        if (path == null)
        {
            using (var picker = new SaveFileDialog { Title = "Save Lab Amanuensis notes", Filter = "Word document|*.docx",
                FileName = NewRecordName(), DefaultExt = "docx", AddExtension = true })
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return false;
                path = picker.FileName;
            }
            if (Save()) return true;
            path = null;
            return false;
        }
        return Save();
    }

    static void Row(TableLayoutPanel layout, Control control, int height)
    {
        int row = layout.RowCount++;
        layout.RowStyles.Add(new RowStyle(height == 0 ? SizeType.Percent : SizeType.Absolute, height == 0 ? 100 : height));
        layout.Controls.Add(control, 0, row);
    }

    Control MicrophoneLayout()
    {
        var strip = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2 };
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 104));
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        strip.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
        strip.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
        strip.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        strip.Controls.Add(new Label { Text = "Microphone", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        strip.Controls.Add(inputs, 1, 0);
        strip.Controls.Add(meter, 2, 0);
        strip.Controls.Add(calibrate, 3, 0);
        strip.Controls.Add(inputStatus, 1, 1);
        strip.SetColumnSpan(inputStatus, 3);
        calibrate.Click += delegate
        {
            if (voiceStep >= 0 && recorder != null) { CompleteVoiceCheck(null); return; }
            if (recorder == null || processing || session.Active != Section.None) return;
            recorder.Calibrate();
            UpdateMeter();
        };
        foreach (var input in Recorder.Inputs()) inputs.Items.Add(input);
        string savedInput = null;
        try { if (File.Exists(MicrophoneSetting)) savedInput = File.ReadAllText(MicrophoneSetting).Trim(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        var previous = inputs.Items.Cast<Recorder.Input>().FirstOrDefault(input => input.Name == savedInput);
        inputs.SelectedItem = previous ?? inputs.Items[0];
        inputs.SelectedIndexChanged += delegate
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MicrophoneSetting));
                File.WriteAllText(MicrophoneSetting, ((Recorder.Input)inputs.SelectedItem).Name);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (recorder == null) return;
            Disarm();
            restartingInput = processing;
            if (!processing) Arm();
            else ShowStatus("Switching microphones…");
        };
        return strip;
    }

    sealed class TermReview
    {
        public string Label, Snapshot, Address;
        public SampleBook Book;
        public TextBox Field;
        public Terminology.Suggestion Suggestion;

        public override string ToString() { return Label + "  ·  " + Suggestion; }
    }

    void ReviewTerms()
    {
        using (var dialog = new Form { Text = "Review terminology", Font = Font, ClientSize = new Size(620, 346),
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog })
        {
            var list = new ListBox { Left = 16, Top = 42, Width = 586, Height = 118, HorizontalScrollbar = true };
            var message = new Label { Left = 16, Top = 12, Width = 586, Height = 28, AutoEllipsis = true };
            var accept = new Button { Text = "Apply selected", Left = 16, Top = 164, Width = 145, Height = 34 };
            var dismiss = new Button { Text = "Keep original", Left = 171, Top = 164, Width = 136, Height = 34 };
            var from = new TextBox { Left = 16, Top = 234, Width = 279, MaxLength = 120 };
            var to = new TextBox { Left = 320, Top = 234, Width = 282, MaxLength = 120 };
            var teach = new Button { Text = "Save term pair", Left = 16, Top = 282, Width = 154, Height = 36 };
            var close = new Button { Text = "Done", Left = 494, Top = 282, Width = 108, Height = 36, DialogResult = DialogResult.OK };
            dialog.CancelButton = close;
            dialog.Controls.AddRange(new Control[] { message, list, accept, dismiss, from, to, teach, close,
                new Label { Text = "Heard as", Left = 16, Top = 210, AutoSize = true },
                new Label { Text = "Suggest instead", Left = 320, Top = 210, AutoSize = true } });

            Action refresh = delegate
            {
                list.Items.Clear();
                foreach (var field in new[] { title, observations, sampleName, description, sampleObservation, reading })
                {
                    string snapshot = field.Text;
                    foreach (var hint in terms.Find(snapshot).Take(60))
                        list.Items.Add(new TermReview { Label = field == title ? "Title" : field == observations ? "Content" : selectedSample,
                            Field = field, Snapshot = snapshot, Suggestion = hint,
                            Address = field == title || field == observations ? null : selectedSample,
                            Book = field == title || field == observations ? null : samples });
                }
                message.Text = list.Items.Count == 0 ? "No matching terms in the current notes." : "Review suggestions before changing the notes.";
                if (list.Items.Count != 0) list.SelectedIndex = 0;
                else accept.Enabled = dismiss.Enabled = false;
            };
            list.SelectedIndexChanged += delegate { accept.Enabled = dismiss.Enabled = list.SelectedIndex >= 0; };
            accept.Click += delegate
            {
                var item = list.SelectedItem as TermReview;
                if (item == null) return;
                if (item.Field.Text != item.Snapshot || (item.Book != null && (item.Book != samples || item.Address != selectedSample)))
                {
                    refresh();
                    message.Text = "The notes changed. Review the refreshed suggestions.";
                    return;
                }
                item.Field.Select(item.Suggestion.Start, item.Suggestion.Original.Length);
                item.Field.SelectedText = item.Suggestion.Replacement;
                bool saved = Save();
                refresh();
                if (!saved) message.Text = "Change applied on screen. The Word file could not be saved yet.";
            };
            dismiss.Click += delegate
            {
                int index = list.SelectedIndex;
                if (index < 0) return;
                list.Items.RemoveAt(index);
                if (list.Items.Count != 0) list.SelectedIndex = Math.Min(index, list.Items.Count - 1);
                else accept.Enabled = dismiss.Enabled = false;
            };
            teach.Click += delegate
            {
                try
                {
                    terms.Teach(from.Text, to.Text);
                    from.Clear(); to.Clear();
                    refresh();
                    UpdateReviewButton();
                    message.Text = "Term pair saved on this computer.";
                }
                catch (Exception error) { message.Text = error.Message; }
            };
            refresh();
            dialog.ShowDialog(this);
        }
    }

    void ChooseFolder()
    {
        if (recorder != null && session.Active != Section.None)
        {
            ShowStatus("Say Stop recording before changing folders.");
            return;
        }
        if (processing) { ShowStatus("Wait for the current phrase to finish."); return; }
        if (dirty && path != null && !Save()) return;
        bool wasListening = recorder != null;
        if (wasListening) Disarm();
        using (var picker = new FolderBrowserDialog { Description = "Choose where to save Lab Amanuensis notes." })
        {
            if (path != null) picker.SelectedPath = Path.GetDirectoryName(path);
            if (picker.ShowDialog(this) != DialogResult.OK)
            {
                if (wasListening) Arm();
                return;
            }
            string nextPath = Path.Combine(picker.SelectedPath, NewRecordName());
            try
            {
                using (new FileStream(nextPath + ".probe", FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            }
            catch (Exception error) { ShowStatus("Cannot write to the selected folder. " + error.Message); return; }
            if (path != null)
            {
                ResetTables(new List<SampleBook> { new SampleBook() });
                title.Clear(); observations.Clear();
                autosave.Stop();
                dirty = false;
            }
            path = nextPath;
            if (title.TextLength != 0 || observations.TextLength != 0) { dirty = true; Save(); }
            Arm();
        }
    }

    static string NewRecordName()
    { return "Lab notes " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + " " + Guid.NewGuid().ToString("N").Substring(0, 8) + ".docx"; }

    void Changed()
    {
        dirty = true;
        UpdateReviewButton();
        autosave.Stop();
        if (path != null && !confirmingClose) autosave.Start();
    }

    void UpdateReviewButton()
    {
        review.Text = new[] { title, observations, sampleName, description, sampleObservation, reading }.Any(field => terms.Find(field.Text).Any())
            ? "Review terms *" : "Review terms";
    }

    bool Save(bool force = false)
    {
        if (!dirty && !force) return true;
        if (path == null) { ShowStatus("Select a folder to save your notes."); return false; }
        try
        {
            Notes.SaveTables(path, title.Text, observations.Text, tables);
            dirty = false;
            return true;
        }
        catch (Exception error) { ShowStatus("Could not save. Your text is still in the app. " + error.Message); return false; }
    }

    static string FindHandy()
    {
        string saved = File.Exists(HandySetting) ? File.ReadAllText(HandySetting).Trim() : "";
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return new[] { saved, Path.Combine(Application.StartupPath, "Handy", "Handy.exe"),
            Path.Combine(local, "Programs", "Handy", "Handy.exe"), Path.Combine(local, "Handy", "Handy.exe"),
            Path.Combine(programs, "Handy", "Handy.exe") }.FirstOrDefault(File.Exists);
    }

    void ConnectHandy()
    {
        if (recorder != null || processing) return;
        using (var picker = new OpenFileDialog { Title = "Choose the installed Handy executable", Filter = "Handy|Handy.exe" })
        {
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(HandySetting));
                File.WriteAllText(HandySetting, picker.FileName);
                if (path != null) Arm();
                else ShowStatus("Handy selected. Choose an output folder to start.");
            }
            catch (Exception error) { ShowStatus("Could not save the Handy location. " + error.Message); }
        }
    }

    void Arm()
    {
        if (path == null || processing || recorder != null) return;
        try
        {
            speech = new Recognition(FindHandy());
            if (!speech.HasWindows && speech.HandyPath == null)
                throw new InvalidOperationException("Install Windows English desktop speech or connect Handy with an English model.");
            var input = (Recorder.Input)inputs.SelectedItem;
            recorder = new Recorder();
            voiceStep = checkedInputs.TryGetValue(input.Id, out voiceProfile) ? -1 : 0;
            voicePromptAt = default(DateTime);
            recorder.SetVoiceProfile(voiceProfile);
            recorder.Start(input, QueueAudio, error =>
            {
                Disarm();
                ShowStatus("Mic off. " + error);
            });
            armedAt = DateTime.UtcNow;
            ShowStatus();
        }
        catch (Exception error) { Disarm(); ShowStatus("Mic off. " + error.Message); }
    }

    void Disarm()
    {
        if (recorder != null) { recorder.Dispose(); recorder = null; }
        pending.Clear();
        voiceStep = -1;
        firstVoiceClip = null;
        session.Apply(VoiceCommand.Stop);
        ShowStatus();
    }

    void UpdateMeter()
    {
        calibrate.Text = voiceStep >= 0 ? "Skip voice check" : "Calibrate noise";
        calibrate.Enabled = recorder != null && !recorder.Calibrating
            && (voiceStep >= 0 || !processing && session.Active == Section.None);
        if (recorder == null)
        {
            meter.Set(0, 0, false);
            inputStatus.Text = "Microphone off";
            return;
        }

        bool calibrated = !recorder.Calibrating && recorder.HasSignal;
        meter.Set(recorder.Level, recorder.NoiseOffset, calibrated);
        bool waiting = DateTime.UtcNow - armedAt < TimeSpan.FromSeconds(3);
        if (recorder.Calibrating) inputStatus.Text = "Calibrating noise · " + recorder.CalibrationSeconds + " s left. Stay quiet.";
        else if (voiceStep >= 0)
        {
            if (voicePromptAt == default(DateTime)) voicePromptAt = DateTime.UtcNow;
            if (!processing && DateTime.UtcNow - voicePromptAt >= TimeSpan.FromSeconds(60))
            { CompleteVoiceCheck(null); return; }
            inputStatus.Text = processing ? "Checking your phrase…" : "Voice check " + (voiceStep + 1) + " of 2 · Say “"
                + VoiceProfile.Prompts[voiceStep] + "” or “Skip voice check”";
        }
        else if (processing) inputStatus.Text = "Transcribing…";
        else if (waiting) inputStatus.Text = "Checking microphone input…";
        else if (recorder.Frames == 0) inputStatus.Text = "No input buffers. Select another microphone.";
        else if (!recorder.HasSignal || recorder.SilentFrames >= 100) inputStatus.Text = "No signal. Check mute or select another microphone.";
        else if (recorder.Maximum < 16) inputStatus.Text = "Input is very quiet. Check the microphone level.";
        else inputStatus.Text = "Noise offset set · " + InputMeter.Decibels(recorder.NoiseOffset).ToString("0") + " dBFS · green shows live input";
    }

    void SelectSection(Section section)
    {
        if (recorder == null || voiceStep >= 0) return;
        if (section >= Section.Description && selectedSample == null) return;
        if (!processing && session.Active == section) return;
        recorder.FinishPhrase();
        pending.Enqueue(new InputWork { Section = section });
        Drain();
    }

    void QueueAudio(byte[] audio)
    {
        if (confirmingClose) return;
        if (pending.Count >= 16)
        {
            var source = recorder;
            BeginInvoke((MethodInvoker)delegate
            {
                if (recorder != source) return;
                Disarm();
                ShowStatus("Mic off. Transcription fell behind. Review the last entry and turn the mic back on.");
            });
            return;
        }
        pending.Enqueue(new InputWork { Audio = audio, VoiceStep = voiceStep });
        Drain();
    }

    async void Drain()
    {
        if (processing) return;
        processing = true;
        try
        {
            while (recorder != null && pending.Count != 0)
            {
                var item = pending.Dequeue();
                if (item.Audio == null)
                {
                    session.Select(item.Section);
                    ShowStatus();
                    continue;
                }
                if (item.VoiceStep >= 0 && item.VoiceStep != voiceStep) continue;
                bool active = session.Active != Section.None || item.VoiceStep >= 0;
                string text = await Task.Run(() => speech.Hear(item.Audio, active));
                if (recorder == null || IsDisposed) break;
                if (confirmingClose) continue;
                if (item.VoiceStep >= 0)
                {
                    if (item.VoiceStep == voiceStep) CheckVoicePhrase(item.Audio, text);
                }
                else Apply(text);
            }
        }
        catch (Exception error)
        {
            if (!IsDisposed && recorder != null)
            {
                Disarm();
                ShowStatus("Mic off. " + error.Message);
            }
        }
        finally
        {
            processing = false;
            if (!IsDisposed)
            {
                microphone.Enabled = path != null;
                handy.Enabled = recorder == null;
                if (restartingInput)
                {
                    restartingInput = false;
                    Arm();
                }
            }
        }
    }

    void CheckVoicePhrase(byte[] audio, string text)
    {
        if (Session.Normalize(text) == "skip voice check") { CompleteVoiceCheck(null); return; }
        voicePromptAt = DateTime.UtcNow;
        if (!VoiceProfile.MatchesPrompt(voiceStep, text))
        {
            ShowStatus(String.IsNullOrWhiteSpace(text) ? "Try the voice-check phrase again."
                : "Heard “" + text.Trim() + "” · try the voice-check phrase again.");
            return;
        }
        if (voiceStep == 0)
        {
            firstVoiceClip = audio;
            voiceStep = 1;
            ShowStatus("First phrase captured. Read the second phrase.");
            if (audible) SystemSounds.Beep.Play();
        }
        else CompleteVoiceCheck(VoiceProfile.Measure(firstVoiceClip, audio));
    }

    void CompleteVoiceCheck(VoiceProfile profile)
    {
        if (recorder == null) return;
        voiceStep = -1;
        firstVoiceClip = null;
        voiceProfile = profile;
        checkedInputs[((Recorder.Input)inputs.SelectedItem).Id] = profile;
        recorder.SetVoiceProfile(profile);
        ShowStatus(profile == null ? "Voice check skipped · ready for a start command."
            : profile.Pitch > 0 ? "Voice check complete · about " + profile.Pitch.ToString("0") + " Hz · ready for a command."
            : "Voice check complete · pitch was unclear · ready for a command.");
        if (audible) SystemSounds.Asterisk.Play();
    }

    void Apply(string text)
    {
        string phrase = Session.Normalize(text);
        if (phrase == "create new table" || phrase == "create a new table")
        { if (CreateTable() && audible) SystemSounds.Beep.Play(); return; }
        if (phrase == "create new sample entry" || phrase == "create a new sample entry")
        { if (CreateSampleEntry() && audible) SystemSounds.Beep.Play(); return; }
        if (phrase == "select notebook" || Regex.IsMatch(phrase, @"^(?:move|go|switch) to (?:the )?note ?book$"))
        { if (MoveToNotebook() && audible) SystemSounds.Beep.Play(); return; }
        var tableCommand = Regex.Match(phrase, @"^(?:move|go|switch|navigate) to (?:the )?(?:sample )?table(?: number)? (.+)$");
        if (tableCommand.Success)
        {
            if (MoveToTable(SampleSpeech.Number(tableCommand.Groups[1].Value)) && audible) SystemSounds.Beep.Play();
            return;
        }
        if (SampleSpeech.IsSelection(phrase))
        {
            string address = SampleSpeech.Address(phrase, samples.Layout);
            if (address == null) ShowStatus("Say a sample address for the selected layout.");
            else if (SelectSample(address) && audible) SystemSounds.Beep.Play();
            return;
        }
        if (phrase == "flag sample" || phrase == "clear flag")
        {
            if (views.SelectedTab == notebookTab || selectedSample == null || session.Active != Section.None)
                ShowStatus("Stop recording and select a sample before changing its flag.");
            else { flagged.Checked = phrase == "flag sample"; if (Save() && audible) SystemSounds.Asterisk.Play(); }
            return;
        }
        var command = Session.Parse(phrase);
        if (command == VoiceCommand.NextLine)
        {
            var field = Target(session.Active);
            if (field != null && field.Multiline) { field.AppendText(Environment.NewLine); Save(); }
            return;
        }
        if (command >= VoiceCommand.StartDescription && (selectedSample == null || views.SelectedTab == notebookTab))
        {
            ShowStatus("Select a sample before starting that field.");
            return;
        }
        if (command != VoiceCommand.None)
        {
            if (!session.Apply(command))
            {
                if (session.Active != Section.None) ShowStatus("Say Stop recording before starting another section.");
                return;
            }
            if (session.Active == Section.Title || session.Active == Section.Content) ShowView(notebookTab);
            else if (session.Active >= Section.Description) ShowView(sampleTab);
            ShowStatus();
            if (command == VoiceCommand.Stop)
            {
                if (Save() && audible) SystemSounds.Asterisk.Play();
            }
            else if (audible) SystemSounds.Beep.Play();
            return;
        }
        if (String.IsNullOrWhiteSpace(text))
        {
            ShowStatus("No clear speech recognized. Try again after a short pause.");
            return;
        }
        var target = Target(session.Active);
        if (target == null)
        {
            ShowStatus("Heard “" + text.Trim() + "” · say a command shown below.");
            return;
        }
        bool needsSpace = target.TextLength != 0 && !Char.IsWhiteSpace(target.Text[target.TextLength - 1]);
        target.AppendText((needsSpace ? " " : "") + Regex.Replace(text.Trim(), @"\s+", " "));
        ShowStatus();
        Save();
    }

    void ShowStatus(string message = null)
    {
        bool listening = recorder != null;
        string engine = speech != null && speech.HandyPath != null ? "Handy" : "Windows speech";
        string state = !listening ? "Mic off" : session.Active == Section.Title ? "Recording title"
            : session.Active == Section.Content ? "Recording content" : session.Active == Section.Description ? "Recording description"
            : session.Active == Section.SampleObservation ? "Recording observation" : session.Active == Section.Value ? "Recording reading/value"
            : session.Active == Section.SampleName ? "Recording sample name"
            : "Waiting for a start command";
        if (views.SelectedTab != notebookTab && session.Active != Section.Title && session.Active != Section.Content)
            state += "  ·  Sample table " + (currentTable + 1) + (selectedSample == null ? " · Select a sample" : " · " + selectedSample);
        status.Text = message ?? (listening ? state + "  ·  " + engine : state);
        destination.Text = path ?? "Choose an output folder";
        microphone.Text = listening ? "Mic off" : "Mic on";
        microphone.Enabled = path != null && (listening || !processing);
        handy.Enabled = !listening && !processing;
        save.Enabled = path != null;
        title.BackColor = session.Active == Section.Title ? Color.Honeydew : Color.White;
        observations.BackColor = session.Active == Section.Content ? Color.Honeydew : Color.White;
        description.BackColor = session.Active == Section.Description ? Color.Honeydew : Color.White;
        sampleObservation.BackColor = session.Active == Section.SampleObservation ? Color.Honeydew : Color.White;
        reading.BackColor = session.Active == Section.Value ? Color.Honeydew : Color.White;
        sampleName.BackColor = session.Active == Section.SampleName ? Color.Honeydew : Color.White;
    }

    internal static void CheckFieldDictation(string folder)
    {
        using (var app = new App(false))
        {
            app.path = Path.Combine(folder, "field-dictation.docx");
            // Open the same UI routing gate as an armed mic, without using a device.
            app.recorder = new Recorder();
            try
            {
                app.SelectSection(Section.Title);
                app.Apply("Optical alignment");
                app.Apply("Stop recording");
                app.Apply("This must stay out of the document");
                app.SelectSection(Section.Content);
                app.Apply("The indicator is steady.");
                app.Apply("It stayed steady.");
                app.Apply("Next line.");
                app.Apply("Second note.");
                app.Apply("Stop recording");
                app.formats.SelectedItem = SampleLayout.All.Single(layout => layout.Key == "96");
                app.Apply("Select sample B two.");
                app.Apply("Start sample name.");
                app.Apply("Reference A");
                app.Apply("Stop recording");
                app.Apply("Start description.");
                app.Apply("Reference sample");
                app.Apply("Stop recording");
                app.Apply("Start observation.");
                app.Apply("Clear.");
                app.Apply("Stop recording");
                app.Apply("Start readings.");
                app.Apply("0.45");
                app.Apply("Stop recording");
                app.Apply("Flag sample.");
                app.Apply("Select sample C 2.");
                app.Apply("Start readings.");
                app.Apply("1.25");
                app.Apply("Stop recording");
                app.Apply("Select sample B2.");
                if (app.title.Text != "Optical alignment"
                    || app.observations.Text != "The indicator is steady. It stayed steady." + Environment.NewLine + "Second note."
                    || app.selectedSample != "B2" || app.sampleName.Text != "Reference A"
                    || app.description.Text != "Reference sample" || app.sampleObservation.Text != "Clear."
                    || app.reading.Text != "0.45" || !app.flagged.Checked || app.samples.Get("C2").Value != "1.25"
                    || app.dirty || !File.Exists(app.path))
                    throw new InvalidOperationException("Notebook, explicit line break, sample navigation, dictation or Word save failed.");

                app.Apply("Create new table.");
                app.Apply("Start observation.");
                if (app.tables.Count != 2 || app.currentTable != 1 || app.session.Active != Section.None)
                    throw new InvalidOperationException("An empty sample table must ask for a sample, without recording to the notebook.");
                app.Apply("Select sample three.");
                app.Apply("Record description.");
                app.Apply("Independent sample");
                app.Apply("Create new sample entry.");
                if (app.samples.RowCount != 3 || app.selectedSample != "3")
                    throw new InvalidOperationException("A sample entry was added during recording.");
                app.Apply("Stop recording.");
                app.Apply("Create new sample entry.");
                if (app.samples.RowCount != 4 || app.sampleGrid.RowCount != 4 || app.selectedSample != "4")
                    throw new InvalidOperationException("Spoken entry creation did not append and select a row.");
                app.Apply("Select sample 3.");
                if (!app.sampleGrid.Columns.Cast<DataGridViewColumn>().Select(column => column.HeaderText)
                    .SequenceEqual(new[] { "Sample name", "Description", "Observation", "Reading/value" })
                    || (string)app.sampleGrid.Rows[2].Cells[1].Value != "Independent sample")
                    throw new InvalidOperationException("The sample grid did not show the record fields.");
                app.Apply("Move to sample table one.");
                if (app.selectedSample != "B2" || app.reading.Text != "0.45")
                    throw new InvalidOperationException("Table navigation did not restore its remembered well.");
                app.Apply("Move to notebook.");
                app.Apply("Start observation.");
                if (app.session.Active != Section.None) throw new InvalidOperationException("Sample observations must not start notebook content.");
                app.Apply("Start content.");
                app.Apply("Notebook only.");
                app.Apply("Stop recording.");
                app.Apply("Move to sample table 2.");
                if (app.currentTable != 1 || app.selectedSample != "3" || app.description.Text != "Independent sample")
                    throw new InvalidOperationException("Second table did not restore its separate sample.");
                string savedTitle, savedObservations;
                var savedTables = Notes.LoadTables(app.path, out savedTitle, out savedObservations);
                if (savedTables.Count != 2 || savedTables[0].Get("B2").Value != "0.45"
                    || savedTables[1].Get("3").Description != "Independent sample" || !savedObservations.EndsWith("Notebook only.")
                    || savedTables[0].Get("B2").Observation != "Clear." || savedTables[0].Get("B2").Name != "Reference A"
                    || savedTables[1].RowCount != 4 || !savedTables[1].Get("4").Allocated)
                    throw new InvalidOperationException("Numbered tables and notebook did not stay separate when reopened.");
            }
            finally { app.Disarm(); app.autosave.Dispose(); app.meterTimer.Dispose(); }
        }
    }

    internal static void CheckCloseSave(string folder)
    {
        using (var app = new App(false))
        {
            try
            {
                Func<DialogResult> unexpectedPrompt = () => { throw new InvalidOperationException("Prompted for saved content."); };
                Func<bool> unexpectedSave = () => { throw new InvalidOperationException("Saved without an explicit Save choice."); };
                if (!app.ConfirmUnsavedChanges(unexpectedPrompt, unexpectedSave)) throw new InvalidOperationException("Clean close was blocked.");
                app.path = Path.Combine(folder, "close-save.docx");
                app.observations.Text = "Unsaved observation";
                if (app.ConfirmUnsavedChanges(() => DialogResult.Cancel, unexpectedSave)
                    || !app.ConfirmUnsavedChanges(() => DialogResult.No, unexpectedSave) || !app.dirty
                    || app.ConfirmUnsavedChanges(() => DialogResult.Yes, () => false))
                    throw new InvalidOperationException("Close choices did not preserve the unsaved record correctly.");
                if (!app.ConfirmUnsavedChanges(() => DialogResult.Yes, app.SaveBeforeClosing)
                    || app.dirty || !File.Exists(app.path) || !app.ConfirmUnsavedChanges(unexpectedPrompt, unexpectedSave))
                    throw new InvalidOperationException("Saving on close failed.");
            }
            finally { app.autosave.Dispose(); app.meterTimer.Dispose(); }
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--self-test") return Checks.Run(args[1]);
        if (args.Length == 2 && args[0] == "--engine-test") return Checks.RunEngine(args[1], FindHandy());
        if (args.Length == 2 && args[0] == "--fan-test") return Checks.RunEngine(args[1], FindHandy(), true);
        if (args.Length == 2 && args[0] == "--table-test") return Checks.RunVoiceSetupAndTables(args[1], FindHandy());
        if (args.Length == 2 && args[0] == "--benchmark") return Benchmarks.Run(args[1], FindHandy());
        if (args.Length == 2 && args[0] == "--benchmark-challenge") return Benchmarks.Run(args[1], FindHandy(), true);
        if (args.Length == 2 && args[0] == "--mic-test") return Checks.RunMicrophones(args[1]);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new App());
        return 0;
    }
}
