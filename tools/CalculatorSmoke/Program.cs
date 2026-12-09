using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

internal static class Program
{
    private const string CalculatorFamily = "Microsoft.WindowsCalculator_8wekyb3d8bbwe";
    private const string FrameClass = "ApplicationFrameWindow";
    private const string CoreClass = "Windows.UI.Core.CoreWindow";
    private const string Results = "CalculatorResults";
    private static readonly string[] Buttons = ["clearButton", "num7Button", "plusButton", "num5Button", "equalButton"];
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    internal sealed record WindowKey(long Hwnd, long Frame, int ProcessId, long StartUtcTicks, int SessionId);
    internal sealed record Target(WindowKey Window, string RuntimeId);

    private static int Main(string[] args)
    {
        try
        {
            if (args.SequenceEqual(["--self-test"])) return SelfTest();
            if (args.Length == 0 || args.SequenceEqual(["--help"]))
            {
                Console.WriteLine("""
                Calculator-only validation candidate. No desktop-wide UIA or PID-only commands.
                discover                                  Verify one Microsoft Calculator window
                inspect --target <token>                   Read allowlisted Calculator controls
                smoke --target <token> --allow-action      Authorized Calculator 7 + 5 = 12 only
                --self-test                               Synthetic tests; no live UI
                """);
                return 0;
            }
            var request = Parse(args); // Refuse legacy commands or missing authorization before opening UIA.
            if (!Environment.UserInteractive)
                return Fail("NO_INTERACTIVE_DESKTOP");
            using var uia = new UIA3Automation();
            var native = DiscoverNative();
            var (root, current) = Bind(uia, native);
            if (request.Verb == "discover")
            {
                Print(new { status = "PASS", candidateCount = 1, packageFamily = CalculatorFamily, current.Window, target = Encode(current) });
                return 0;
            }
            RequireSame(request.Pinned, current);
            if (request.Verb == "inspect")
            {
                var summary = Inspect(root, native.ProcessId);
                RequireSame(current, Bind(uia, DiscoverNative()).Target);
                Print(new { status = "PASS", mode = "read-only", packageFamily = CalculatorFamily, current.Window, observed = summary });
                return 0;
            }

            // Only these five controls, all re-resolved in the pinned app root before each invocation.
            var before = Inspect(root, native.ProcessId);
            var transitions = new List<object>();
            var expectedByButton = new decimal[] { 0, 7, 7, 5, 12 };
            for (var step = 0; step < Buttons.Length; step++)
            {
                var id = Buttons[step];
                (root, var refreshed) = Bind(uia, DiscoverNative());
                RequireSame(current, refreshed);
                var control = FindUnique(root, native.ProcessId, id);
                if (control.Properties.ControlType.Value != ControlType.Button ||
                    !control.Properties.IsEnabled.Value || control.Properties.IsOffscreen.Value)
                    throw new InvalidOperationException("CONTROL_NOT_ACTIONABLE");
                var invoke = control.Patterns.Invoke.PatternOrDefault ??
                    throw new InvalidOperationException("INVOKE_PATTERN_REQUIRED");
                RequireSame(current, Bind(uia, VerifyWindow(new IntPtr(native.Hwnd), native.ProcessId)).Target);
                invoke.Invoke();
                string? observed = null;
                for (var retry = 0; retry < 16; retry++)
                {
                    Thread.Sleep(120);
                    (root, refreshed) = Bind(uia, DiscoverNative());
                    RequireSame(current, refreshed);
                    var display = FindUnique(root, native.ProcessId, Results).Properties.Name.Value;
                    if (!IsExpected(display, expectedByButton[step])) continue;
                    observed = display;
                    break;
                }
                if (observed is null) return Fail($"CALCULATOR_TRANSITION_NOT_VERIFIED: step {step + 1}: {id}");
                transitions.Add(new { selector = id, observed });
            }
            (root, var finalTarget) = Bind(uia, DiscoverNative());
            RequireSame(current, finalTarget);
            var after = Inspect(root, native.ProcessId);
            if (!IsExpected(after.Result, 12)) return Fail("CALCULATOR_FINAL_RESULT_NOT_12");
            Print(new { status = "PASS", mode = "interactive", expectation = "7 + 5 = 12", packageFamily = CalculatorFamily, current.Window, before, transitions, after });
            return 0;
        }
        catch (InvalidOperationException ex) { return Fail(ex.Message); }
        catch (Exception ex) { return Fail($"VALIDATION_FAILED: {ex.GetType().Name} (0x{ex.HResult:X8})"); }
    }

