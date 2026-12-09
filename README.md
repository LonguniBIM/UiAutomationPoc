# UiAutomationPoc

Windows UI Automation (UIA3) command-line proof of concept for **authorized** UI inspection via ChatGPT + Remote Desktop Commander. Based on the original source from MU-Schneewittchen; C# `.NET 10` x64, `FlaUI.UIA3 5.0.0`.

## Calculator-only smoke test

For a first supervised smoke test, use the standalone [Calculator smoke tool](tools/CalculatorSmoke/README.md). It runs from staging and does not replace the existing executable. The legacy `list --filter` filters after collecting window metadata, and `--pid` can match multiple windows. Do not use those legacy commands as a Calculator-only isolation boundary.

## Standard layout on every computer

Keep the **same executable path** across all Windows computers:

```text
C:\Users\Public\Documents\RevitUiAutomationPoc\
  publish\RevitUiAutomationPoc.exe  # runtime executable
  source\                         # checkout of this repository
  backups\                        # local executable backups
  evidence\                       # local smoke-test evidence (never commit)
```

The source checkout is intentionally separate from the runtime folder. On an existing machine containing `publish`, this avoids overwriting the working executable when you clone the repository.

## One-time setup on each computer

1. Install and connect **Remote Desktop Commander** on the specific machine, signed in to an account that exposes the machine to the same authorized ChatGPT account. Confirm the device appears online, select it by its **device ID** (not merely its display name), and grant access to the UIA directory according to Desktop Commander settings. Each machine registers separately; a shared filesystem path or Git repository does **not** automatically register machines with ChatGPT.
2. Open PowerShell (no administrator rights required for normal user-scoped operations). Ensure Git is available. Clone source into the fixed source directory:

```powershell
$root = 'C:\Users\Public\Documents\RevitUiAutomationPoc'
New-Item -ItemType Directory -Path $root -Force | Out-Null
git clone https://github.com/LonguniBIM/UiAutomationPoc.git "$root\source"
```

If `source` already exists and is a checkout, inspect changes and use `git -C "$root\source" pull --ff-only` when clean. **Do not delete or overwrite existing local source or binaries** to resolve clone conflicts.

3. For **source changes and rebuilding**, install **.NET 10 SDK x64** if missing (`dotnet --list-sdks`). Runtime-only computers can use a self-contained executable without the SDK.
4. On the developer/build computer, publish into staging first:

```powershell
& "$root\source\scripts\Publish-UIA.ps1"
```

5. After reviewing the staged executable and existing deployment, explicitly deploy and create a backup of the previous EXE:

```powershell
& "$root\source\scripts\Publish-UIA.ps1" -Deploy
```

The script asks the operator to type `DEPLOY` before replacing the executable. This protects any existing installation. For a runtime-only target, copy a previously validated self-contained published EXE to `$root\publish` and verify SHA-256 against the build machine; no SDK is needed just to run it.

## Read-only smoke tests

```powershell
$exe = 'C:\Users\Public\Documents\RevitUiAutomationPoc\publish\RevitUiAutomationPoc.exe'
& $exe --help
& $exe list --filter Calculator
# Discover the PID of the Calculator window using UIA list, then:
& $exe inspect --pid <PID> --depth 3
# Or use the guarded test wrapper:
& 'C:\Users\Public\Documents\RevitUiAutomationPoc\source\scripts\Test-UIA.ps1' -ProcessId <PID>
```

`<PID>` is a placeholder; substitute the actual numeric process ID. Windows Calculator may have UI processes that differ from the launcher, so discover the **UIA window PID**, not an assumed process ID.

`inspect` and `list` are read-only; `screenshot` writes a file locally. Commands `invoke` and `set-value` require both an explicit process ID and the CLI `--allow-action` flag, plus separate user approval for any actual interaction. The flag alone is **not** user approval.

For the supervised Calculator test, capture the before UIA tree, perform only the user-approved action (e.g. 7 + 5 = 12), then inspect the results UIA element and capture after evidence. Do not use Revit, Revizto, or BIMvision for an initial interaction smoke test.

## Multi-machine ChatGPT integration

ChatGPT does **not** automatically execute UIA just because the binary is installed. The required chain is:

```text
ChatGPT session -> Desktop Commander connector -> selected authorized computer
  -> PowerShell -> fixed EXE path -> UI Automation -> target window
```

Use the same ChatGPT account and connected Desktop Commander service on multiple registered machines. First call `list_devices`, choose the correct **online** machine/device ID, and run all commands with that ID. Device IDs are machine/registration specific and must not be hard-coded in shared scripts. The Windows user session must be accessible and compatible with the target desktop, and applications protected by higher integrity levels may be inaccessible without appropriate legitimate permissions. Do not bypass Windows session separation, UAC, or tool path allowlists.

**Desktop Commander access must cover the runtime folder** (and source folder when building/editing). If access is denied, adjust it through supported Desktop Commander configuration with the user's authorization; do not circumvent tool restrictions.

## Development and safety

- Keep all changes in Git with reviewable commits. Modify source only with approval when changes are intended for an existing deployed environment.
- Stage builds, check `--help`, and run Calculator read-only tests before deployment.
- Never commit `bin`, `obj`, `publish`, `evidence`, credentials, captured application screenshots, or machine-specific configuration.
- Preserve the deployed executable and a rollback copy before replacing it.
- This is a proof of concept, **not** a general-purpose remotely exposed service or a guarantee of unattended UI automation.

See [docs/NEW_SESSION_PROMPT.md](docs/NEW_SESSION_PROMPT.md) for the repeatable ChatGPT handoff workflow.
