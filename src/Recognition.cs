using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Speech.Recognition;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

sealed class Recognition
{
    readonly RecognizerInfo windows;
    public readonly string HandyPath;
    public bool HasWindows { get { return windows != null; } }

    public Recognition(string handyPath)
    {
        HandyPath = handyPath;
        windows = SpeechRecognitionEngine.InstalledRecognizers()
            .Where(info => info.Culture.TwoLetterISOLanguageName == "en")
            .OrderByDescending(info => info.Culture.Name == "en-US").FirstOrDefault();
    }

    public string Hear(byte[] audio, bool active)
    {
        if (HandyPath != null) return Transcribe(BoostQuietAudio(audio));

        string windowsText = "";
        float windowsConfidence = 0;
        if (HasWindows)
        {
            using (var speech = new SpeechRecognitionEngine(windows))
            using (var wave = new MemoryStream())
            {
                var builder = new GrammarBuilder { Culture = windows.Culture };
                builder.Append(new Choices(Session.Phrases));
                var commands = new Grammar(builder) { Name = "Commands" };
                speech.LoadGrammar(commands);
                try { speech.LoadGrammar(new DictationGrammar()); }
                catch (UnauthorizedAccessException)
                {
                    if (HandyPath == null)
                        throw new InvalidOperationException("Windows dictation is unavailable. Connect Handy for offline transcription.");
                }
                Recorder.WriteWav(wave, audio);
                wave.Position = 0;
                speech.SetInputToWaveStream(wave);
                var result = speech.Recognize();
                if (result != null)
                {
                    windowsText = result.Text;
                    windowsConfidence = result.Confidence;
                    // Require the recognized command to account for most of the clip.
                    var duration = result.Audio == null ? 0 : result.Audio.Duration.TotalSeconds;
                    var seconds = audio.Length / 32000.0;
                    if (Session.Parse(windowsText) != VoiceCommand.None && result.Confidence >= 0.75f
                        && duration >= Math.Max(0.25, seconds - 1.0)) return windowsText;
                    if (ReferenceEquals(result.Grammar, commands) || Session.Parse(windowsText) != VoiceCommand.None)
                        windowsText = "";
                }
            }
        }

        return active || windowsConfidence >= 0.60f ? windowsText : "";
    }

    static byte[] BoostQuietAudio(byte[] audio)
    {
        int peak = 0;
        for (int i = 0; i + 1 < audio.Length; i += 2)
            peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(audio, i)));
        if (peak == 0 || peak >= 8192) return audio;

        var boosted = new byte[audio.Length];
        double gain = Math.Min(32, 8192.0 / peak);
        for (int i = 0; i + 1 < audio.Length; i += 2)
        {
            int sample = (int)Math.Round(BitConverter.ToInt16(audio, i) * gain);
            boosted[i] = (byte)sample;
            boosted[i + 1] = (byte)(sample >> 8);
        }
        return boosted;
    }

    internal string BenchmarkClip(byte[] audio, string model)
    {
        if (HandyPath == null) throw new InvalidOperationException("Handy is required for the model benchmark.");
        return Transcribe(BoostQuietAudio(audio), model);
    }

    string Transcribe(byte[] audio, string modelId = null)
    {
        string file = Path.Combine(Path.GetTempPath(), "lab-amanuensis-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            using (var stream = File.Create(file)) Recorder.WriteWav(stream, audio);
            string directory = Path.GetDirectoryName(HandyPath);
            string model = modelId == null ? (File.Exists(Path.Combine(directory, "Data", "models", "ggml-base.en-q5_1.bin"))
                ? " --model ggml-base.en-q5_1" : "") : " --model \"" + modelId + "\"";
            var launch = new ProcessStartInfo(HandyPath, "--transcribe-file \"" + file + "\" --json" + model)
            {
                WorkingDirectory = directory, UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            using (var process = Process.Start(launch))
            {
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(modelId == null ? 45000 : 120000))
                {
                    process.Kill();
                    throw new IOException("Handy timed out while transcribing a phrase.");
                }
                if (process.ExitCode != 0)
                    throw new IOException("Handy could not transcribe. Check that its English model is installed and selected. " + error.Result.Trim());

                var json = new JavaScriptSerializer();
                foreach (string line in output.Result.Split('\n').Reverse())
                {
                    if (!line.TrimStart().StartsWith("{")) continue;
                    var data = json.DeserializeObject(line) as System.Collections.Generic.Dictionary<string, object>;
                    object value;
                    if (data != null && data.TryGetValue("text", out value) && value is string) return (string)value;
                }
                throw new IOException("Handy returned no transcript. Use a compatible Handy Windows build.");
            }
        }
        finally { File.Delete(file); }
    }
}