    private sealed record Request(string Verb, Target? Pinned);
    private static Request Parse(string[] args) => args.Length switch
    {
        1 when args[0] == "discover" => new("discover", null),
        3 when args[0] == "inspect" && args[1] == "--target" => new("inspect", Decode(args[2])),
        4 when args[0] == "smoke" && args[1] == "--target" && args[3] == "--allow-action" => new("smoke", Decode(args[2])),
        _ => throw new InvalidOperationException("COMMAND_OR_TARGET_NOT_ALLOWED")
    };

    private static WindowKey DiscoverNative()
    {
        // User32 discovery reads HWND, class and PID metadata only. It never creates UIA elements
        // for the desktop or shared frames, reads captions, or enters an unrelated UIA subtree.
        using var self = Process.GetCurrentProcess();
        var candidates = new HashSet<int>();
        foreach (var p in Process.GetProcessesByName("CalculatorApp"))
        {
            using (p)
            {
                try
                {
                    if (p.SessionId == self.SessionId && HasCalculatorIdentity(p.Id)) candidates.Add(p.Id);
                }
                catch (InvalidOperationException) { /* A process exited before validation. */ }
            }
        }
        if (candidates.Count == 0) throw new InvalidOperationException("CALCULATOR_WINDOW_NOT_FOUND");
        var handles = new HashSet<(IntPtr Hwnd, int Pid)>();
        if (!EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            var pid = Owner(hwnd);
            if (candidates.Contains(pid)) handles.Add((hwnd, pid));
            else if (GetClass(hwnd) == FrameClass)
            {
                // Only native ownership metadata from shared frames; never bind to those frames.
                EnumChildWindows(hwnd, (child, _) =>
                {
                    var childPid = Owner(child);
                    if (candidates.Contains(childPid) && IsWindowVisible(child) && GetClass(child) == CoreClass)
                        handles.Add((child, childPid));
                    return true;
                }, IntPtr.Zero);
            }
            return true;
        }, IntPtr.Zero)) throw new InvalidOperationException("NATIVE_DISCOVERY_FAILED");
        return Choose(handles.Select(h => VerifyWindow(h.Hwnd, h.Pid)).ToArray());
    }

    private static WindowKey Choose(IReadOnlyList<WindowKey> windows) => windows.Count switch
    {
        1 => windows[0],
        0 => throw new InvalidOperationException("CALCULATOR_WINDOW_NOT_FOUND"),
        _ => throw new InvalidOperationException("CALCULATOR_WINDOW_AMBIGUOUS")
    };

    private static WindowKey VerifyWindow(IntPtr hwnd, int pid)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || !IsWindowVisible(hwnd) || Owner(hwnd) != pid ||
            !HasCalculatorIdentity(pid))
            throw new InvalidOperationException("CALCULATOR_IDENTITY_CHANGED");
        var frame = GetAncestor(hwnd, 2); // GA_ROOT (not GA_ROOTOWNER)
        if (frame == IntPtr.Zero || (frame != hwnd &&
            (GetClass(frame) != FrameClass || GetClass(hwnd) != CoreClass || !IsWindowVisible(frame))))
            throw new InvalidOperationException("CALCULATOR_ROOT_RELATION_CHANGED");
        using var app = Process.GetProcessById(pid);
        using var self = Process.GetCurrentProcess();
        if (app.SessionId != self.SessionId || app.HasExited)
            throw new InvalidOperationException("CALCULATOR_SESSION_CHANGED");
        return new(hwnd.ToInt64(), frame.ToInt64(), pid, app.StartTime.ToUniversalTime().Ticks, app.SessionId);
    }

    private static (AutomationElement Root, Target Target) Bind(UIA3Automation uia, WindowKey win)
    {
        if (VerifyWindow(new IntPtr(win.Hwnd), win.ProcessId) != win)
            throw new InvalidOperationException("CALCULATOR_IDENTITY_CHANGED");
        var root = uia.FromHandle(new IntPtr(win.Hwnd));
        if (root.Properties.ProcessId.Value != win.ProcessId ||
            root.Properties.NativeWindowHandle.Value.ToInt64() != win.Hwnd ||
            root.FrameworkAutomationElement is not UIA3FrameworkAutomationElement framework)
            throw new InvalidOperationException("UIA_ROOT_MISMATCH");
        var runtime = framework.NativeElement.GetRuntimeId();
        if (runtime is null || runtime.Length == 0) throw new InvalidOperationException("UIA_ROOT_RUNTIME_ID_MISSING");
        if (VerifyWindow(new IntPtr(win.Hwnd), win.ProcessId) != win)
            throw new InvalidOperationException("CALCULATOR_IDENTITY_CHANGED");
        return (root, new(win, string.Join(",", runtime)));
    }

    private sealed record Observation(string Result, string[] Controls);
    private static Observation Inspect(AutomationElement root, int owner)
    {
        var display = FindUnique(root, owner, Results);
        foreach (var id in Buttons)
        {
            var button = FindUnique(root, owner, id);
            if (button.Properties.ControlType.Value != ControlType.Button)
                throw new InvalidOperationException("CALCULATOR_STANDARD_CONTROLS_NOT_FOUND");
        }
        // The only UI text returned is the application's Calculator result, never a window dump.
        var name = display.Properties.Name.Value;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120)
            throw new InvalidOperationException("CALCULATOR_RESULT_INVALID");
        return new(name, [Results, .. Buttons]);
    }

    private static AutomationElement FindUnique(AutomationElement root, int owner, string id)
    {
        if (id != Results && !Buttons.Contains(id, StringComparer.Ordinal))
            throw new InvalidOperationException("CONTROL_NOT_ALLOWED");
        var items = root.FindAllDescendants(cf => cf.ByAutomationId(id).And(cf.ByProcessId(owner)));
        if (items.Length != 1) throw new InvalidOperationException($"CALCULATOR_CONTROL_COUNT: {id}={items.Length}");
        var item = items[0];
        if (item.Properties.ProcessId.Value != owner || item.Properties.AutomationId.Value != id)
            throw new InvalidOperationException("CALCULATOR_CONTROL_IDENTITY_CHANGED");
        return item;
    }

    private static bool IsExpected(string display, decimal expected)
    {
        // English Calculator UI. Refuse ambiguous formats rather than scanning for a substring.
        const string prefix = "Display is ";
        var number = display.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? display[prefix.Length..] : display;
        return decimal.TryParse(number, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var value) && value == expected;
    }

    private static string Encode(Target t) => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(t));
    private static Target Decode(string token)
    {
        if (token.Length > 1024) throw new InvalidOperationException("INVALID_TARGET");
        try
        {
            var t = JsonSerializer.Deserialize<Target>(Convert.FromBase64String(token));
            if (t is null || t.Window is null || t.Window.Hwnd <= 0 || t.Window.Frame <= 0 ||
                t.Window.ProcessId <= 0 || t.Window.StartUtcTicks <= 0 || t.Window.SessionId <= 0 ||
                string.IsNullOrWhiteSpace(t.RuntimeId)) throw new InvalidOperationException("INVALID_TARGET");
            return t;
        }
        catch (FormatException) { throw new InvalidOperationException("INVALID_TARGET"); }
        catch (JsonException) { throw new InvalidOperationException("INVALID_TARGET"); }
    }

    private static void RequireSame(Target? expected, Target actual)
    {
        if (expected != actual) throw new InvalidOperationException("TARGET_STALE_OR_MISMATCH");
    }

    private static int SelfTest()
    {
        int passed = 0;
        var w = new WindowKey(101, 100, 10, 2345, 4);
        var t = new Target(w, "42,101");
        var token = Encode(t);
        Check("single window", Choose([w]) == w);
        Reject("no window", () => Choose([]), "CALCULATOR_WINDOW_NOT_FOUND");
        Reject("two windows even with same frame and process", () => Choose([w, w with { Hwnd = 102 }]), "CALCULATOR_WINDOW_AMBIGUOUS");
        Check("explicit target round trip", Parse(["inspect", "--target", token]).Pinned == t);
        Reject("PID only", () => Parse(["inspect", "--pid", "10"]), "COMMAND_OR_TARGET_NOT_ALLOWED");
        Reject("no action flag", () => Parse(["smoke", "--target", token]), "COMMAND_OR_TARGET_NOT_ALLOWED");
        Reject("arbitrary invoke", () => Parse(["invoke", "--target", token, "--allow-action"]), "COMMAND_OR_TARGET_NOT_ALLOWED");
        Reject("screen capture not supported", () => Parse(["screenshot"]), "COMMAND_OR_TARGET_NOT_ALLOWED");
        Reject("malformed target", () => Parse(["inspect", "--target", "!"]), "INVALID_TARGET");
        Reject("reused process", () => RequireSame(t, t with { Window = w with { StartUtcTicks = 2346 } }), "TARGET_STALE_OR_MISMATCH");
        Reject("different session", () => RequireSame(t, t with { Window = w with { SessionId = 5 } }), "TARGET_STALE_OR_MISMATCH");
        Reject("moved to another frame", () => RequireSame(t, t with { Window = w with { Frame = 103 } }), "TARGET_STALE_OR_MISMATCH");
        Reject("root replaced", () => RequireSame(t, t with { RuntimeId = "42,102" }), "TARGET_STALE_OR_MISMATCH");
        Check("decimal equality, not substring", IsExpected("Display is 12", 12) && IsExpected("12", 12) && !IsExpected("312", 12) && !IsExpected("12 +", 12));
        Check("stale 12 cannot pass the clear or digit checkpoints", !IsExpected("Display is 12", 0) && !IsExpected("12", 7) && IsExpected("Display is 5", 5));
        Console.WriteLine($"SELF_TEST_PASS={passed}");
        return 0;

        void Check(string name, bool ok) { if (!ok) throw new InvalidOperationException($"SELF_TEST_FAILED: {name}"); passed++; Console.WriteLine($"PASS {name}"); }
        void Reject(string name, Action call, string reason)
        {
            try { call(); }
            catch (InvalidOperationException ex) when (ex.Message == reason) { Check(name, true); return; }
            Check(name, false);
        }
    }

    private static bool HasCalculatorIdentity(int pid)
    {
        var h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return false;
        try
        {
            uint count = 128;
            var buf = new StringBuilder((int)count);
            return GetPackageFamilyName(h, ref count, buf) == 0 &&
                string.Equals(buf.ToString(), CalculatorFamily, StringComparison.Ordinal);
        }
        finally { CloseHandle(h); }
    }
    private static int Owner(IntPtr hwnd) { GetWindowThreadProcessId(hwnd, out int pid); return pid; }
    private static string GetClass(IntPtr hwnd) { var buf = new StringBuilder(256); return GetClassName(hwnd, buf, buf.Capacity) > 0 ? buf.ToString() : ""; }
    private static void Print(object value) => Console.WriteLine(JsonSerializer.Serialize(value, JsonOptions));
    private static int Fail(string code) { Print(new { status = "FAIL", code }); return 2; }

    private delegate bool EnumWindowCallback(IntPtr hwnd, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EnumWindows(EnumWindowCallback callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowCallback callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int maxCount);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int GetPackageFamilyName(IntPtr process, ref uint length, StringBuilder name);
}
