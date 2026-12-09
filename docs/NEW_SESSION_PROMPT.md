# ChatGPT / Desktop Commander UIA Deployment and Test Prompt

Use this prompt in a new ChatGPT session:

> Use Remote Desktop Commander to inspect and validate the Windows UI Automation tool from https://github.com/LonguniBIM/UiAutomationPoc on the Windows machine I name. Respond in Vietnamese.
>
> Standard installation root on **every machine**: `C:\Users\Public\Documents\RevitUiAutomationPoc`. Runtime executable: `C:\Users\Public\Documents\RevitUiAutomationPoc\publish\RevitUiAutomationPoc.exe`. Repository checkout: `C:\Users\Public\Documents\RevitUiAutomationPoc\source`.
>
> Start by calling Desktop Commander `list_devices`, selecting the explicitly named target **device ID**, verifying its online status and Windows user, and confirming allowed directories. Do not choose a similarly named stale/offline registration. Inspect existing files before proposing changes.
>
> Check the executable SHA-256, the installed .NET runtimes/SDKs, the repository project file, and the actual executable `--help` output. The source targets `net10.0-windows`, x64, with `FlaUI.UIA3` 5.0.0. The published EXE can be self-contained, so do not assume an SDK is required for runtime use.
>
> If source checkout or binary is missing, propose the exact Git clone/build/deployment steps from README. Do not overwrite local work, install dependencies, change system settings, or deploy/replace an EXE without approval. Stage builds and preserve rollback copies.
>
> Smoke test Calculator **read-only first**: `list --filter Calculator`, find the actual UIA window PID, and `inspect --pid <PID> --depth 3`. Capture JSON evidence, exit codes, and exact errors. Only after explicit user approval may you test Calculator input such as 7+5=12 using `invoke --pid <PID> --automation-id <ID> --allow-action`. Capture UIA evidence before and after, and verify `CalculatorResults` or equivalent actually contains the expected result.
>
> Never interact with Revit, Revizto, BIMvision, production data, or any unrelated application during the initial smoke test. Do not bypass Windows permissions, UAC, Desktop Commander allowlists, or session boundaries.
>
> Continue autonomously through safe and feasible checks, and report CP01 connectivity, CP02 binary/source, CP03 dependencies, CP04 launch, CP05 Calculator read-only, CP06 ChatGPT/DC/UIA end-to-end, and CP07 optional approved Calculator interaction. For each, report Expected, Actual, PASS/FAIL/BLOCKED, evidence, and next action. Do not claim success without actual tool output. If blocked, provide exact tool error and last completed checkpoint.

## Constraints to remember

- **Same ChatGPT account** can manage multiple devices only after each is independently connected and authorized through Desktop Commander.
- **Same path** is for operational consistency, not account or security bypass.
- If a GUI session is unavailable, report it and perform only read-only offline checks.
- Installation and runtime changes require explicit approval.
