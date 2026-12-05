# Checks whether the quick search briefly shows its previous search when it opens again.
# Home Shelves ignores simulated key presses, so the typing is done by hand: while this runs, do this three times:
#   open the Start menu, type "powershell", press Escape, then open the Start menu again and type "n".
# Every time the quick search comes to the front, screenshots are taken for 1.5 seconds. Screenshots go to the
# test-quick-search-flash folder next to this script, and their timings to test-quick-search-flash-results.txt.

Add-Type -AssemblyName System.Drawing, System.Windows.Forms
Add-Type @"
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
public static class FlashTest {
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    public static string ForegroundProcess() {
        uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        try { return Process.GetProcessById((int)pid).ProcessName; } catch { return ""; }
    }
}
"@

$folder = Join-Path $PSScriptRoot "test-quick-search-flash"
$resultsFile = Join-Path $PSScriptRoot "test-quick-search-flash-results.txt"
if (Test-Path $folder) { Remove-Item (Join-Path $folder "*") } else { New-Item -ItemType Directory -Path $folder | Out-Null }
$results = New-Object System.Collections.Generic.List[string]

if (-not (Get-Process -Name "Playnite.DesktopApp" -ErrorAction SilentlyContinue)) {
    Write-Host "Playnite isn't running. Start it and run this again."
    exit 1
}

$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$seconds = 60
Write-Host "Recording for $seconds seconds. Three times: open Start, type powershell, press Escape, open Start, type n, press Escape."
$watch = [Diagnostics.Stopwatch]::StartNew()
$wasPlaynite = [FlashTest]::ForegroundProcess() -eq "Playnite.DesktopApp"
$burst = 0
while ($watch.Elapsed.TotalSeconds -lt $seconds) {
    $isPlaynite = [FlashTest]::ForegroundProcess() -eq "Playnite.DesktopApp"
    if ($isPlaynite -and -not $wasPlaynite) {
        $burst++
        $start = $watch.ElapsedMilliseconds
        $frames = New-Object System.Collections.Generic.List[object]
        while ($watch.ElapsedMilliseconds - $start -lt 1500) {
            $full = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
            $g = [System.Drawing.Graphics]::FromImage($full)
            $g.CopyFromScreen($screen.Location, [System.Drawing.Point]::Empty, $screen.Size)
            $g.Dispose()
            $small = New-Object System.Drawing.Bitmap ([int]($screen.Width / 2)), ([int]($screen.Height / 2))
            $g = [System.Drawing.Graphics]::FromImage($small)
            $g.DrawImage($full, 0, 0, $small.Width, $small.Height)
            $g.Dispose(); $full.Dispose()
            $frames.Add(@{ Ms = $watch.ElapsedMilliseconds - $start; Image = $small })
        }
        $i = 0
        foreach ($f in $frames) {
            $name = "open{0}-{1:00}-{2}ms.jpg" -f $burst, $i, $f.Ms
            $f.Image.Save((Join-Path $folder $name), [System.Drawing.Imaging.ImageFormat]::Jpeg)
            $f.Image.Dispose()
            $i++
        }
        $results.Add("Quick search came to the front at $([int]($start / 1000)) s: $i screenshots over 1.5 s")
        Write-Host "Captured opening $burst."
        $isPlaynite = [FlashTest]::ForegroundProcess() -eq "Playnite.DesktopApp"
    }
    $wasPlaynite = $isPlaynite
    Start-Sleep -Milliseconds 10
}

if ($burst -eq 0) { $results.Add("The quick search never came to the front.") }
$results | Set-Content -Path $resultsFile
Write-Host "Done. Results are in test-quick-search-flash-results.txt and the test-quick-search-flash folder."
