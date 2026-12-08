# How to use Lab Amanuensis

## One-time setup

Run `setup.cmd` from a writable folder while online. It verifies the Handy Windows release and the Base English model with pinned SHA-256 checksums and installs them alongside the app in `dist/`. Setup uses the Windows .NET Framework compiler, `curl.exe`, and Windows Installer. It does not change PowerShell execution policy.

If a managed PC blocks the setup utilities, run `build.cmd`, install Handy v0.10.2 using the organization’s approved method, and select an installed English model in Handy. In Lab Amanuensis, turn the mic off, click **Connect Handy**, and pick the installed `handy.exe`. Close Handy before starting a Lab Amanuensis session. [Handy release](https://github.com/cjpais/Handy/releases/tag/v0.10.2)

## Before approaching the hood

1. Open `dist/LabAmanuensis.exe` and choose a writable notes folder.
2. Run the fan at its usual setting and stay quiet for the **15-second** noise calibration. Switch the microphone in the dropdown if the green bar does not move when you speak. If the background changes, click **Calibrate noise** while the app is waiting for a command.
3. When prompted, say **“Red leather, yellow leather”** and **“Six slippery snails slid slowly”** separately. Each clip helps estimate pitch and speaking level for the speech detector. Say or click **Skip voice check** to proceed with just background calibration.
4. Say commands by themselves and wait for the cue. **Mic off** releases the microphone. **Stop recording** ends the current field and leaves the mic available for the next command.

## Commands

| Group | Say | Result |
| --- | --- | --- |
| Notebook | **Start title** or **Start content** | Dictate the experiment title or rough notes. |
| Sample tables | **Create new table** | Add and open the next numbered table. |
| Sample tables | **Create new sample entry** | Add and select a row. Extra rows in a plate layout appear below the physical grid. |
| Sample tables | **Select sample 3** or **Select sample B2** | Select a numbered sample or a plate address. |
| Sample tables | **Start sample name**, **Start description**, **Start observation**, or **Start readings** | Dictate into the corresponding field on the selected sample. |
| Sample tables | **Flag sample** or **Clear flag** | Mark or unmark the selected row for follow-up when waiting for a command. |
| Common | **Move to notebook** or **Move to sample table 1** | Switch sections after stopping dictation. Use any existing table number. |
| Common | **Next line** or **Stop recording** | Add a line break in the current notes, or finish the current field. |

Use **Open record** on a sample-table tab to resume a Lab Amanuensis Word file. Edit it in the app to keep the embedded sample data and Word text in sync. File saving and recognition work offline after setup. Handy uses a temporary WAV during recognition and removes it after processing under normal operation. The app does not save voice samples as part of the record.

For repeatable recognition mistakes, open **Review terms** and add a **Heard as** / **Suggest instead** pair. Review a suggestion before applying it. If Word has locked the output file, close the document in Word, then click **Save now**. Closing the app with unsaved changes brings up a save prompt.
