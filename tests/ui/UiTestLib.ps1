# Helper Win32 + UI Automation untuk UiUpgradeTest.ps1 (Windows PowerShell 5.1).
# Dot-source dari UiUpgradeTest.ps1: berbagi variabel/fungsi di scope skrip yang sama.

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public class UiWin {
    public IntPtr Handle;
    public int Pid;
    public string Title = "";
    public string Class = "";
    public bool Visible;
    public bool Enabled;
    public int Left, Top, Right, Bottom;
    public int Width { get { return Right - Left; } }
    public int Height { get { return Bottom - Top; } }
    public override string ToString() {
        string t = (Title ?? "").Replace("\r", " ").Replace("\n", " ");
        return string.Format("hwnd=0x{0:X} pid={1} class={2} visible={3} enabled={4} rect={5},{6},{7},{8} title='{9}'",
            Handle.ToInt64(), Pid, Class, Visible, Enabled, Left, Top, Right, Bottom, t);
    }
}

public static class UiNative {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessageString(IntPtr hWnd, uint msg, IntPtr w, string l);
    public static bool SetControlText(IntPtr h, string text) {
        return SendMessageString(h, 0x000C, IntPtr.Zero, text ?? "") != IntPtr.Zero;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, StringBuilder lParam, uint flags, uint timeout, out UIntPtr result);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    public static string Text(IntPtr h) {
        int len = GetWindowTextLength(h);
        StringBuilder sb = new StringBuilder(len + 1);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }
    // GetWindowText lintas proses bisa menggantung pada kontrol kompleks (mis. RichEdit).
    // WM_GETTEXT lewat SendMessageTimeout dengan batas waktu menghindari deadlock.
    public static string TextSafe(IntPtr h) {
        try {
            StringBuilder sb = new StringBuilder(2048);
            UIntPtr res;
            IntPtr ok = SendMessageTimeout(h, 0x000D, (IntPtr)sb.Capacity, sb, 0x0002, 300, out res);
            if (ok == IntPtr.Zero) return "";
            string s = sb.ToString();
            int z = s.IndexOf('\0');
            if (z >= 0) s = s.Substring(0, z);
            return s;
        } catch { return ""; }
    }
    public static string ClassName(IntPtr h) {
        StringBuilder sb = new StringBuilder(256);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }
    public static UiWin Describe(IntPtr h) {
        UiWin w = new UiWin();
        w.Handle = h;
        uint pid; GetWindowThreadProcessId(h, out pid); w.Pid = (int)pid;
        w.Title = Text(h); w.Class = ClassName(h);
        w.Visible = IsWindowVisible(h); w.Enabled = IsWindowEnabled(h);
        RECT r; GetWindowRect(h, out r);
        w.Left = r.Left; w.Top = r.Top; w.Right = r.Right; w.Bottom = r.Bottom;
        return w;
    }
    public static UiWin DescribeChild(IntPtr h) {
        UiWin w = Describe(h);
        w.Title = TextSafe(h);
        return w;
    }
    public static bool IsEnabledWindow(IntPtr h) { return IsWindowEnabled(h); }
    public static List<UiWin> TopWindows() {
        List<UiWin> list = new List<UiWin>();
        EnumWindows(delegate(IntPtr h, IntPtr l) { list.Add(Describe(h)); return true; }, IntPtr.Zero);
        return list;
    }
    public static List<UiWin> Children(IntPtr parent) {
        List<UiWin> list = new List<UiWin>();
        EnumChildWindows(parent, delegate(IntPtr h, IntPtr l) { list.Add(DescribeChild(h)); return true; }, IntPtr.Zero);
        return list;
    }
    public static void Activate(IntPtr h) { ShowWindow(h, 9); SetForegroundWindow(h); }
    public static void ClickAt(int x, int y) {
        SetCursorPos(x, y);
        System.Threading.Thread.Sleep(60);
        mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
        mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
    }
    public static void ClickWindow(IntPtr h) {
        UiWin w = Describe(h);
        ClickAt((w.Left + w.Right) / 2, (w.Top + w.Bottom) / 2);
    }
    public static void ClickWindowPoint(IntPtr h, int relX, int relY) {
        UiWin w = Describe(h);
        ClickAt(w.Left + relX, w.Top + relY);
    }
    public static void SendKey(byte vk) {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
        keybd_event(vk, 0, 2, UIntPtr.Zero);
    }
    public static void SendAlt(byte vk) {
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
        keybd_event(vk, 0, 2, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
    }
    public static void PostCommand(IntPtr h, int id) {
        PostMessage(h, 0x0111, (IntPtr)id, IntPtr.Zero);
    }
    public static string DialogButtonTexts(IntPtr dlg) {
        List<string> names = new List<string>();
        EnumChildWindows(dlg, delegate(IntPtr h, IntPtr l) {
            if (ClassName(h) == "Button" && IsWindowVisible(h)) names.Add(Text(h).Replace("&", "").Trim());
            return true;
        }, IntPtr.Zero);
        return string.Join("|", names.ToArray());
    }
    public static bool ClickDialogButton(IntPtr dlg, string pattern, int fallbackIndex) {
        List<IntPtr> buttons = new List<IntPtr>();
        EnumChildWindows(dlg, delegate(IntPtr h, IntPtr l) {
            if (ClassName(h) == "Button" && IsWindowVisible(h)) buttons.Add(h);
            return true;
        }, IntPtr.Zero);
        IntPtr target = IntPtr.Zero;
        if (pattern != null) {
            foreach (IntPtr b in buttons) {
                string t = Text(b).Replace("&", "").Trim();
                if (System.Text.RegularExpressions.Regex.IsMatch(t, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase)) { target = b; break; }
            }
        }
        if (target == IntPtr.Zero && fallbackIndex >= 0 && fallbackIndex < buttons.Count) target = buttons[fallbackIndex];
        if (target == IntPtr.Zero) return false;
        PostMessage(target, 0x00F5, IntPtr.Zero, IntPtr.Zero);
        return true;
    }
    public static void CloseWindow(IntPtr h) {
        PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);
    }
}
'@

