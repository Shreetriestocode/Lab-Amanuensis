using System;
using System.Collections.Generic;
using System.Linq;

sealed class VoiceProfile
{
    // Keep the cue distinct from commands and describe vowels/consonants across two short phrases.
    public static readonly string[] Prompts = { "Red leather, yellow leather", "Six slippery snails slid slowly" };
    static readonly string[][] PromptWords = { new[] { "red", "leather", "yellow" }, new[] { "six", "slippery", "snails", "slid", "slowly" } };
    public readonly double Pitch, SpeechLevel;

    VoiceProfile(double pitch, double level) { Pitch = pitch; SpeechLevel = level; }

    public static bool MatchesPrompt(int index, string text)
    {
        var words = new HashSet<string>(System.Text.RegularExpressions.Regex.Split(Session.Normalize(text), @"[^\p{L}]+"));
        return PromptWords[index].Count(words.Contains) >= 2;
    }

    public static VoiceProfile Measure(byte[] first, byte[] second)
    {
        var pitches = new List<double>();
        var levels = new List<double>();
        foreach (var clip in new[] { first, second })
        {
            const int blockSize = Recorder.FrameBytes * 2;
            var block = new byte[blockSize];
            for (int offset = 0; offset + blockSize <= clip.Length; offset += blockSize)
            {
                Buffer.BlockCopy(clip, offset, block, 0, blockSize);
                double rms = SpeechBuffer.Rms(block);
                if (rms < 12) continue;
                double pitch = EstimatePitch(block);
                if (pitch > 0) pitches.Add(pitch);
                levels.Add(rms);
            }
        }
        pitches.Sort();
        levels.Sort();
        return new VoiceProfile(pitches.Count >= 4 ? pitches[pitches.Count / 2] : 0,
            levels.Count > 0 ? levels[levels.Count / 2] : 0);
    }

    public static double EstimatePitch(byte[] block)
    {
        const int rate = Recorder.SamplesPerSecond / 4;
        const int minimumLag = rate / 400, maximumLag = rate / 70;
        int count = block.Length / 8;
        if (count < maximumLag + 16) return 0;
        var samples = new double[count];
        double mean = 0;
        for (int i = 0; i < count; i++)
        {
            for (int j = 0; j < 4; j++) samples[i] += BitConverter.ToInt16(block, i * 8 + j * 2);
            mean += samples[i];
        }
        mean /= count;
        for (int i = 0; i < count; i++) samples[i] -= mean;

        var scores = new double[maximumLag + 2];
        double best = 0;
        for (int lag = minimumLag - 1; lag <= maximumLag + 1; lag++)
        {
            double cross = 0, left = 0, right = 0;
            for (int i = lag; i < count; i++)
            {
                double a = samples[i], b = samples[i - lag];
                cross += a * b; left += a * a; right += b * b;
            }
            scores[lag] = cross / Math.Sqrt(Math.Max(1, left * right));
            if (lag >= minimumLag && lag <= maximumLag) best = Math.Max(best, scores[lag]);
        }
        if (best < 0.70) return 0;
        for (int lag = minimumLag; lag <= maximumLag; lag++)
            if (scores[lag] >= best * 0.88 && scores[lag] > scores[lag - 1] && scores[lag] >= scores[lag + 1])
                return (double)rate / lag;
        return 0;
    }
}
