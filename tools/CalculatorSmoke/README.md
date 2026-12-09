# Calculator Smoke Tool

A standalone Windows x64 UI Automation (UIA3) test for Microsoft Calculator. It does not replace or depend on the installed `RevitUiAutomationPoc.exe`. Use it to verify the path from an authorized Desktop Commander session to Calculator, not to qualify any other application.

## Build in staging

On the build computer, install the .NET 10 SDK x64. Open PowerShell at the repository root and publish to a new folder outside the checkout:

```powershell
$stage = Join-Path $env:TEMP ('CalculatorSmoke-' + [guid]::NewGuid().ToString('N'))
dotnet publish .\tools\CalculatorSmoke\CalculatorSmoke.csproj --configuration Release --runtime win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true --output $stage
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
$exe = Join-Path $stage 'CalculatorSmoke.exe'
Get-FileHash -LiteralPath $exe -Algorithm SHA256
& $exe --self-test
if ($LASTEXITCODE -ne 0) { throw 'Synthetic regression checks failed.' }
```

Expected: `SELF_TEST_PASS=15`. These checks exercise target selection and identity, rejection of malformed, stale or underspecified commands, and exact display comparison. They do not launch or interact with Calculator. If you copy the binary to another authorized Windows machine, verify its SHA-256 against the build receipt. Do not install over the existing UIA executable.

## Verify Calculator in the target Windows session

Use the approved machine and current, interactive Windows session. Before testing, bring **Microsoft Calculator** to the foreground in **Standard** mode with a display of **0**. Do not run the interactive test while someone else is using Calculator.

Run discovery and read-only inspection in the same PowerShell session. Set `$exe` to the full path of the verified staged executable if it was copied to the target machine.

```powershell
$json = & $exe discover
if ($LASTEXITCODE -ne 0) { throw 'Calculator discovery failed.' }
$target = ($json -join [Environment]::NewLine | ConvertFrom-Json).target
$beforeJson = & $exe inspect --target $target
if ($LASTEXITCODE -ne 0) { throw 'Calculator inspection failed. Do not run the smoke action.' }
$before = $beforeJson -join [Environment]::NewLine | ConvertFrom-Json
if ($before.observed.Result -notin @('0', 'Display is 0')) {
    throw 'Calculator is not at zero. Preserve the existing calculation.'
}
$beforeJson
```

Expect one Calculator window and `CalculatorResults` showing 0. An old token is not a shortcut: rediscover if the window or session changes. The token binds to the current window handle, enclosing frame, process identity and UIA runtime ID; it does not grant permission. If discovery or inspection fails, stop without trying legacy PID-only commands. For `CALCULATOR_CONTROL_COUNT`, check that Standard Calculator is foreground, then retry the read-only check.

## Run the supervised smoke

Only after the operator approves this specific interactive test and the read-only check passes, execute:

```powershell
& $exe smoke --target $target --allow-action
if ($LASTEXITCODE -ne 0) { throw 'Interactive smoke failed; do not retry automatically.' }
& $exe inspect --target $target
if ($LASTEXITCODE -ne 0) { throw 'Post-smoke read failed.' }
```

The smoke command clears the display and invokes only the allowlisted Calculator controls for `7 + 5 =`. It checks each display transition and returns before/after observations and the input sequence. The separate read-only check should also report **12** on the same Calculator window. This build accepts an English Calculator display, does not capture the screen, and refuses missing or ambiguous targets. Leave Calculator at 12 for the operator to see. Keep evidence local: exit status, executable SHA-256 and before/after output. Do not commit binaries, logs, target tokens, machine identities or screenshot evidence.

This tool is not a production UIA deployment and does not test Revit, Revizto or BIMvision. In the live staging test, the Calculator process owned its own window. The shared-frame path has not been verified on a live shared-host fixture.
