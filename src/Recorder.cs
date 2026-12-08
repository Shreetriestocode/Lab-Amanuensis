using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

sealed class Recorder : IDisposable
{
    public const int SamplesPerSecond = 16000;
    public const int BytesPerSecond = SamplesPerSecond * 2;
    public const int FrameBytes = BytesPerSecond / 50;
    static readonly int HeaderSize = Marshal.SizeOf(typeof(Header));
    const uint WaveMapper = uint.MaxValue;
    const uint HeaderDone = 1;

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct Format
    {
        public ushort Type, Channels;
        public uint Rate, BytesPerSecond;
        public ushort BlockAlign, Bits, ExtraBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Header
    {
        public IntPtr Data;
        public uint Size, Used;
        public IntPtr User;
        public uint Flags, Loops;
        public IntPtr Next, Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Caps
    {
        public ushort Manufacturer, Product;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint Formats;
        public ushort Channels, Reserved;
    }

    [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetDevCaps(UIntPtr id, out Caps caps, int size);
    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr handle, uint id, ref Format format, IntPtr callback, IntPtr context, uint flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr handle, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr handle);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr handle);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr handle);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetErrorText(int error, StringBuilder text, int length);

    public sealed class Input
    {
        public readonly uint Id;
        public readonly string Name;

        public Input(uint id, string name) { Id = id; Name = name; }
        public override string ToString() { return Name; }
    }

    sealed class Buffer
    {
        public IntPtr Pointer, Data;
        public bool Prepared;
    }

    readonly List<Buffer> buffers = new List<Buffer>();
    readonly Timer timer = new Timer { Interval = 20 };
    readonly SpeechBuffer speech = new SpeechBuffer();
    IntPtr handle;
    int next;
    bool disposed;
    public int Frames { get; private set; }
    public double Level { get; private set; }
    public double Maximum { get; private set; }
    public bool HasSignal { get; private set; }
    public int SilentFrames { get; private set; }
    public bool Calibrating { get { return speech.Calibrating; } }
    public int CalibrationSeconds { get { return (speech.CalibrationFramesRemaining + 49) / 50; } }
    public double NoiseOffset { get { return speech.NoiseOffset; } }

    public static List<Input> Inputs()
    {
        var result = new List<Input> { new Input(WaveMapper, "Windows default") };
        uint count = waveInGetNumDevs();
        for (uint id = 0; id < count; id++)
        {
            Caps caps;
            if (waveInGetDevCaps(new UIntPtr(id), out caps, Marshal.SizeOf(typeof(Caps))) == 0)
                result.Add(new Input(id, caps.Name));
        }
        return result;
    }

    public void Start(Input input, Action<byte[]> transcribe, Action<string> onError)
    {
        speech.Clip += transcribe;
        var format = new Format { Type = 1, Channels = 1, Rate = SamplesPerSecond,
            BytesPerSecond = BytesPerSecond, BlockAlign = 2, Bits = 16 };
        Check(waveInOpen(out handle, input.Id, ref format, IntPtr.Zero, IntPtr.Zero, 0), "open the microphone");
        for (int i = 0; i < 24; i++)
        {
            var buffer = new Buffer();
            buffers.Add(buffer);
            buffer.Data = Marshal.AllocHGlobal(FrameBytes);
            buffer.Pointer = Marshal.AllocHGlobal(HeaderSize);
            Marshal.StructureToPtr(new Header { Data = buffer.Data, Size = FrameBytes }, buffer.Pointer, false);
            Check(waveInPrepareHeader(handle, buffer.Pointer, HeaderSize), "prepare microphone buffers");
            buffer.Prepared = true;
            Check(waveInAddBuffer(handle, buffer.Pointer, HeaderSize), "queue microphone buffers");
        }
        Check(waveInStart(handle), "start the microphone");
        timer.Tick += delegate
        {
            try { Read(); }
            catch (InvalidOperationException error) { timer.Stop(); onError(error.Message); }
        };
        timer.Start();
    }

    void Read()
    {
        for (int i = 0; i < buffers.Count && !disposed; i++)
        {
            var buffer = buffers[next];
            var header = (Header)Marshal.PtrToStructure(buffer.Pointer, typeof(Header));
            if ((header.Flags & HeaderDone) == 0) break;
            next = (next + 1) % buffers.Count;
            var frame = new byte[header.Used];
            Marshal.Copy(buffer.Data, frame, 0, frame.Length);
            Check(waveInAddBuffer(handle, buffer.Pointer, HeaderSize), "continue reading the microphone");
            if (frame.Length < 2) continue;

            Frames++;
            if (Array.Exists(frame, sample => sample != 0))
            {
                HasSignal = true;
                SilentFrames = 0;
            }
            else SilentFrames++;
            double rms = SpeechBuffer.Rms(frame);
            // Retain short peaks long enough for the meter's slower refresh.
            Level = Math.Max(rms, Level * 0.91);
            Maximum = Math.Max(rms, Maximum);
            speech.Add(frame);
        }
    }