# ---------- Pencarian jendela Win32 ----------

function Wait-TopWindow {
    param([scriptblock]$Predicate, [int]$TimeoutMs = 15000, [string]$Description = 'window')
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        foreach ($w in [UiNative]::TopWindows()) {
            if ($w.Visible -and $w.Width -gt 50 -and $w.Height -gt 30) {
                $ok = $false
                try { $ok = [bool](& $Predicate $w) } catch { $ok = $false }
                if ($ok) { return $w }
            }
        }
        Start-Sleep -Milliseconds 200
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}

function Wait-AppWindow {
    param([int]$ProcessId, [string]$Title, [int]$TimeoutMs = 12000, [switch]$Exact)
    $pattern = $Title
    $exact = [bool]$Exact
    return Wait-TopWindow -TimeoutMs $TimeoutMs -Description $Title -Predicate {
        param($w)
        if ($w.Pid -ne $ProcessId) { return $false }
        if ($w.Class -notlike 'HwndWrapper*') { return $false }
        if ($exact) { return ($w.Title -eq $pattern) }
        return ($w.Title -like "*$pattern*")
    }
}

function Wait-WindowGone {
    param([IntPtr]$Hwnd, [int]$TimeoutMs = 10000)
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        if (-not [UiNative]::IsWindow($Hwnd)) { return $true }
        Start-Sleep -Milliseconds 150
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $false
}

# ---------- Screenshot ----------

