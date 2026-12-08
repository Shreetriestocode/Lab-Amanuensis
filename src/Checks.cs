using System;
using System.IO;
using System.IO.Compression;
using System.Speech.Recognition;
using System.Linq;
using System.Xml.Linq;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;
using System.Drawing;

static class Checks
{
    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        string report = Path.Combine(folder, "results.txt");
        try
        {
            var session = new Session();
            Require(!session.Apply(VoiceCommand.Stop), "Stop while waiting");
            Require(Session.Parse("I said stop recording") == VoiceCommand.None, "Embedded phrase remains dictation");
            Require(session.Apply(Session.Parse("Start title.")) && session.Active == Section.Title, "Start title");
            Require(!session.Apply(Session.Parse("Start content")) && session.Active == Section.Title, "Reject switch before stop");
            Require(session.Apply(Session.Parse("Stop recording!")) && session.Active == Section.None, "Stop title");
            Require(session.Apply(Session.Parse("START  CONTENT")) && session.Active == Section.Content, "Start content");
            Require(session.Apply(Session.Parse("Stop recording")) && session.Active == Section.None, "Stop observation");
            Require(session.Apply(Session.Parse("Start content")), "Reopen content");
            Require(Session.Parse("Start observation") == VoiceCommand.StartSampleObservation
                && Session.Parse("Start readings") == VoiceCommand.StartValue, "Sample command names");
            session.Select(Section.Title);
            Require(session.Active == Section.Title && session.Apply(VoiceCommand.Stop), "Click selection and voice stop");
            CheckQuietSpeech();
            CheckFanNoise();
            CheckMeter();
            CheckVoiceProfile();
            CheckSampleRecords(folder);
            CheckTerminology(Path.Combine(folder, "terms"));
            App.CheckFieldDictation(folder);
            App.CheckCloseSave(folder);

            string path = Path.Combine(folder, "sample.docx");
            Notes.Save(path, "Optics & alignment", "First line");
            Notes.Save(path, "Optics & alignment", "First line\r\nSecond < line");
            using (var stream = File.OpenRead(path))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            using (var entry = zip.GetEntry("word/document.xml").Open())
            {
                XNamespace ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var text = XDocument.Load(entry).Descendants(ns + "t").Select(node => node.Value);
                Require(text.SequenceEqual(new[] { "Experiment title", "Optics & alignment", "Content", "First line", "Second < line" }), "Word contents after atomic update");
            }

            using (var wave = new MemoryStream())
            using (var reader = new BinaryReader(wave))
            {
                Recorder.WriteWav(wave, new byte[32000]);
                Require(wave.Length == 32044, "WAV size");
                wave.Position = 24;
                Require(reader.ReadInt32() == 16000, "WAV sample rate");
            }
            string engines;
            try { engines = String.Join(", ", SpeechRecognitionEngine.InstalledRecognizers().Select(info => info.Culture.Name)); }
            catch (Exception error) { engines = error.Message; }
            File.WriteAllText(report, "Passed: command routing, sample row creation and reopening, explicit line breaks, calibration, meter, pitch measurement, quiet speech, fan-only rejection, sample names, numbered Word tables, save-on-close choices, terminology review, and WAV format.\r\nWindows recognizers: " + engines);
            return 0;
        }
        catch (Exception error) { File.WriteAllText(report, error.ToString()); return 1; }
    }

    static void Require(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException(check);
    }

    static byte[] LevelFrame(int amplitude)
    {
        var frame = new byte[Recorder.FrameBytes];
        for (int i = 0; i < frame.Length; i += 2)
        {
            int sample = (i % 16 < 8 ? amplitude : -amplitude);
            frame[i] = (byte)sample;
            frame[i + 1] = (byte)(sample >> 8);
        }
        return frame;
    }

    static void CheckQuietSpeech()
    {
        using (var segmenter = new SpeechBuffer())
        {
            byte[] clip = null;
            segmenter.Clip += data => clip = data;
            for (int i = 0; i < NoiseFilter.CalibrationFrames - 1; i++) segmenter.Add(LevelFrame(20));
            Require(segmenter.Calibrating && segmenter.CalibrationFramesRemaining == 1, "Calibration must cover all 15 seconds");
            segmenter.Add(LevelFrame(20));
            Require(!segmenter.Calibrating && segmenter.NoiseOffset == 20, "Calibration sets measured microphone offset");
            Require(clip == null, "Background should not queue a clip");
            for (int i = 0; i < 25; i++) segmenter.Add(LevelFrame(95));
            for (int i = 0; i < 30; i++) segmenter.Add(LevelFrame(20));
            Require(clip != null && clip.Length >= Recorder.FrameBytes * 25, "Quiet speech should queue a clip");
        }
    }

    static void CheckFanNoise()
    {
        var filter = new NoiseFilter();
        var random = new Random(92);
        int clips = 0;
        using (var segmenter = new SpeechBuffer())
        {
            segmenter.Clip += unused => clips++;
            int frames = NoiseFilter.CalibrationFrames + 350;
            for (int i = 0; i < frames; i++)
            {
                byte[] frame = FanFrame(i, random);
                byte[] filtered = filter.Process(frame);
                if (i >= NoiseFilter.CalibrationFrames)
                    Require(SpeechBuffer.Rms(filtered) < 0.2 * SpeechBuffer.Rms(frame), "Stationary fan reduction");
                segmenter.Add(frame);
            }
            segmenter.Add(LevelFrame(1500));
            for (int i = frames; i < frames + 60; i++) segmenter.Add(FanFrame(i, random));
            Require(clips == 0, "Fan-only and a short transient should emit no clips");
            segmenter.Calibrate();
            Require(segmenter.Calibrating, "Recalibration must start a new ambient sample");
            for (int i = 0; i < NoiseFilter.CalibrationFrames + 20; i++) segmenter.Add(LevelFrame(0));
            Require(!segmenter.Calibrating && clips == 0, "Calibration must not emit a clip");
        }
    }

    static void CheckTerminology(string folder)
    {
        var terms = new Terminology(folder);
        string source = "Compare mass photography and -3.50 microliters.";
        var suggestions = terms.Find(source).ToArray();
        Require(suggestions.Any(s => s.Original == "mass photography" && s.Replacement == "mass photometry"), "Known term hint");
        Require(suggestions.Any(s => s.Replacement == "-3.50 µL"), "Measurement hint must preserve the numeric value");
        Require(!terms.Find("photographymass microgramsquad").Any(), "Term boundaries");
        Require(!terms.Find("one or two").Any(), "Ambiguous numbers require no guessed correction");
        terms.Teach("bright field check", "brightfield check");
        Require(new Terminology(folder).Find("Bright field check").Any(s => s.Replacement == "brightfield check"), "Remember a taught pair");
    }

    static void CheckSampleRecords(string folder)
    {
        foreach (var layout in SampleLayout.All)
        {
            int column, row;
            string last = layout.At(layout.Columns - 1, layout.Rows - 1);
            Require(layout.Locate(last, out column, out row) && column == layout.Columns - 1 && row == layout.Rows - 1,
                "Invalid last sample in " + layout.Name);
        }
        var book = new SampleBook();
        var plate = SampleLayout.All.Single(layout => layout.Key == "96");
        Require(book.ChangeLayout(plate), "Select a layout for an empty record");
        Require(!SampleSpeech.IsSelection("select well b2") && SampleSpeech.Address("select well b2", plate) == null,
            "Old well selection is removed");
        Require(SampleSpeech.Address("select sample b two", plate) == "B2", "Spoken plate address");
        Require(SampleSpeech.Address("select sample be too", plate) == "B2", "Address-only sound-alike");
        Require(SampleSpeech.Address("select sample a1", plate) == "A1", "Compact plate address");
        Require(SampleSpeech.Address("select sample three", SampleLayout.All[0]) == "3", "Spoken table address");
        Require(SampleSpeech.Address("select flask three", SampleLayout.All[1]) == "F3", "Spoken flask address");
        book.Set("B2", new SampleEntry { Description = "Reference sample", Observation = "Clear", Value = "0.45", Flagged = true });
        book.Set("D6", new SampleEntry { Value = "0.86" });
        Require(book.CreateEntry() == "1" && book.RowCount == plate.Rows + 1 && book.AddressAt(1, plate.Rows) == null,
            "Add a separate row without extending the physical plate");
        Require(!book.ChangeLayout(SampleLayout.All[0]), "Do not relabel recorded samples");
        string file = Path.Combine(folder, "sample-reopen.docx");
        Notes.Save(file, "A title", "Notebook observations", book);
        string title, observations;
        var loaded = Notes.Load(file, out title, out observations);
        Require(loaded.Layout == plate && title == "A title" && observations == "Notebook observations", "Open saved record");
        Require(loaded.Get("B2").Value == "0.45" && loaded.Get("B2").Flagged && loaded.Get("D6").Value == "0.86",
            "Separate saved readings and flags by well");

        var second = new SampleBook();
        second.Set("3", new SampleEntry { Name = "Reference A", Observation = "Clear." });
        Require(second.CreateEntry() == "4", "Append the next numbered sample");
        second.Set("4", new SampleEntry());
        Notes.SaveTables(file, "A title", "Notebook observations", new[] { book, second });
        using (var stream = File.OpenRead(file))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
        using (var document = zip.GetEntry("word/document.xml").Open())
        {
            XNamespace ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var content = XDocument.Load(document).Root.Element(ns + "body").Elements().ToArray();
            Require(content.Select(item => item.Name.LocalName).SequenceEqual(new[] { "p", "p", "p", "p", "p", "tbl", "p", "tbl" })
                && content[3].Value == "Notebook observations" && content[4].Value == "Sample table 1"
                && content[6].Value == "Sample table 2", "Word tables must follow the notebook in numbered order");
            foreach (var table in new[] { content[5], content[7] })
            {
                var headers = table.Element(ns + "tr").Elements(ns + "tc").Select(cell => cell.Value).ToArray();
                Require(headers[0] == "Sample name" && headers[2] == "Observation" && headers[3] == "Reading/value", "Updated Word table labels");
            }
            var namedCells = content[7].Elements(ns + "tr").Skip(1).First().Elements(ns + "tc").ToArray();
            Require(namedCells[0].Value == "Reference A [3]" && namedCells[2].Value == "Clear.", "Keep name and address in the saved row");
            Require(content[7].Elements(ns + "tr").Last().Element(ns + "tc").Value == "4", "Include newly created empty rows in Word");
        }
        var books = Notes.LoadTables(file, out title, out observations);
        Require(books[0].Get("B2").DisplayName("B2") == "B2" && books[1].Get("3").Name == "Reference A"
            && books[1].RowCount == 4 && books[1].Get("4").Allocated, "Names and allocated rows must reopen with their table");
        var legacy = book.Serialize("", "");
        legacy.Descendants("name").Remove();
        Require(SampleBook.Read(legacy, out title, out observations).Get("B2").DisplayName("B2") == "B2", "Older records keep their address");
    }

    static void CheckMeter()
    {
        using (var meter = new InputMeter { Size = new Size(150, 26) })
        using (var image = new Bitmap(150, 26))
        {
            meter.Set(3500, 100, true);
            meter.DrawToBitmap(image, new Rectangle(0, 0, image.Width, image.Height));
            Require(Enumerable.Range(0, 150).Any(x => image.GetPixel(x, 13).ToArgb() == Color.FromArgb(50, 165, 88).ToArgb()),
                "Live signal should paint green");
            Require(Enumerable.Range(0, 150).Any(x => image.GetPixel(x, 4).ToArgb() == Color.FromArgb(0, 76, 45).ToArgb()),
                "Set offset should paint its fixed marker");
        }
    }

    static void CheckVoiceProfile()
    {
        var samples = new byte[Recorder.BytesPerSecond];
        for (int i = 0; i < Recorder.SamplesPerSecond; i++)
        {
            int sample = (int)(700 * Math.Sin(i * 2 * Math.PI * 160 / Recorder.SamplesPerSecond));
            samples[2 * i] = (byte)sample;
            samples[2 * i + 1] = (byte)(sample >> 8);
        }
        var measured = VoiceProfile.Measure(samples, samples);
        Require(Math.Abs(measured.Pitch - 160) < 4 && measured.SpeechLevel > 400, "Estimate pitch and level from local audio");
        Require(VoiceProfile.MatchesPrompt(0, "Red letter, yellow letter") && !VoiceProfile.MatchesPrompt(1, "Background fan"),
            "Prompt validation tolerates partial recognition without accepting unrelated speech");
    }

    public static int RunVoiceSetupAndTables(string folder, string handyPath)
    {
        Directory.CreateDirectory(folder);
        string report = Path.Combine(folder, "table-results.txt");
        var lines = new List<string>();
        try
        {
            Require(handyPath != null, "Handy executable missing");
            var engine = new Recognition(handyPath);
            var cases = VoiceProfile.Prompts.Concat(new[] { "Move to sample table one", "Select sample three", "Start description",
                "Stop recording", "Create new table", "Move to sample table two", "Move to Notebook", "Create new sample entry" }).ToArray();
            var clips = new List<byte[]>();
            using (var synthesizer = new SpeechSynthesizer())
            {
                var format = new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono);
                for (int i = 0; i < cases.Length; i++)
                {
                    using (var audio = new MemoryStream())
                    {
                        synthesizer.SetOutputToAudioStream(audio, format);
                        synthesizer.Speak(cases[i]);
                        synthesizer.SetOutputToNull();
                        byte[] clip = SimulateMicrophone(audio.ToArray(), true);
                        string heard = engine.Hear(clip, i < VoiceProfile.Prompts.Length);
                        lines.Add(cases[i] + " => " + heard);
                        if (i < VoiceProfile.Prompts.Length)
                        {
                            Require(VoiceProfile.MatchesPrompt(i, heard), "Recognize the setup prompt");
                            clips.Add(clip);
                        }
                        else if (i == 3)
                            Require(SampleSpeech.Address(Session.Normalize(heard), SampleLayout.All[0]) == "3", "Spoken sample address");
                        else if (i == 2 || i == 7)
                        {
                            string phrase = Session.Normalize(heard);
                            Require(phrase.StartsWith("move to sample table ") && SampleSpeech.Number(phrase.Substring(21)) == (i == 2 ? 1 : 2),
                                "Spoken numbered table");
                        }
                        else Require(Session.Normalize(heard) == Session.Normalize(cases[i]), "Spoken command: " + cases[i]);
                    }
                }
            }
            var profile = VoiceProfile.Measure(clips[0], clips[1]);
            Require(profile.Pitch > 0 && profile.SpeechLevel > 0, "Estimate pitch and level on recognized setup phrases");
            lines.Add("Passed: spoken setup, measured pitch " + profile.Pitch.ToString("0") + " Hz, and sample-table commands under simulated fan noise.");
            File.WriteAllLines(report, lines);
            return 0;
        }
        catch (Exception error)
        {
            lines.Add(error.ToString());
            File.WriteAllLines(report, lines);
            return 1;
        }
    }

    static byte[] FanFrame(int frameNumber, Random random)
    {
        var frame = new byte[Recorder.FrameBytes];
        int samples = frame.Length / 2;
        for (int i = 0; i < samples; i++)
        {
            double time = (frameNumber * samples + i) / (double)Recorder.SamplesPerSecond;
            int sample = (int)(310 * Math.Sin(2 * Math.PI * 120 * time) + 95 * Math.Sin(2 * Math.PI * 240 * time))
                + random.Next(-12, 13);
            frame[2 * i] = (byte)sample;
            frame[2 * i + 1] = (byte)(sample >> 8);
        }
        return frame;
    }

    internal static byte[] SimulateMicrophone(byte[] raw, bool fan, int speechPeak = 0)
    {
        using (var segmenter = new SpeechBuffer())
        using (var captured = new MemoryStream())
        {
            segmenter.Clip += clip => captured.Write(clip, 0, clip.Length);
            var random = new Random(92);
            int number = 0;
            Func<byte[]> background = () => fan ? FanFrame(number++, random) : LevelFrame(0);
            for (int i = 0; i < NoiseFilter.CalibrationFrames + 5; i++) segmenter.Add(background());
            int peak = 1;
            for (int i = 0; i + 1 < raw.Length; i += 2)
                peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(raw, i)));
            for (int offset = 0; offset < raw.Length; offset += Recorder.FrameBytes)
            {
                var frame = background();
                int count = Math.Min(frame.Length, raw.Length - offset);
                for (int i = 0; i + 1 < count; i += 2)
                {
                    int sample = BitConverter.ToInt16(raw, offset + i) * (speechPeak == 0 ? (fan ? 1200 : 240) : speechPeak)
                        / peak + BitConverter.ToInt16(frame, i);
                    frame[i] = (byte)sample;
                    frame[i + 1] = (byte)(sample >> 8);
                }
                segmenter.Add(frame);
            }
            for (int i = 0; i < 35; i++) segmenter.Add(background());
            Require(captured.Length > 0, "Synthesized clip failed to trigger transcription");
            return captured.ToArray();
        }
    }

    public static int RunMicrophones(string folder)
    {
        Directory.CreateDirectory(folder);
        var results = new List<string>();
        foreach (var input in Recorder.Inputs())
        {
            using (var recorder = new Recorder())
            using (var context = new ApplicationContext())
            using (var timer = new Timer { Interval = 1500 })
            {
                try
                {
                    string failure = null;
                    recorder.Start(input, ignored => { }, error => { failure = error; context.ExitThread(); });
                    timer.Tick += delegate { timer.Stop(); context.ExitThread(); };
                    timer.Start();
                    Application.Run(context);
                    results.Add(input.Name + " | frames=" + recorder.Frames + " | nonzero=" + recorder.HasSignal
                        + " | max RMS=" + recorder.Maximum.ToString("0.0") + (failure == null ? "" : " | " + failure));
                }
                catch (Exception error) { results.Add(input.Name + " | " + error.Message); }
            }
        }
        File.WriteAllLines(Path.Combine(folder, "microphones.txt"), results);
        return 0;
    }

    public static int RunEngine(string folder, string handyPath, bool fan = false)
    {
        Directory.CreateDirectory(folder);
        string report = Path.Combine(folder, "engine-results.txt");
        var lines = new List<string>();
        try
        {
            Require(handyPath != null, "Handy executable missing");
            var engine = new Recognition(handyPath);
            var session = new Session();
            var phrases = new[] { "Start title", "Optical alignment check", "Stop recording",
                "Start content", "The indicator remained steady", "Next line", "Stop recording",
                "Select sample B two", "Start description", "Stop recording", "Start readings", "Stop recording" };
            var commands = new[] { VoiceCommand.StartTitle, VoiceCommand.None, VoiceCommand.Stop,
                VoiceCommand.StartContent, VoiceCommand.None, VoiceCommand.NextLine, VoiceCommand.Stop,
                VoiceCommand.None, VoiceCommand.StartDescription, VoiceCommand.Stop, VoiceCommand.StartValue, VoiceCommand.Stop };
            using (var synthesizer = new SpeechSynthesizer())
            {
                var format = new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono);
                for (int i = 0; i < phrases.Length; i++)
                {
                    using (var audio = new MemoryStream())
                    {
                        synthesizer.SetOutputToAudioStream(audio, format);
                        synthesizer.Speak(phrases[i]);
                        synthesizer.SetOutputToNull();
                        var timer = Stopwatch.StartNew();
                        string heard = engine.Hear(SimulateMicrophone(audio.ToArray(), fan), session.Active != Section.None);
                        lines.Add(phrases[i] + " => " + heard + " (" + timer.ElapsedMilliseconds + " ms)");
                        var command = Session.Parse(heard);
                        Require(command == commands[i], "Misrouted " + phrases[i]);
                        if (i == 7)
                        {
                            string phrase = Session.Normalize(heard);
                            Require(SampleSpeech.IsSelection(phrase) && SampleSpeech.Address(phrase,
                                SampleLayout.All.Single(layout => layout.Key == "96")) == "B2", "Spoken well navigation");
                        }
                        else if (command == VoiceCommand.NextLine) Require(session.Active == Section.Content, "Next line in active notes");
                        else if (command != VoiceCommand.None) Require(session.Apply(command), "Unexpected state for " + phrases[i]);
                        else
                        {
                            string[] keywords = i == 1 ? new[] { "optical", "alignment" } : new[] { "indicator", "steady" };
                            Require(keywords.All(word => heard.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0), "Unexpected dictation for " + phrases[i]);
                        }
                    }
                }
            }
            Require(session.Active == Section.None, "Did not return to waiting");
            lines.Add("Passed: " + (fan ? "stationary fan simulation" : "quiet audio segmentation")
                + ", offline Handy transcription, and full command sequence using synthesized speech.");
            File.WriteAllLines(report, lines);
            return 0;
        }
        catch (Exception error)
        {
            lines.Add(error.ToString());
            File.WriteAllLines(report, lines);
            return 1;
        }
    }
}