    public void FinishPhrase() { speech.Finish(); }
    public void Calibrate() { speech.Calibrate(); }
    public void SetVoiceProfile(VoiceProfile profile) { speech.Profile = profile; }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Dispose();
        if (handle != IntPtr.Zero) waveInReset(handle);
        foreach (var buffer in buffers)
        {
            if (buffer.Prepared) waveInUnprepareHeader(handle, buffer.Pointer, HeaderSize);
            if (buffer.Data != IntPtr.Zero) Marshal.FreeHGlobal(buffer.Data);
            if (buffer.Pointer != IntPtr.Zero) Marshal.FreeHGlobal(buffer.Pointer);
        }
        if (handle != IntPtr.Zero) waveInClose(handle);
        speech.Dispose();
    }

    static void Check(int code, string operation)
    {
        if (code == 0) return;
        var description = new StringBuilder(256);
        waveInGetErrorText(code, description, description.Capacity);
        throw new InvalidOperationException("Could not " + operation + " (Windows audio error " + code + "). " + description);
    }

    public static void WriteWav(Stream stream, byte[] data)
    {
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write("RIFF".ToCharArray());
            writer.Write(36 + data.Length);
            writer.Write("WAVEfmt ".ToCharArray());
            writer.Write(16);
            writer.Write((ushort)1);
            writer.Write((ushort)1);
            writer.Write(SamplesPerSecond);
            writer.Write(BytesPerSecond);
            writer.Write((ushort)2);
            writer.Write((ushort)16);
            writer.Write("data".ToCharArray());
            writer.Write(data.Length);
            writer.Write(data);
        }
    }
}

sealed class SpeechBuffer : IDisposable
{
    const int LeadFrames = 12;
    const int TailFrames = 28;
    const int MinVoiceFrames = 9;
    readonly Queue<byte[]> lead = new Queue<byte[]>();
    readonly MemoryStream utterance = new MemoryStream();
    readonly NoiseFilter filter = new NoiseFilter();
    double noise, ambientPower;
    int calibration, voice, quiet;
    public event Action<byte[]> Clip;
    public VoiceProfile Profile { get; set; }
    public bool Calibrating { get { return filter.Calibrating; } }
    public int CalibrationFramesRemaining { get { return filter.FramesRemaining; } }
    public double NoiseOffset { get { return Math.Sqrt(ambientPower); } }

    public void Calibrate()
    {
        filter.Reset();
        noise = ambientPower = 0;
        calibration = voice = quiet = 0;
        utterance.SetLength(0);
        lead.Clear();
    }

    public void Add(byte[] frame)
    {
        bool calibrating = Calibrating;
        double input = calibrating ? Rms(frame) : 0;
        frame = filter.Process(frame);
        double rms = Rms(frame);
        if (calibrating)
        {
            calibration++;
            double power = input * input;
            if (calibration > 50) power = Math.Min(power, ambientPower * 8 + 100);
            ambientPower += (power - ambientPower) / calibration;
            noise += (rms - noise) / calibration;
            return;
        }

        double threshold = voice == 0 ? noise * 1.85 + 12 : noise * 1.4 + 9;
        bool loud = rms > threshold;
        if (!loud && Profile != null && Profile.Pitch > 0 && Profile.SpeechLevel > 0
            && rms >= Math.Max(threshold * 0.80, noise * 1.35 + 7)
            && rms >= Math.Min(threshold, Profile.SpeechLevel * 0.22))
        {
            // Rescue borderline voiced frames in the measured pitch range without removing unvoiced speech.
            double pitch = VoiceProfile.EstimatePitch(frame);
            loud = pitch >= Profile.Pitch * 0.72 && pitch <= Profile.Pitch * 1.42;
        }
        // Follow changing background slowly and recover quickly when it falls.
        double weight = rms < noise ? 0.10 : loud ? 0.002 : 0.03;
        noise += (rms - noise) * weight;

        if (!loud && voice == 0)
        {
            lead.Enqueue(frame);
            if (lead.Count > LeadFrames) lead.Dequeue();
            return;
        }

        while (lead.Count != 0) Write(lead.Dequeue());
        Write(frame);
        if (loud) { voice++; quiet = 0; }
        else quiet++;
        if (quiet >= TailFrames || utterance.Length >= Recorder.BytesPerSecond * 15) Finish();
    }

    void Write(byte[] frame) { utterance.Write(frame, 0, frame.Length); }

    public void Finish()
    {
        var emit = Clip;
        var audio = voice >= MinVoiceFrames && emit != null ? utterance.ToArray() : null;
        utterance.SetLength(0);
        lead.Clear();
        voice = quiet = 0;
        if (audio != null) emit(audio);
    }

    public static double Rms(byte[] frame)
    {
        double sum = 0, squares = 0;
        int count = frame.Length / 2;
        if (count == 0) return 0;
        for (int i = 0; i < count; i++)
        {
            short sample = BitConverter.ToInt16(frame, 2 * i);
            sum += sample;
            squares += (double)sample * sample;
        }
        return Math.Sqrt(Math.Max(0, squares / count - Math.Pow(sum / count, 2)));
    }

    public void Dispose() { utterance.Dispose(); }
}
