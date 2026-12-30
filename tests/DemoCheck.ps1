#requires -Version 5.1
# Windows PowerShell, no external packages. Only the copied --demo process
# is inspected. No mouse input, focus changes, SendKeys or desktop capture.
[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase

if (-not ('GlanceDemo.Native' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GlanceDemo {
    public static class Native {
        [StructLayout(LayoutKind.Sequential)]
        public struct Rect {
            public int Left, Top, Right, Bottom;
            public int Width { get { return Right - Left; } }
            public int Height { get { return Bottom - Top; } }
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo {
            public int Size;
            public Rect Bounds, Work;
            public int Flags;
        }
        delegate bool WindowCallback(IntPtr window, IntPtr unused);
        [DllImport("user32.dll")] static extern bool EnumThreadWindows(int id, WindowCallback callback, IntPtr unused);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int size);
        [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int index);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect rect);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr h, ref MonitorInfo info);

        public static bool Owns(IntPtr h, int pid, string title) {
            int actual;
            if (h == IntPtr.Zero || GetWindowThreadProcessId(h, out actual) == 0 ||
                actual != pid || !IsWindowVisible(h)) return false;
            var text = new StringBuilder(100);
            return GetWindowText(h, text, text.Capacity) == title.Length && text.ToString() == title;
        }
        public static IntPtr[] VisibleWindows(Process child) {
            if (child.HasExited) return new IntPtr[0];
            child.Refresh();
            var visible = new List<IntPtr>();
            foreach (ProcessThread thread in child.Threads) {
                EnumThreadWindows(thread.Id, delegate(IntPtr h, IntPtr _) {
                    int actual;
                    GetWindowThreadProcessId(h, out actual);
                    if (actual == child.Id && IsWindowVisible(h)) visible.Add(h);
                    return true;
                }, IntPtr.Zero);
            }
            return visible.ToArray();
        }
        public static IntPtr Find(Process child, string title) {
            foreach (var h in VisibleWindows(child)) if (Owns(h, child.Id, title)) return h;
            return IntPtr.Zero;
        }
        public static double Scale(IntPtr h) { return GetDpiForWindow(h) / 96.0; }
        public static bool Pinned(IntPtr h) { return (GetWindowLongW(h, -20) & 8) != 0; }
        public static Rect Bounds(IntPtr h) {
            Rect r;
            if (!GetWindowRect(h, out r)) throw new InvalidOperationException("No demo rectangle.");
            return r;
        }
        public static bool OnPrimary(IntPtr h) {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfoW(MonitorFromWindow(h, 0), ref info) || (info.Flags & 1) == 0) return false;
            Rect r = Bounds(h);
            return r.Width > 0 && r.Height > 0 && r.Top >= info.Work.Top - 1 &&
                r.Left >= info.Work.Left - 1 && r.Right <= info.Work.Right + 1 && r.Bottom <= info.Work.Bottom + 1;
        }
    }
}
'@
}

$projectTitle = 'ThreadGlance Demo'
$chatTitle = 'ThreadGlance Chats Demo'
$camp = [string][char]0x9732 + [char]0x8425
# Keep the source ASCII for Windows PowerShell 5.1 on all system code pages.
$demoNotice = -join [char[]]@(0x8FD9,0x662F,0x6F14,0x793A,0x6570,0x636E,0xFF0C,
    0x672A,0x6253,0x5F00,0x5BF9,0x8BDD,0x3002)
$noResults = -join [char[]]@(0x6CA1,0x6709,0x5339,0x914D,0x7684,0x804A,0x5929)
$script:checks = 0

function Wait-GlanceState([string] $Label, [scriptblock] $Condition, [int] $Timeout = 4500) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        if ($child.HasExited) { throw "Demo exited unexpectedly during $Label." }
        try {
            if (& $Condition) {
                $script:checks++
                Write-Output "PASS  $Label"
                return
            }
        } catch [System.Windows.Automation.ElementNotAvailableException] {
            # WPF replaces row elements while filtering.
        }
        Start-Sleep -Milliseconds 65
    } while ($timer.ElapsedMilliseconds -lt $Timeout)
    throw "Timed out during $Label."
}

function Find-GlanceHandle([string] $Title) {
    return [GlanceDemo.Native]::Find($child, $Title)
}

function Get-GlanceRoot([string] $Title) {
    $handle = Find-GlanceHandle $Title
    if ($handle -eq [IntPtr]::Zero) { return }
    $element = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
    if ($null -eq $element -or $element.Current.ProcessId -ne $child.Id -or
        -not [GlanceDemo.Native]::Owns($handle, $child.Id, $Title)) {
        throw 'Refusing to access a window outside the isolated demo.'
    }
    return $element
}

