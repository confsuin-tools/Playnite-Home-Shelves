# Compares opening and closing the Start menu with the taskbar message (WM_SYSCOMMAND SC_TASKLIST)
# against key presses. Don't touch the keyboard or mouse while it runs (about a minute).
# Results are written to test-start-menu-results.txt next to this script.

Add-Type @"
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
public static class StartTest {
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public KEYBDINPUT ki; public long pad; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk; public ushort scan; public uint flags; public uint time; public IntPtr extra; }

    public static void TaskbarMessage() {
        PostMessage(FindWindow("Shell_TrayWnd", null), 0x0112, new IntPtr(0xF130), IntPtr.Zero);
    }
    public static void Key(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); keybd_event(vk, 0, 2, UIntPtr.Zero); }
    public static void Type(char c) {
        var inputs = new INPUT[2];
        inputs[0].type = 1; inputs[0].ki.scan = c; inputs[0].ki.flags = 4;
        inputs[1].type = 1; inputs[1].ki.scan = c; inputs[1].ki.flags = 4 | 2;
        SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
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

# Milliseconds until the condition holds, or -1 after the timeout.
function WaitFor([scriptblock]$condition, [int]$timeout = 1500) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while ($watch.ElapsedMilliseconds -lt $timeout) {
        if (& $condition) { return [int]$watch.ElapsedMilliseconds }
        Start-Sleep -Milliseconds 5
    }
    return -1
}

function OpenStart {
    [StartTest]::TaskbarMessage()
    $ms = WaitFor { [StartTest]::StartInFront() }
    if ($ms -lt 0) { [StartTest]::Key(0x5B); $ms = WaitFor { [StartTest]::StartInFront() } }
    Start-Sleep -Milliseconds 400
    return $ms
}

function EnsureClosed {
    for ($i = 0; $i -lt 3 -and [StartTest]::StartInFront(); $i++) { [StartTest]::Key(0x1B); [void](WaitFor { -not [StartTest]::StartInFront() } 600) }
    Start-Sleep -Milliseconds 400
}

function Report([string]$name, [int[]]$times) {
    $ok = @($times | Where-Object { $_ -ge 0 })
    $line = "{0,-52} {1}/{2} worked" -f $name, $ok.Count, $times.Count
    if ($ok.Count -gt 0) { $line += ("   {0}-{1} ms (avg {2})" -f ($ok | Measure-Object -Minimum).Minimum, ($ok | Measure-Object -Maximum).Maximum, [int](($ok | Measure-Object -Average).Average)) }
    $results.Add($line)
    Write-Host $line
}

Write-Host "Testing the Start menu. Don't touch the keyboard or mouse..."
Start-Sleep -Seconds 2
EnsureClosed

# 1. Opening with the taskbar message
$t = @(); for ($i = 0; $i -lt $runs; $i++) {
    [StartTest]::TaskbarMessage(); $t += WaitFor { [StartTest]::StartInFront() }; Start-Sleep -Milliseconds 400; EnsureClosed }
Report "Open: taskbar message" $t

# 2-5. Closing, with Start just opened and with a letter typed into its search
foreach ($typed in @($false, $true)) {
    foreach ($method in @("taskbar message", "Escape")) {
        $t = @(); $after = @()
        for ($i = 0; $i -lt $runs; $i++) {
            if ((OpenStart) -lt 0) { $t += -1; continue }
            if ($typed) { [StartTest]::Type('a'); Start-Sleep -Milliseconds 400 }
            if ($method -eq "Escape") { [StartTest]::Key(0x1B) } else { [StartTest]::TaskbarMessage() }
            $t += WaitFor { -not [StartTest]::StartInFront() }
            Start-Sleep -Milliseconds 300
            $after += [StartTest]::ForegroundProcess()
            EnsureClosed
        }
        $state = if ($typed) { "after typing" } else { "just opened" }
        Report ("Close ($state): $method") $t
        $results.Add("    in front afterwards: " + (($after | Select-Object -Unique) -join ", "))
    }
}

# 6. The taskbar message with Start already closed (does it open Start instead?)
$t = @(); for ($i = 0; $i -lt $runs; $i++) {
    EnsureClosed; [StartTest]::TaskbarMessage(); $t += WaitFor { [StartTest]::StartInFront() } 800; EnsureClosed }
Report "Start closed, taskbar message opens it" $t

# 7. Two taskbar messages in a row (toggles back closed, or stays open?)
$t = @(); for ($i = 0; $i -lt $runs; $i++) {
    EnsureClosed; [StartTest]::TaskbarMessage(); [StartTest]::TaskbarMessage(); Start-Sleep -Milliseconds 600
    $t += $(if ([StartTest]::StartInFront()) { 0 } else { -1 }); EnsureClosed }
Report "Two taskbar messages at once leave Start open" $t

$path = Join-Path $PSScriptRoot "test-start-menu-results.txt"
$results | Set-Content -Path $path -Encoding UTF8
Write-Host ""
Write-Host "Done. Results saved to $path"
Read-Host "Press Enter to close"
