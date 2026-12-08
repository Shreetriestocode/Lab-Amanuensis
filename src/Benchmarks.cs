using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text.RegularExpressions;

static class Benchmarks
{
    static readonly string[] Models = { "ggml-base.en-q5_1", "ggml-small.en-q5_1", "ggml-medium.en-q5_0" };
    static readonly string[] Prompts = { "Start content", "Start observation", "Start readings", "Select sample B two",
        "The mass photometry reading was zero point four five.", "I measured five microliters at P H seven point two." };
    static readonly string[] ChallengePrompts = { "Birefringence increased as the refractive index shifted by zero point zero seven.",
        "The rheometer indicated a viscoelastic response at one point two pascal seconds.",
        "The fluorometer showed photobleaching and a reading of zero point zero nine." };
    static readonly string[] Digits = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };
    static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    sealed class Result
    {
        public string Model;
        public bool Fan;
        public int Commands, Errors, Words, Numbers, Failures;
        public readonly List<double> Seconds = new List<double>();
        public readonly List<string> Detail = new List<string>();
    }

    public static int Run(string report, string handyPath, bool challenge = false)
    {
        var results = new List<Result>();
        string[] voices = new string[0];
        try
        {
            var speech = new Recognition(handyPath);
            using (var synthesizer = new SpeechSynthesizer())
            {
                voices = new[] { synthesizer.Voice.Name };
                var format = new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono);
                string[] prompts = challenge ? ChallengePrompts : Prompts;
                var clips = prompts.Select(phrase => Synthesize(synthesizer, format, phrase)).ToArray();
                bool[] conditions = challenge ? new[] { true } : new[] { false, true };
                var conditionAudio = conditions.Select(fan => clips.Select(audio =>
                    Checks.SimulateMicrophone(audio, fan, challenge ? 600 : 1200)).ToArray()).ToArray();
                foreach (string model in Models)
                {
                    for (int i = 0; i < conditionAudio.Length; i++)
                    {
                        var result = new Result { Model = model, Fan = conditions[i] };
                        results.Add(result);
                        for (int clip = 0; clip < prompts.Length; clip++)
                            Score(speech, result, prompts[clip], challenge ? -1 : clip, conditionAudio[i][clip]);
                        WriteReport(report, results, voices, challenge, null);
                    }
                }
            }
            return results.Any(row => row.Failures > 0) ? 1 : 0;
        }
        catch (Exception error)
        {
            WriteReport(report, results, voices, challenge, error.Message);
            return 1;
        }
    }

    static byte[] Synthesize(SpeechSynthesizer synthesizer, SpeechAudioFormatInfo format, string phrase)
    {
        using (var audio = new MemoryStream())
        {
            synthesizer.SetOutputToAudioStream(audio, format);
            synthesizer.Speak(phrase);
            synthesizer.SetOutputToNull();
            return audio.ToArray();
        }
    }

    static void Score(Recognition speech, Result result, string prompt, int index, byte[] audio)
    {
        string heard = "", failure = null;
        var watch = Stopwatch.StartNew();
        try { heard = speech.BenchmarkClip(audio, result.Model); }
        catch (Exception error) { result.Failures++; failure = error.Message.Split('\n')[0].Trim(); }
        watch.Stop();
        if (failure == null) result.Seconds.Add(watch.Elapsed.TotalSeconds);

        string outcome;
        if (index >= 0 && index < 4)
        {
            bool matched = index == 3
                ? SampleSpeech.Address(Session.Normalize(heard), SampleLayout.All.Single(layout => layout.Key == "96")) == "B2"
                : Session.Parse(heard) == new[] { VoiceCommand.StartContent, VoiceCommand.StartSampleObservation, VoiceCommand.StartValue }[index];
            if (matched) result.Commands++;
            outcome = matched ? "command matched" : "command missed";
        }
        else
        {
            string[] expected = Tokens(prompt), actual = Tokens(heard);
            int errors = WordEdits(expected, actual);
            result.Errors += errors;
            result.Words += expected.Length;
            bool numbersMatch = expected.Where(IsNumber).SequenceEqual(actual.Where(IsNumber));
            if (numbersMatch) result.Numbers++;
            outcome = errors + " word edits; " + (numbersMatch ? "numbers matched" : "numbers differed");
        }
        result.Detail.Add("  Expected: " + prompt);
        result.Detail.Add("  Heard:    " + (failure ?? (heard.Length == 0 ? "(empty)" : heard)) + "  [" + outcome + ", "
            + watch.Elapsed.TotalSeconds.ToString("0.00", Culture) + " s]");
    }

    static bool IsNumber(string token) { return Regex.IsMatch(token, @"^\d+(?:\.\d+)?$"); }

    static string[] Tokens(string text)
    {
        string words = text.ToLowerInvariant();
        words = Regex.Replace(words, @"\bp\s+h\b", "ph");
        words = Regex.Replace(words, @"\b(?:" + String.Join("|", Digits) + @")\b", match => Array.IndexOf(Digits, match.Value).ToString(Culture));
        words = Regex.Replace(words, @"\b([0-9])\s+point\s+([0-9](?:\s+[0-9])*)\b",
            match => match.Groups[1].Value + "." + Regex.Replace(match.Groups[2].Value, @"\s+", ""));
        return Regex.Matches(words, @"\d+(?:\.\d+)?|[\p{L}]+(?:'[\p{L}]+)?").Cast<Match>().Select(match => match.Value).ToArray();
    }

    static int WordEdits(string[] expected, string[] actual)
    {
        var row = Enumerable.Range(0, actual.Length + 1).ToArray();
        for (int i = 1; i <= expected.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= actual.Length; j++)
            {
                int above = row[j];
                row[j] = Math.Min(diagonal + (expected[i - 1] == actual[j - 1] ? 0 : 1), 1 + Math.Min(above, row[j - 1]));
                diagonal = above;
            }
        }
        return row[actual.Length];
    }

    static void WriteReport(string path, List<Result> results, string[] voices, bool challenge, string error)
    {
        var lines = new List<string> { challenge ? "TERMINOLOGY CHALLENGE" : "BENCHMARKS", "Lab Amanuensis | Offline English speech recognition",
            "Run date in Kolkata: " + TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "India Standard Time").ToString("yyyy-MM-dd", Culture), "",
            "METHOD", "Handy 0.10.2, packaged CPU settings, Dell G15 (Ryzen 5 5600H). Larger models use the same app audio path.",
            (challenge ? "Three synthesized lab sentences" : "Six synthesized phrases per condition") + ", using " + String.Join(", ", voices) + ". Each model received the same segmented clips.",
            challenge ? "Technical vocabulary and numbers, with simulated fan noise and speech 6 dB below the main test." : "Four commands and two dictated lab sentences, in quiet and deterministic simulated fan noise.",
            "Latency is wall time per clip after segmentation, including preprocessing, Handy startup, model load and inference.",
            "Word error rate (WER) uses the dictation sentences. Case, punctuation and equivalent digit spellings are normalized.",
            "Number match compares the full ordered numeric token list per sentence." + (challenge ? "" : " Command match uses app parsing, including B2."),
            "This small, single-voice test does not measure your accent, live microphone, real fan, or broad scientific vocabulary.", "",
            "RESULTS", "Model                       Condition  Commands  WER (edits/words)   Numbers  Median s   Failures" };
        foreach (var result in results)
        {
            var times = result.Seconds.OrderBy(value => value).ToArray();
            string median = times.Length == 0 ? "n/a" : ((times[(times.Length - 1) / 2] + times[times.Length / 2]) / 2).ToString("0.00", Culture);
            string wer = (100.0 * result.Errors / result.Words).ToString("0.0", Culture) + "% (" + result.Errors + "/" + result.Words + ")";
            lines.Add(String.Format(Culture, "{0,-27} {1,-10} {2,-9} {3,-19} {4,-8} {5,8} {6,10}", result.Model,
                result.Fan ? "Fan" : "Quiet", challenge ? "n/a" : result.Commands + "/4", wer,
                result.Numbers + (challenge ? "/3" : "/2"), median, result.Failures));
        }
        if (error != null) lines.Add("Run error: " + error);
        foreach (var result in results)
        {
            lines.Add("");
            lines.Add(result.Model + " | " + (result.Fan ? "Simulated fan" : "Quiet"));
            lines.AddRange(result.Detail);
        }
        lines.Add("");
        lines.Add("Model files: https://huggingface.co/ggerganov/whisper.cpp/tree/main");
        File.WriteAllLines(path, lines);
    }
}
