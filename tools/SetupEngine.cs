using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

static class SetupEngine
{
    const string ModelSource = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";
    const string HandyVersion = "0.10.2";
    const string HandyMsi = "Handy_0.10.2_x64_en-US.msi";
    const string HandyChecksum = "7f42865ed359836a185ec4eabbea339bb7a54dcb1332ce6558e3781ce9927b29";
    static readonly string[] ModelNames = { "ggml-base.en-q5_1.bin", "ggml-small.en-q5_1.bin", "ggml-medium.en-q5_0.bin" };
    static readonly string[] ModelChecksums = {
        "4baf70dd0d7c4247ba2b81fafd9c01005ac77c2f9ef064e00dcf195d0e2fdd2f",
        "bfdff4894dcb76bbf647d56263ea2a96645423f1669176f4844a1bf8e478ad30",
        "76733e26ad8fe1c7a5bf7531a9d41917b2adc0f20f2e4f5531688a8c6cd88eb0"
    };

    static int Main(string[] args)
    {
        if (args.Length > 1 || (args.Length == 1 && args[0] != "--benchmark-models"))
        {
            Console.Error.WriteLine("Usage: setup.cmd [--benchmark-models]");
            return 2;
        }
        string output = AppDomain.CurrentDomain.BaseDirectory;
        string handy = Path.Combine(output, "Handy");
        try
        {
            using (File.Open(Path.Combine(output, "setup.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
            {
                InstallHandy(handy);
                string models = Path.Combine(handy, "Data", "models");
                Directory.CreateDirectory(models);
                int count = args.Length == 0 ? 1 : ModelNames.Length;
                for (int i = 0; i < count; i++)
                    Fetch(ModelSource + ModelNames[i] + "?download=true", Path.Combine(models, ModelNames[i]), ModelChecksums[i]);
            }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
    }

    static void InstallHandy(string destination)
    {
        string marker = Path.Combine(destination, "lab-amanuensis-engine-version");
        if (Directory.Exists(destination))
        {
            if (File.Exists(marker) && File.ReadAllText(marker).Trim() == HandyVersion && File.Exists(Path.Combine(destination, "handy.exe"))) return;
            throw new IOException("The existing dist\\Handy folder is managed separately. Keep it and run setup from a clean checkout.");
        }
        string scratch = Path.Combine(Path.GetTempPath(), "LabAmanuensis-setup-" + Guid.NewGuid().ToString("N"));
        string staging = destination + ".setup-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(scratch);
        try
        {
            string msi = Path.Combine(scratch, HandyMsi);
            Fetch("https://github.com/cjpais/Handy/releases/download/v" + HandyVersion + "/" + HandyMsi, msi, HandyChecksum);
            string extracted = Path.Combine(scratch, "extracted");
            int status = Run("msiexec.exe", "/a " + Quote(msi) + " TARGETDIR=" + Quote(extracted) + " /qn");
            if (status != 0) throw new IOException("Handy extraction failed (Windows Installer exit " + status + ").");
            var binaries = Directory.GetFiles(extracted, "handy.exe", SearchOption.AllDirectories);
            if (binaries.Length != 1) throw new IOException("The pinned Handy release did not contain one executable.");

            CopyDirectory(Path.GetDirectoryName(binaries[0]), staging);
            File.WriteAllText(Path.Combine(staging, "portable"), "Handy Portable Mode");
            File.WriteAllText(Path.Combine(staging, Path.GetFileName(marker)), HandyVersion);
            var data = Path.Combine(staging, "Data");
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, "settings_store.json"),
                "{\"settings\":{\"transcribe_accelerator\":\"cpu\",\"selected_model\":\"ggml-base.en-q5_1\",\"update_checks_enabled\":false}}");
            Directory.Move(staging, destination);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.Delete(scratch, true);
        }
    }

    static void Fetch(string url, string file, string checksum)
    {
        if (File.Exists(file))
        {
            if (Hash(file) == checksum) return;
            throw new IOException("The existing file failed verification: " + file);
        }
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".download";
        try
        {
            Console.WriteLine("Downloading " + Path.GetFileName(file));
            string arguments = "--fail --location --retry 2 --ssl-revoke-best-effort --output " + Quote(temporary) + " " + Quote(url);
            int result = Run("curl.exe", arguments);
            if (result != 0) result = Run("curl.exe", arguments);
            if (result != 0) throw new IOException("Download failed for " + Path.GetFileName(file) + " (curl exit " + result + ").");
            if (Hash(temporary) != checksum) throw new IOException("SHA-256 mismatch for " + Path.GetFileName(file));
            File.Move(temporary, file);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    static string Hash(string file)
    {
        using (var stream = File.OpenRead(file))
        using (var digest = SHA256.Create())
            return BitConverter.ToString(digest.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    static int Run(string executable, string arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, executable), arguments)
        { UseShellExecute = false, CreateNoWindow = true };
        using (var process = Process.Start(start)) { process.WaitForExit(); return process.ExitCode; }
    }

    static string Quote(string value) { return "\"" + value + "\""; }

    static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (string directory in Directory.GetDirectories(source))
            CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
    }
}
