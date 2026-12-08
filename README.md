# Lab Amanuensis

**An offline, hands-free lab notebook for Windows.** Open it with one click before approaching the hood, choose where the notes should go, and finish the short microphone setup. Then use your voice to write and organize the record while your hands stay on the work.

## What's added over Handy? what's new here?

You are working in a BSL accredited lab. You are working with cell culture, adding different media, or working with some interactive material that is supposed to instigate changes in cell, or an high consequence pathogens. The keyboard is across the bench, your gloves are on, and the hood is running. By the time you get back to the computer (or possibly your notebook), (**to note down techniques, not just the methods**) after you finish the bench work, whatever changes you observed, or wanted to be written are scrambled like the egg you might have had for breakfast.

With Lab Amanuensis, you set up the microphone before starting. The app listens for 15 seconds to calibrate against the background noise and gives you two short phrases to check your tone and pronunciation. When you have a thought to capture, say **“Start content”** and speak freely. That goes into the **Notebook**, where rough notes, reminders, and questions belong. When an observation or reading belongs to a particular sample, say **“Move to sample table 1,” “Select sample 3,”** and **“Start observation”** or **“Start readings.”** The entry stays with that sample. Later, open the same record, select the same row, and add what you learned.

The difference is **voice control of where the words go**. The same commands that start and stop dictation can open another table, create a sample entry, flag a row, or return to the notebook. Once set up, recognition and Word saving run locally, without an account or network connection. The app is still in development. Feel free to reach out if you have suggestions.

## Get started

1. On a Windows x64 PC, run `setup.cmd` once from this folder. It builds the app and downloads the pinned Handy engine and English model into `dist/`. Internet access is needed for this step.
2. Open `dist/LabAmanuensis.exe`. Choose a writable output folder with the fan running at its usual setting. Stay quiet during the 15-second countdown, then follow or skip the two voice prompts. The green bar shows live input and the marker shows the measured background level.
3. Say **“Start title”** or **“Start content”**, wait for the cue, then speak. Say **“Stop recording”** before changing sections. Use **“Next line”** to insert a line break.

The [usage guide](docs/USAGE.md) covers sample tables, reopening records, and troubleshooting microphone input. [Changelog](CHANGELOG.md) · [Benchmarks](docs/benchmarks.txt)

## What gets saved

One `.docx` contains the experiment title, notebook content, and any numbered sample tables at the end. The sample grid shows **Sample name**, **Description**, **Observation**, and **Reading/value**. A record can also hold flags and use a T-flask or plate map. Reopen the file in Lab Amanuensis to keep working with the same entries. Review sample IDs, numbers, units, and scientific terms before relying on a transcript.

## Computer requirements

| Item | What to use |
| --- | --- |
| Windows | Windows 11 x64 is the recommended target. Windows 10 x64 may work where the required components are available. Other operating systems and Windows on ARM have not been validated. |
| Runtime | .NET Framework 4.8 or 4.8.1, Microsoft Edge WebView2 Runtime for Handy, Windows Installer, and the Windows `curl.exe` utility for setup. |
| Hardware | A working Windows microphone and a recent x64 Intel or AMD CPU. Start with 8 GB RAM for Base as a practical estimate. The measured reference machine used a Ryzen 5 5600H and 16 GB RAM. |
| Graphics and disk | The default inference path uses the CPU. Allow about 1 GB of free disk space for setup and the Base model, or about 2 GB if downloading the optional comparison models. |

The benchmark used synthesized English on the reference laptop. Microphone placement, room noise, and speech affect performance on other systems. [Microsoft .NET Framework requirements](https://learn.microsoft.com/en-us/dotnet/framework/get-started/system-requirements) · [Handy Windows release](https://github.com/cjpais/Handy/releases/tag/v0.10.2)

## Models and attribution

| Model | Role |
| --- | --- |
| Whisper Base English `q5_1` | Default model for commands and dictation. |
| Whisper Small English `q5_1` | Optional benchmark model. It halved the word edits on the harder synthetic terminology test. |
| Whisper Medium English `q5_0` | Optional benchmark model. It matched Small’s score on that test at higher latency. |

Lab Amanuensis uses **Handy v0.10.2**, by CJ Pais and contributors, through its local file-transcription command. The models are OpenAI Whisper weights in the whisper.cpp format. The Lab Amanuensis source is MIT-licensed. [License](LICENSE) · [Third-party notices](THIRD-PARTY.md) · [Model files](https://huggingface.co/ggerganov/whisper.cpp/tree/main)

## Development

`build.cmd` compiles the Windows app. See [CONTRIBUTING.md](CONTRIBUTING.md) for tests and repository layout. Git ignores `dist/`, model files, and working notes so a source checkout stays small and personal records stay local.