function Test-BlankBitmap {
    param($Bitmap)
    $w = $Bitmap.Width; $h = $Bitmap.Height
    if ($w -le 0 -or $h -le 0) { return $true }
    $stepX = [Math]::Max(1, [int]($w / 24)); $stepY = [Math]::Max(1, [int]($h / 24))
    $min = [int]::MaxValue; $max = [int]::MinValue
    for ($y = 0; $y -lt $h; $y += $stepY) {
        for ($x = 0; $x -lt $w; $x += $stepX) {
            $c = $Bitmap.GetPixel($x, $y)
            $v = [int]$c.R + 3 * [int]$c.G + 7 * [int]$c.B
            if ($v -lt $min) { $min = $v }
            if ($v -gt $max) { $max = $v }
        }
    }
    return (($max - $min) -lt 6)
}

function Save-ScreenImage {
    param([string]$Path)
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap($bounds.Width, $bounds.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try { $g.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size) }
    finally { $g.Dispose() }
    $blank = Test-BlankBitmap $bmp
    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return (-not $blank)
}

function Save-WindowImage {
    param([IntPtr]$Hwnd, [string]$Path)
    $w = [UiNative]::Describe($Hwnd)
    if ($w.Width -le 0 -or $w.Height -le 0) { return $false }
    $bmp = New-Object System.Drawing.Bitmap($w.Width, $w.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    try { [void][UiNative]::PrintWindow($Hwnd, $hdc, 2) }
    finally { $g.ReleaseHdc($hdc); $g.Dispose() }
    $blank = Test-BlankBitmap $bmp
    $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return (-not $blank)
}

# ---------- UI Automation ----------

function Uia-Root {
    param([IntPtr]$Hwnd)
    return [System.Windows.Automation.AutomationElement]::FromHandle($Hwnd)
}

function Uia-Cond {
    param($Property, $Value)
    return New-Object System.Windows.Automation.PropertyCondition($Property, $Value)
}

function Uia-Find {
    param($Root, $Condition, [int]$TimeoutMs = 5000, $Scope = [System.Windows.Automation.TreeScope]::Descendants)
    if ($null -eq $Root) { return $null }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            $el = $Root.FindFirst($Scope, $Condition)
            if ($null -ne $el) { return $el }
        }
        catch { }
        Start-Sleep -Milliseconds 150
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}

function Find-UiaById {
    param($Root, [string]$Id, [int]$TimeoutMs = 5000, $Scope = [System.Windows.Automation.TreeScope]::Descendants)
    return Uia-Find -Root $Root -Condition (Uia-Cond ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) $Id) -TimeoutMs $TimeoutMs -Scope $Scope
}

function Find-UiaByName {
    param($Root, [string]$Name, [int]$TimeoutMs = 6000, $ControlType = $null, $Scope = [System.Windows.Automation.TreeScope]::Descendants)
    $cond = Uia-Cond ([System.Windows.Automation.AutomationElement]::NameProperty) $Name
    if ($null -ne $ControlType) {
        $cond = New-Object System.Windows.Automation.AndCondition($cond, (Uia-Cond ([System.Windows.Automation.AutomationElement]::ControlTypeProperty) $ControlType))
    }
    return Uia-Find -Root $Root -Condition $cond -TimeoutMs $TimeoutMs -Scope $Scope
}

function Get-UiaAll {
    param($Root, $ControlType = $null)
    if ($null -eq $Root) { return @() }
    if ($null -eq $ControlType) {
        return $Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    }
    return $Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, (Uia-Cond ([System.Windows.Automation.AutomationElement]::ControlTypeProperty) $ControlType))
}

function Find-UiaRegex {
    param($Root, [string]$Pattern, $ControlType = $null, [int]$TimeoutMs = 6000)
    if ($null -eq $Root) { return $null }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            $all = Get-UiaAll -Root $Root -ControlType $ControlType
            foreach ($el in $all) {
                $name = ''
                try { $name = $el.Current.Name } catch { continue }
                if ($name -and [regex]::IsMatch($name, $Pattern)) { return $el }
            }
        }
        catch { }
        Start-Sleep -Milliseconds 200
    } while ($sw.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}