function Find-GlanceControl([string] $Title, [string] $Id) {
    $element = Get-GlanceRoot $Title
    if ($null -eq $element) { return }
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    return $element.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Get-GlancePattern([string] $Title, [string] $Id, $Pattern) {
    $control = Find-GlanceControl $Title $Id
    if ($null -eq $control -or $control.Current.ProcessId -ne $child.Id -or
        $control.Current.AutomationId -cne $Id -or $control.Current.IsOffscreen -or
        -not $control.Current.IsEnabled -or $child.HasExited) {
        throw "Demo control unavailable or unsafe: $Id"
    }
    return $control.GetCurrentPattern($Pattern)
}

function Invoke-GlanceButton([string] $Title, [string] $Id) {
    $pattern = Get-GlancePattern $Title $Id ([System.Windows.Automation.InvokePattern]::Pattern)
    $pattern.Invoke()
}

function Find-GlanceWidthItem {
    # WPF hosts the context menu in a separate, untitled popup HWND.
    $criteria = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'Compact')
    foreach ($h in [GlanceDemo.Native]::VisibleWindows($child)) {
        $element = [System.Windows.Automation.AutomationElement]::FromHandle($h)
        if (!$element -or $element.Current.ProcessId -ne $child.Id) { continue }
        $item = $element.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $criteria)
        if ($item -and $item.Current.ProcessId -eq $child.Id -and !$item.Current.IsOffscreen -and
            $item.Current.IsEnabled -and $item.Current.ControlType -eq [System.Windows.Automation.ControlType]::MenuItem) {
            return $item
        }
    }
}

function Set-GlanceSearch([string] $Value) {
    $pattern = Get-GlancePattern $chatTitle 'ChatSearch' ([System.Windows.Automation.ValuePattern]::Pattern)
    $pattern.SetValue($Value)
}

function Get-GlanceRows([string] $Title, [string] $Prefix) {
    $rootElement = Get-GlanceRoot $Title
    if ($null -eq $rootElement) { return }
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    $all = $rootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
    foreach ($item in $all) {
        if ($item.Current.ProcessId -eq $child.Id -and $item.Current.AutomationId -match ('^' + $Prefix + '\d+$')) {
            $item
        }
    }
}

function Test-GlanceText([string] $Title, [string] $Expected) {
    $rootElement = Get-GlanceRoot $Title
    if ($null -eq $rootElement) { return $false }
    $all = $rootElement.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($item in $all) {
        if ($item.Current.ProcessId -eq $child.Id -and -not $item.Current.IsOffscreen -and
            $item.Current.Name -ceq $Expected) { return $true }
    }
    return $false
}

function Test-GlanceLayout {
    $p = Find-GlanceHandle $projectTitle
    $c = Find-GlanceHandle $chatTitle
    if (-not [GlanceDemo.Native]::OnPrimary($p) -or -not [GlanceDemo.Native]::OnPrimary($c)) { return $false }
    $left = [GlanceDemo.Native]::Bounds($p)
    $right = [GlanceDemo.Native]::Bounds($c)
    # Each window reserves a transparent 12-DIP shadow on both
    # sides. Compare the visible cards, compensating for monitor scaling.
    $padding = [Math]::Round(([GlanceDemo.Native]::Scale($p) + [GlanceDemo.Native]::Scale($c)) * 12)
    return ($left.Right - $padding -lt $right.Left -or $right.Right - $padding -lt $left.Left) -and
        $left.Top -lt $right.Bottom -and $right.Top -lt $left.Bottom
}

function Test-GlanceWidths([int] $Width) {
    foreach ($name in @($projectTitle, $chatTitle)) {
        $h = Find-GlanceHandle $name
        if ($h -eq [IntPtr]::Zero) { return $false }
        $bounds = [GlanceDemo.Native]::Bounds($h)
        if ([Math]::Abs($bounds.Width - $Width * [GlanceDemo.Native]::Scale($h)) -gt 1) { return $false }
    }
    return $true
}

function Get-GlanceHeight([string] $Title) {
    $handle = Find-GlanceHandle $Title
    if ($handle -eq [IntPtr]::Zero) { return 0 }
    return [GlanceDemo.Native]::Bounds($handle).Height
}

function Test-GlancePin([string] $Title) {
    return [GlanceDemo.Native]::Pinned((Find-GlanceHandle $Title))
}

