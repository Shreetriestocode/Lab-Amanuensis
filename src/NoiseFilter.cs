using System;

// Half-overlapped spectra keep the timing of the original microphone frames.
sealed class NoiseFilter
{
    const int Samples = Recorder.FrameBytes / 2;
    const int FftSize = 1024;
    public const int CalibrationFrames = 15 * 50;
    static readonly double[] Window = MakeWindow();
    readonly double[] real = new double[FftSize], imaginary = new double[FftSize];
    readonly double[] noisePower = new double[FftSize];
    readonly double[] previous = new double[Samples], overlap = new double[Samples];
    int learned;

    public bool Calibrating { get { return learned < CalibrationFrames; } }
    public int FramesRemaining { get { return CalibrationFrames - learned; } }

    public void Reset()
    {
        learned = 0;
        Array.Clear(noisePower, 0, noisePower.Length);
        Array.Clear(previous, 0, previous.Length);
        Array.Clear(overlap, 0, overlap.Length);
    }

    public byte[] Process(byte[] frame)
    {
        Array.Clear(real, 0, real.Length);
        Array.Clear(imaginary, 0, imaginary.Length);
        for (int i = 0; i < Samples; i++)
        {
            real[i] = previous[i] * Window[i];
            previous[i] = 2 * i + 1 < frame.Length ? BitConverter.ToInt16(frame, 2 * i) : 0;
            real[Samples + i] = previous[i] * Window[Samples + i];
        }
        Transform(real, imaginary, false);
        bool learning = Calibrating;
        if (learning) learned++;
        for (int i = 0; i < FftSize; i++)
        {
            double power = real[i] * real[i] + imaginary[i] * imaginary[i];
            if (learning)
            {
                // Bound the influence of brief loud events once there is a background estimate.
                double measured = learned <= 50 ? power : Math.Min(power, noisePower[i] * 8 + 1000);
                noisePower[i] += (measured - noisePower[i]) / learned;
            }
            double gain = Math.Max(0.08, 1 - 1.6 * noisePower[i] / Math.Max(1, power));
            real[i] *= gain;
            imaginary[i] *= gain;
        }
        Transform(real, imaginary, true);

        var output = new byte[Recorder.FrameBytes];
        for (int i = 0; i < Samples; i++)
        {
            double sample = overlap[i] + real[i] * Window[i];
            overlap[i] = real[Samples + i] * Window[Samples + i];
            int value = (int)Math.Round(Math.Max(short.MinValue, Math.Min(short.MaxValue, sample)));
            output[2 * i] = (byte)value;
            output[2 * i + 1] = (byte)(value >> 8);
        }
        return output;
    }

    static double[] MakeWindow()
    {
        var window = new double[Samples * 2];
        for (int i = 0; i < window.Length; i++) window[i] = Math.Sin(Math.PI * (i + 0.5) / window.Length);
        return window;
    }

    static void Transform(double[] re, double[] im, bool inverse)
    {
        for (int i = 1, j = 0; i < FftSize; i++)
        {
            int bit = FftSize / 2;
            while ((j & bit) != 0) { j ^= bit; bit >>= 1; }
            j ^= bit;
            if (i >= j) continue;
            double temp = re[i]; re[i] = re[j]; re[j] = temp;
            temp = im[i]; im[i] = im[j]; im[j] = temp;
        }
        for (int size = 2; size <= FftSize; size *= 2)
        {
            int half = size / 2;
            double angle = (inverse ? 2 : -2) * Math.PI / size;
            double stepCos = Math.Cos(angle), stepSin = Math.Sin(angle);
            for (int block = 0; block < FftSize; block += size)
            {
                double cosine = 1, sine = 0;
                for (int offset = 0; offset < half; offset++)
                {
                    int a = block + offset, b = a + half;
                    double r = re[b] * cosine - im[b] * sine;
                    double t = re[b] * sine + im[b] * cosine;
                    re[b] = re[a] - r; im[b] = im[a] - t;
                    re[a] += r; im[a] += t;
                    double nextCos = cosine * stepCos - sine * stepSin;
                    sine = cosine * stepSin + sine * stepCos;
                    cosine = nextCos;
                }
            }
        }
        if (!inverse) return;
        for (int i = 0; i < FftSize; i++) { re[i] /= FftSize; im[i] /= FftSize; }
    }
}