function Get-UiaNames {
    param($Root, [int]$MaxLength = 160)
    $list = New-Object 'System.Collections.Generic.List[string]'
    try {
        $all = Get-UiaAll -Root $Root
        foreach ($el in $all) {
            try {
                $name = $el.Current.Name
                if ($name -and $name.Trim().Length -gt 0) {
                    $flat = ($name -replace '\s+', ' ').Trim()
                    if ($flat.Length -gt $MaxLength) { $flat = $flat.Substring(0, $MaxLength) }
                    $list.Add($flat)
                }
            } catch { }
        }
    } catch { }
    return $list
}

function Set-UiaValue {
    param($Element, [string]$Value)
    if ($null -eq $Element) { throw 'Set-UiaValue: elemen tidak ditemukan' }
    $vp = $Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $vp.SetValue($Value)
}

function Invoke-Element {
    param($Element, [int]$TimeoutMs = 5000)
    if ($null -eq $Element) { throw 'Invoke-Element: elemen tidak ditemukan' }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while (-not $Element.Current.IsEnabled) {
        if ($sw.ElapsedMilliseconds -ge $TimeoutMs) { throw "Elemen nonaktif: $($Element.Current.Name)" }
        Start-Sleep -Milliseconds 120
    }
    $ip = $Element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $ip.Invoke()
}

function Click-ElementPhysical {
    param($Element)
    if ($null -eq $Element) { throw 'Click-ElementPhysical: elemen tidak ditemukan' }
    $r = $Element.Current.BoundingRectangle
    if ($r.Width -le 0 -or $r.Height -le 0) { throw "Elemen tanpa area: $($Element.Current.Name)" }
    [UiNative]::ClickAt([int]($r.Left + $r.Width / 2), [int]($r.Top + $r.Height / 2))
}

function Invoke-Button {
    param($Root, [string]$Name, [int]$TimeoutMs = 6000)
    $b = Find-UiaByName -Root $Root -Name $Name -TimeoutMs $TimeoutMs -ControlType ([System.Windows.Automation.ControlType]::Button)
    if ($null -eq $b) { throw "Tombol tidak ditemukan: $Name" }
    Invoke-Element -Element $b
}

function Invoke-ButtonRegex {
    param($Root, [string]$Pattern, [int]$TimeoutMs = 6000)
    $b = Find-UiaRegex -Root $Root -Pattern $Pattern -ControlType ([System.Windows.Automation.ControlType]::Button) -TimeoutMs $TimeoutMs
    if ($null -eq $b) { throw "Tombol tidak ditemukan (regex): $Pattern" }
    Invoke-Element -Element $b
}

# ---------- MessageBox native (#32770) ----------

function Get-ProcessDialogs {
    param([int]$ProcessId)
    return @([UiNative]::TopWindows() | Where-Object { $_.Visible -and $_.Pid -eq $ProcessId -and $_.Class -eq '#32770' })
}

function Close-DialogButton {
    param([IntPtr]$Hwnd, [ValidateSet('OK', 'YES', 'NO')][string]$Kind = 'OK')
    if ($Kind -eq 'OK') { $pat = '^(OK|Oke)$'; $fallback = 0 }
    elseif ($Kind -eq 'YES') { $pat = '^(Ya|Yes)$'; $fallback = 0 }
    else { $pat = '^(Tidak|No)$'; $fallback = 1 }
    $names = [UiNative]::DialogButtonTexts($Hwnd)
    $ok = [UiNative]::ClickDialogButton($Hwnd, $pat, $fallback)
    Write-Host ("klik dialog [$Kind] tombol=[$names] ok=$ok")
    return $ok
}

function Get-DialogText {
    param([IntPtr]$Hwnd)
    $children = [UiNative]::Children($Hwnd)
    $parts = @()
    foreach ($c in $children) {
        if ($c.Class -eq 'Static' -and $c.Title -and $c.Title.Trim()) { $parts += ($c.Title -replace '\s+', ' ').Trim() }
    }
    return ($parts -join ' | ')
}