$root = Split-Path -Parent $PSScriptRoot
$binary = Join-Path $root 'dist\ThreadGlance.exe'
if (-not (Test-Path -LiteralPath $binary -PathType Leaf)) { throw 'Build ThreadGlance first.' }
# A second --demo would signal another demo instance to reveal itself.
$existing = $null
if ([Threading.EventWaitHandle]::TryOpenExisting('Local\ThreadGlance.Reveal.Demo', [ref]$existing)) {
    $existing.Dispose()
    throw 'A demo is already open. No window was touched.'
}
$runRoot = Join-Path $root '.runs'
$temp = Join-Path $runRoot ('ui-' + [Guid]::NewGuid().ToString('N'))
$copy = Join-Path $temp 'ThreadGlance.exe'
$child = $null
# Keep GetWindowRect in physical pixels for both 100% and scaled displays.
$oldDpi = [GlanceDemo.Native]::SetThreadDpiAwarenessContext([IntPtr](-3))
try {
    [IO.Directory]::CreateDirectory($temp) | Out-Null
    [IO.File]::Copy($binary, $copy, $false)
    $start = [Diagnostics.ProcessStartInfo]::new($copy, '--demo')
    $start.WorkingDirectory = $temp
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.EnvironmentVariables['CODEX_HOME'] = $temp
    $start.EnvironmentVariables['CODEX_SQLITE_HOME'] = $temp
    $child = [Diagnostics.Process]::Start($start)

    Wait-GlanceState 'Demo project window and header' {
        (Find-GlanceControl $projectTitle 'Chats') -and (Find-GlanceControl $projectTitle 'Options') -and
        (Find-GlanceControl $projectTitle 'Task0')
    } 10000
    if ((Find-GlanceHandle $chatTitle) -eq [IntPtr]::Zero) {
        Invoke-GlanceButton $projectTitle 'Chats'
    }
    Wait-GlanceState 'At least six synthetic chats' { @(Get-GlanceRows $chatTitle 'Chat').Count -ge 6 }
    $total = @(Get-GlanceRows $chatTitle 'Chat').Count
    Wait-GlanceState 'Two separate windows fit the primary working area' { Test-GlanceLayout }
    Wait-GlanceState 'Both windows start at 284 DIP' { Test-GlanceWidths 284 }
    $projectHeight = Get-GlanceHeight $projectTitle
    $chatHeight = Get-GlanceHeight $chatTitle
    $rightEdge = [GlanceDemo.Native]::Bounds((Find-GlanceHandle $projectTitle)).Right
    foreach ($width in @(366, 284)) {
        Invoke-GlanceButton $projectTitle 'Options'
        Wait-GlanceState "Width menu opens before resizing to $width DIP" { $null -ne (Find-GlanceWidthItem) }
        $item = Find-GlanceWidthItem
        if (!$item -or $child.HasExited -or $item.Current.ProcessId -ne $child.Id) { throw 'No safe width item.' }
        $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Wait-GlanceState "Both windows resize to $width DIP, keep heights and remain docked" {
            (Test-GlanceWidths $width) -and (Test-GlanceLayout) -and
                (Get-GlanceHeight $projectTitle) -eq $projectHeight -and (Get-GlanceHeight $chatTitle) -eq $chatHeight -and
                [Math]::Abs([GlanceDemo.Native]::Bounds((Find-GlanceHandle $projectTitle)).Right - $rightEdge) -le 1
        }
    }

    foreach ($title in @($projectTitle, $chatTitle)) {
        $other = if ($title -eq $chatTitle) { $projectTitle } else { $chatTitle }
        $otherPin = Test-GlancePin $other
        $pin = Test-GlancePin $title
        Invoke-GlanceButton $title 'Pin'
        Wait-GlanceState "$title topmost toggles independently" {
            (Test-GlancePin $title) -ne $pin -and (Test-GlancePin $other) -eq $otherPin
        }
        Invoke-GlanceButton $title 'Pin'
        Wait-GlanceState "$title topmost restored" {
            (Test-GlancePin $title) -eq $pin -and (Test-GlancePin $other) -eq $otherPin
        }
    }

    foreach ($title in @($projectTitle, $chatTitle)) {
        $other = if ($title -eq $chatTitle) { $projectTitle } else { $chatTitle }
        $openHeight = Get-GlanceHeight $title
        $otherHeight = Get-GlanceHeight $other
        Invoke-GlanceButton $title 'Fold'
        Wait-GlanceState "$title folds independently" {
            $height = Get-GlanceHeight $title
            $height -gt 0 -and $height -lt $openHeight -and (Get-GlanceHeight $other) -eq $otherHeight
        }
        Invoke-GlanceButton $title 'Fold'
        Wait-GlanceState "$title expands independently" {
            (Get-GlanceHeight $title) -eq $openHeight -and (Get-GlanceHeight $other) -eq $otherHeight
        }
    }

    Invoke-GlanceButton $projectTitle 'Chats'
    Wait-GlanceState 'Project toggle hides chats' { (Find-GlanceHandle $chatTitle) -eq [IntPtr]::Zero }
    Invoke-GlanceButton $projectTitle 'Chats'
    Wait-GlanceState 'Project toggle restores chats' { @(Get-GlanceRows $chatTitle 'Chat').Count -eq $total }
    Invoke-GlanceButton $chatTitle 'Search'
    Wait-GlanceState 'Search box opens' {
        $box = Find-GlanceControl $chatTitle 'ChatSearch'
        $box -and -not $box.Current.IsOffscreen
    }
    Set-GlanceSearch $camp
    Wait-GlanceState 'Chinese query matches a strict subset of chat titles' {
        $hits = @(Get-GlanceRows $chatTitle 'Chat')
        $hits.Count -eq 2 -and $hits.Count -lt $total -and
            $hits[0].Current.Name.Contains($camp) -and $hits[1].Current.Name.Contains($camp)
    }
    Set-GlanceSearch 'no-result-zzz'
    Wait-GlanceState 'Empty results leave the search controls available' {
        (Find-GlanceControl $chatTitle 'ChatSearch') -and @(Get-GlanceRows $chatTitle 'Chat').Count -eq 0 -and
            (Test-GlanceText $chatTitle $noResults)
    }
    $emptyHeight = Get-GlanceHeight $chatTitle
    Invoke-GlanceButton $chatTitle 'Fold'
    Wait-GlanceState 'Chat folds with an empty result list' {
        (Get-GlanceHeight $chatTitle) -gt 0 -and (Get-GlanceHeight $chatTitle) -lt $emptyHeight
    }
    Invoke-GlanceButton $chatTitle 'Fold'
    Wait-GlanceState 'Expanding a filtered chat list keeps the search term' {
        (Test-GlanceText $chatTitle $noResults) -and (Get-GlanceHeight $chatTitle) -eq $emptyHeight
    }
    Invoke-GlanceButton $chatTitle 'Search'
    Wait-GlanceState 'Closing search resets results and restores full height' {
        $box = Find-GlanceControl $chatTitle 'ChatSearch'
        (-not $box -or $box.Current.IsOffscreen) -and @(Get-GlanceRows $chatTitle 'Chat').Count -eq $total -and
        (Get-GlanceHeight $chatTitle) -eq $chatHeight -and (Get-GlanceHeight $projectTitle) -eq $projectHeight
    }

    Invoke-GlanceButton $chatTitle 'Close'
    Wait-GlanceState 'Chat close leaves project window visible' {
        (Find-GlanceHandle $chatTitle) -eq [IntPtr]::Zero -and (Find-GlanceControl $projectTitle 'Task0')
    }
    Invoke-GlanceButton $projectTitle 'Chats'
    Wait-GlanceState 'Chats can be shown again without overlap' {
        (Test-GlanceLayout) -and @(Get-GlanceRows $chatTitle 'Chat').Count -eq $total
    }
    Invoke-GlanceButton $chatTitle 'Chat0'
    Wait-GlanceState 'Chat row displays demo notice' { Test-GlanceText $chatTitle $demoNotice }
    Invoke-GlanceButton $projectTitle 'Task0'
    Wait-GlanceState 'Project row displays demo notice' { Test-GlanceText $projectTitle $demoNotice }
    Invoke-GlanceButton $projectTitle 'Close'
    if (-not $child.WaitForExit(4500) -or $child.ExitCode -ne 0) { throw 'Project close did not exit cleanly.' }
    Write-Output "PASS  Main close exits the demo. $($script:checks + 1) checks passed."
} finally {
    if ($oldDpi -ne [IntPtr]::Zero) { [void][GlanceDemo.Native]::SetThreadDpiAwarenessContext($oldDpi) }
    if ($null -ne $child) {
        if (-not $child.HasExited) {
            # The handle is for our own child, never a lookup by name or PID.
            $child.Kill()
            [void]$child.WaitForExit(4000)
        }
        $child.Dispose()
    }
    if ([IO.File]::Exists($copy)) { [IO.File]::Delete($copy) }
    if ([IO.Directory]::Exists($temp)) { [IO.Directory]::Delete($temp, $false) }
}
