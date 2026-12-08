# Contributing

Lab Amanuensis is a C# WinForms app. `src/` contains dictation, command routing, sample records, and Word export. `tools/SetupEngine.cs` installs the pinned speech dependencies. `docs/` contains the usage guide and measured model comparison.

Build from Command Prompt or PowerShell with `build.cmd`. Run the self-test before sending a change. Use synthetic notes and audio for bug reports and tests.

```powershell
.\build.cmd
$result = Join-Path $env:TEMP ('lab-amanuensis-' + [guid]::NewGuid())
$test = Start-Process .\dist\LabAmanuensis.exe -ArgumentList @('--self-test', ('"' + $result + '"')) -Wait -PassThru
Get-Content (Join-Path $result 'results.txt')
exit $test.ExitCode
```

`--table-test <folder>` exercises Handy with synthesized commands and simulated fan noise after `setup.cmd`. Run `setup.cmd --benchmark-models` to fetch both optional models and then use `--benchmark <report-path>` or `--benchmark-challenge <report-path>` for the stronger terminology fixture. Run one model comparison at a time to keep timings comparable.
