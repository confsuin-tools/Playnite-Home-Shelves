# Tries different ways of closing Start when Windows Search (SearchHost) is the part in front, which is what
# happens when Start is opened with the Win key. Don't touch the keyboard or mouse while it runs (about a minute).
# Results are written to test-search-close-results.txt next to this script.

Add-Type @"
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
public static class SearchTest {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public KEYBDINPUT ki; public long pad; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk; public ushort scan; public uint flags; public uint time; public IntPtr extra; }

    public static void TaskbarMessage() { PostMessage(FindWindow("Shell_TrayWnd", null), 0x0112, new IntPtr(0xF130), IntPtr.Zero); }
    public static void Key(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero); }
    public static void PostEscape() {
        var h = GetForegroundWindow();
        PostMessage(h, 0x0100, new IntPtr(0x1B), new IntPtr(0x00010001));
        PostMessage(h, 0x0101, new IntPtr(0x1B), new IntPtr(unchecked((int)0xC0010001)));
    }
    public static void PostClose() { PostMessage(GetForegroundWindow(), 0x0112, new IntPtr(0xF060), IntPtr.Zero); }
    public static IntPtr Home;
    public static void FocusHome() {
        var inputs = new INPUT[1]; inputs[0].type = 1;
        SendInput(1, inputs, Marshal.SizeOf(typeof(INPUT)));
        SetForegroundWindow(Home);
    }
    public static string ForegroundProcess() {
        uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        try { return Process.GetProcessById((int)pid).ProcessName; } catch { return ""; }
    }
    public static bool StartInFront() {
        var p = ForegroundProcess();
        return p.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase) || p.Equals("SearchHost", StringComparison.OrdinalIgnoreCase);
    }
}
"@

$runs = 5
$results = New-Object System.Collections.Generic.List[string]

function WaitFor([scriptblock]$condition, [int]$timeout = 1500) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.ElapsedMilliseconds -lt $timeout) {
        if (& $condition) { return [int]$watch.ElapsedMilliseconds }
        Start-Sleep -Milliseconds 5
    }
    return -1
}

function EnsureClosed {
    for ($i = 0; $i -lt 3 -and [SearchTest]::StartInFront(); $i++) { [SearchTest]::Key(0x1B); [void](WaitFor { -not [SearchTest]::StartInFront() } 800) }
    Start-Sleep -Milliseconds 500
}

$opened = New-Object System.Collections.Generic.List[string]
function OpenWithWin {
    [SearchTest]::Key(0x5B)
    $ms = WaitFor { [SearchTest]::StartInFront() }
    Start-Sleep -Milliseconds 400
    $opened.Add([SearchTest]::ForegroundProcess())
    return $ms
}

function Attempt([string]$name, [scriptblock]$close) {
    $t = @(); $after = @()
    for ($i = 0; $i -lt $runs; $i++) {
        if ((OpenWithWin) -lt 0) { $t += -1; continue }
        & $close
        $t += WaitFor { -not [SearchTest]::StartInFront() }
        Start-Sleep -Milliseconds 300
        $after += [SearchTest]::ForegroundProcess()
        EnsureClosed
    }
    $ok = @($t | Where-Object { $_ -ge 0 })
    $line = "{0,-46} {1}/{2} closed it" -f $name, $ok.Count, $t.Count
    if ($ok.Count -gt 0) { $line += ("   {0}-{1} ms (avg {2})" -f ($ok | Measure-Object -Minimum).Minimum, ($ok | Measure-Object -Maximum).Maximum, [int](($ok | Measure-Object -Average).Average)) }
    $results.Add($line)
    $results.Add("    in front afterwards: " + (($after | Select-Object -Unique) -join ", "))
    Write-Host $line
}

Write-Host "Testing ways to close Windows Search. Don't touch the keyboard or mouse..."
Start-Sleep -Seconds 2
EnsureClosed
[SearchTest]::Home = [SearchTest]::GetForegroundWindow()

Attempt "Escape key (current way)"                { [SearchTest]::Key(0x1B) }
Attempt "Taskbar message once"                    { [SearchTest]::TaskbarMessage() }
Attempt "Taskbar message twice, 100 ms apart"     { [SearchTest]::TaskbarMessage(); Start-Sleep -Milliseconds 100; [SearchTest]::TaskbarMessage() }
Attempt "Escape posted to the search window"      { [SearchTest]::PostEscape() }
Attempt "Close command posted to the search window" { [SearchTest]::PostClose() }
Attempt "Focusing another window"                 { [SearchTest]::FocusHome() }

# Start must still open normally afterwards.
$check = OpenWithWin
$results.Add("Start still opens afterwards: " + $(if ($check -ge 0) { "yes ($check ms)" } else { "NO" }))
EnsureClosed
$results.Insert(0, "In front right after opening with Win: " + (($opened | Select-Object -Unique) -join ", "))

$path = Join-Path $PSScriptRoot "test-search-close-results.txt"
$results | Set-Content -Path $path -Encoding UTF8
Write-Host ""
Write-Host "Done. Results saved to $path"
Read-Host "Press Enter to close"
