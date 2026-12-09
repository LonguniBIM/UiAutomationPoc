using System.Diagnostics;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

internal static class Program
{
    private const int MaxElements = 800;

    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            PrintHelp();
            return 0;
        }

        try
        {
            using var automation = new UIA3Automation();
            var command = args[0].ToLowerInvariant();

            return command switch
            {
                "list" => ListWindows(automation, args),
                "inspect" => Inspect(automation, args),
                "screenshot" => Screenshot(automation, args),
                "set-value" => SetValue(automation, args),
                "invoke" => Invoke(automation, args),
                _ => Fail($"Unknown command: {args[0]}")
            };
        }
        catch (Exception ex)
        {
            return Fail(ex.ToString());
        }
    }

    private static int ListWindows(UIA3Automation automation, string[] args)
    {
        var filter = GetArg(args, "--filter");
        var desktop = automation.GetDesktop();
        var windows = desktop.FindAllChildren(cf => cf.ByControlType(ControlType.Window))
            .Select(Snapshot)
            .Where(x => string.IsNullOrWhiteSpace(filter) ||
                        Contains(x.Name, filter) ||
                        Contains(x.ClassName, filter) ||
                        Contains(x.AutomationId, filter))
            .OrderBy(x => x.ProcessId)
            .ThenBy(x => x.Name)
            .ToArray();

        WriteJson(new
        {
            success = true,
            command = "list",
            count = windows.Length,
            windows
        });
        return 0;
    }

    private static int Inspect(UIA3Automation automation, string[] args)
    {
        var pid = GetRequiredInt(args, "--pid");
        var depth = GetOptionalInt(args, "--depth", 4);
        var process = Process.GetProcessById(pid);
        var sessionId = process.SessionId;

        var roots = FindTopWindows(automation, pid);
        if (roots.Length == 0)
        {
            return Fail($"No UIA top-level window found for PID {pid}.");
        }

        var items = new List<ElementInfo>();
        var truncated = false;

        foreach (var root in roots)
        {
            Walk(root, 0, depth, items, ref truncated);
            if (items.Count >= MaxElements) break;
        }

        WriteJson(new
        {
            success = true,
            command = "inspect",
            pid,
            sessionId,
            processName = process.ProcessName,
            processPath = Safe(() => process.MainModule?.FileName),
            rootCount = roots.Length,
            maxDepth = depth,
            elementCount = items.Count,
            truncated,
            elements = items
        });
        return 0;
    }

    private static int Screenshot(UIA3Automation automation, string[] args)
    {
        var pid = GetRequiredInt(args, "--pid");
        var output = GetArg(args, "--out");
        if (string.IsNullOrWhiteSpace(output))
        {
            return Fail("--out is required.");
        }

        var roots = FindTopWindows(automation, pid);
        if (roots.Length == 0)
        {
            return Fail($"No UIA top-level window found for PID {pid}.");
        }

        var index = GetOptionalInt(args, "--window-index", 0);
        if (index < 0 || index >= roots.Length)
        {
            return Fail($"--window-index must be between 0 and {roots.Length - 1}.");
        }

        var fullPath = Path.GetFullPath(output);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        Capture.Element(roots[index]).ToFile(fullPath);

        WriteJson(new
        {
            success = true,
            command = "screenshot",
            pid,
            windowIndex = index,
            window = Snapshot(roots[index]),
            outputPath = fullPath,
            exists = File.Exists(fullPath),
            size = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0
        });
        return 0;
    }


    private static int SetValue(UIA3Automation automation, string[] args)
    {
        if (!HasFlag(args, "--allow-action"))
        {
            return Fail("Refusing UI action without explicit --allow-action.");
        }

        var pid = GetRequiredInt(args, "--pid");
        var automationId = GetArg(args, "--automation-id");
        var name = GetArg(args, "--name");
        var value = GetArg(args, "--value");

        if (string.IsNullOrWhiteSpace(automationId) && string.IsNullOrWhiteSpace(name))
        {
            return Fail("Provide --automation-id and/or --name.");
        }

        if (value is null)
        {
            return Fail("--value is required.");
        }

        var roots = FindTopWindows(automation, pid);
        if (roots.Length == 0)
        {
            return Fail($"No UIA top-level window found for PID {pid}.");
        }

        var matches = new List<AutomationElement>();
        foreach (var root in roots)
        {
            IEnumerable<AutomationElement> all = new[] { root };
            try
            {
                all = all.Concat(root.FindAllDescendants());
            }
            catch
            {
                // Keep root-only fallback.
            }

            foreach (var element in all)
            {
                var snap = Snapshot(element);
                if (!string.IsNullOrWhiteSpace(automationId) &&
                    !string.Equals(snap.AutomationId, automationId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(name) &&
                    !string.Equals(snap.Name, name, StringComparison.Ordinal))
                {
                    continue;
                }

                matches.Add(element);
            }
        }

        if (matches.Count == 0)
        {
            return Fail("No matching element found.");
        }

        if (matches.Count > 1)
        {
            WriteJson(new
            {
                success = false,
                error = "Selector is ambiguous; refusing action.",
                matchCount = matches.Count,
                matches = matches.Take(25).Select(Snapshot).ToArray()
            });
            return 3;
        }

        var target = matches[0];
        var before = Snapshot(target);

        if (!before.IsEnabled)
        {
            return Fail("Target is disabled.");
        }

        var valuePattern = target.Patterns.Value.PatternOrDefault;
        if (valuePattern is null)
        {
            return Fail("Target does not support ValuePattern.");
        }

        valuePattern.SetValue(value);
        Thread.Sleep(150);

        WriteJson(new
        {
            success = true,
            command = "set-value",
            pid,
            selector = new { automationId, name },
            targetBefore = before,
            action = "ValuePattern.SetValue",
            value
        });
        return 0;
    }

    private static int Invoke(UIA3Automation automation, string[] args)
    {
        if (!HasFlag(args, "--allow-action"))
        {
            return Fail("Refusing UI action without explicit --allow-action.");
        }

        var pid = GetRequiredInt(args, "--pid");
        var automationId = GetArg(args, "--automation-id");
        var name = GetArg(args, "--name");

        if (string.IsNullOrWhiteSpace(automationId) && string.IsNullOrWhiteSpace(name))
        {
            return Fail("Provide --automation-id and/or --name.");
        }

        var roots = FindTopWindows(automation, pid);
        if (roots.Length == 0)
        {
            return Fail($"No UIA top-level window found for PID {pid}.");
        }

        var matches = new List<AutomationElement>();
        foreach (var root in roots)
        {
            IEnumerable<AutomationElement> all = new[] { root };
            try
            {
                all = all.Concat(root.FindAllDescendants());
            }
            catch
            {
                // Keep root-only fallback.
            }

            foreach (var element in all)
            {
                var snap = Snapshot(element);
                if (!string.IsNullOrWhiteSpace(automationId) &&
                    !string.Equals(snap.AutomationId, automationId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(name) &&
                    !string.Equals(snap.Name, name, StringComparison.Ordinal))
                {
                    continue;
                }

                matches.Add(element);
            }
        }

        if (matches.Count == 0)
        {
            return Fail("No matching element found.");
        }

        if (matches.Count > 1)
        {
            WriteJson(new
            {
                success = false,
                error = "Selector is ambiguous; refusing action.",
                matchCount = matches.Count,
                matches = matches.Take(25).Select(Snapshot).ToArray()
            });
            return 3;
        }

        var target = matches[0];
        var before = Snapshot(target);
        var invokePattern = target.Patterns.Invoke.PatternOrDefault;
        if (invokePattern is null)
        {
            return Fail("Target does not support InvokePattern.");
        }

        invokePattern.Invoke();
        Thread.Sleep(250);

        WriteJson(new
        {
            success = true,
            command = "invoke",
            pid,
            selector = new { automationId, name },
            targetBefore = before,
            action = "InvokePattern.Invoke"
        });
        return 0;
    }

    private static AutomationElement[] FindTopWindows(UIA3Automation automation, int pid)
    {
        var desktop = automation.GetDesktop();
        AutomationElement[] windows;

        try
        {
            windows = desktop.FindAllChildren(
                cf => cf.ByControlType(ControlType.Window).And(cf.ByProcessId(pid)));
        }
        catch
        {
            windows = Array.Empty<AutomationElement>();
        }

        if (windows.Length > 0) return windows;

        return desktop.FindAllChildren(cf => cf.ByControlType(ControlType.Window))
            .Where(x => SafeInt(() => x.Properties.ProcessId.ValueOrDefault) == pid)
            .ToArray();
    }

    private static void Walk(
        AutomationElement element,
        int depth,
        int maxDepth,
        List<ElementInfo> items,
        ref bool truncated)
    {
        if (items.Count >= MaxElements)
        {
            truncated = true;
            return;
        }

        items.Add(new ElementInfo(depth, Snapshot(element)));
        if (depth >= maxDepth) return;

        AutomationElement[] children;
        try
        {
            children = element.FindAllChildren();
        }
        catch
        {
            return;
        }

        foreach (var child in children)
        {
            Walk(child, depth + 1, maxDepth, items, ref truncated);
            if (truncated) return;
        }
    }

    private static ElementSnapshot Snapshot(AutomationElement element)
    {
        return new ElementSnapshot(
            SafeInt(() => element.Properties.ProcessId.ValueOrDefault),
            Safe(() => element.Properties.Name.ValueOrDefault) ?? "",
            Safe(() => element.Properties.AutomationId.ValueOrDefault) ?? "",
            Safe(() => element.Properties.ClassName.ValueOrDefault) ?? "",
            Safe(() => element.Properties.ControlType.ValueOrDefault.ToString()) ?? "",
            Safe(() => element.Properties.FrameworkId.ValueOrDefault) ?? "",
            SafeBool(() => element.Properties.IsEnabled.ValueOrDefault),
            SafeBool(() => element.Properties.IsOffscreen.ValueOrDefault),
            Safe(() => element.Properties.BoundingRectangle.ValueOrDefault.ToString()) ?? "",
            Safe(() => element.Properties.NativeWindowHandle.ValueOrDefault.ToString()) ?? "");
    }

    private static string? GetArg(string[] args, string key)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static int GetRequiredInt(string[] args, string key)
    {
        var raw = GetArg(args, key);
        if (!int.TryParse(raw, out var value))
        {
            throw new ArgumentException($"{key} requires an integer value.");
        }
        return value;
    }

    private static int GetOptionalInt(string[] args, string key, int fallback)
    {
        var raw = GetArg(args, key);
        return int.TryParse(raw, out var value) ? value : fallback;
    }

    private static bool HasFlag(string[] args, string flag) =>
        args.Any(x => string.Equals(x, flag, StringComparison.OrdinalIgnoreCase));

    private static bool Contains(string? value, string needle) =>
        value?.Contains(needle, StringComparison.OrdinalIgnoreCase) == true;

    private static string? Safe(Func<string?> getter)
    {
        try { return getter(); } catch { return null; }
    }

    private static int SafeInt(Func<int> getter)
    {
        try { return getter(); } catch { return 0; }
    }

    private static bool SafeBool(Func<bool> getter)
    {
        try { return getter(); } catch { return false; }
    }

    private static void WriteJson(object value)
    {
        Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions
        {
            WriteIndented = true
        }));
    }

    private static int Fail(string message)
    {
        WriteJson(new { success = false, error = message });
        return 2;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
RevitUiAutomationPoc - throwaway FlaUI/UIA3 prototype

Commands:
  list [--filter text]
  inspect --pid <pid> [--depth <n>]
  screenshot --pid <pid> --out <file.png> [--window-index <n>]
  set-value --pid <pid> (--automation-id <id> | --name <name>) --value <text> --allow-action
  invoke --pid <pid> (--automation-id <id> | --name <name>) --allow-action

Safety:
  - No action command runs without --allow-action.
  - PID is always explicit.
  - This prototype never terminates the target process.
""");
    }

    private sealed record ElementSnapshot(
        int ProcessId,
        string Name,
        string AutomationId,
        string ClassName,
        string ControlType,
        string FrameworkId,
        bool IsEnabled,
        bool IsOffscreen,
        string BoundingRectangle,
        string NativeWindowHandle);

    private sealed record ElementInfo(int Depth, ElementSnapshot Element);
}
