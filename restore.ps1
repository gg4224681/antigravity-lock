param(
    [string]$ConfigDir = (Join-Path $env:APPDATA 'AgyLock'),
    [string]$Target = 'Antigravity',
    [switch]$NoPrompt
)
# 忘记密码 / 锁定程序异常时：结束锁定程序，把被藏起来的 Antigravity 窗口放出来

Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class AgyRestore {
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint c);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    public static uint Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
    public static string Cls(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }
    public static void Show(IntPtr h) { ShowWindow(h, 8); if (IsIconic(h)) ShowWindow(h, 9); }
}
"@

Get-Process -Name AgyLock -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

$pids = @(Get-Process -Name $Target -ErrorAction SilentlyContinue | ForEach-Object { [uint32]$_.Id })
$restored = 0
$hiddenFile = Join-Path $ConfigDir 'hidden.txt'
if (Test-Path $hiddenFile) {
    foreach ($line in Get-Content $hiddenFile) {
        $v = 0L
        if (-not [long]::TryParse($line.Trim(), [ref]$v)) { continue }
        $h = [IntPtr]$v
        if ([AgyRestore]::IsWindow($h) -and ($pids -contains [AgyRestore]::Pid($h))) {
            [AgyRestore]::Show($h); $restored++
        }
    }
    Remove-Item $hiddenFile -Force
}
if ($restored -eq 0 -and $pids.Count -gt 0) {
    # 兜底：找隐藏着的、有标题的主窗口
    $cb = [AgyRestore+EnumProc]{
        param($h, $l)
        if (-not [AgyRestore]::IsWindowVisible($h) -and ($pids -contains [AgyRestore]::Pid($h)) -and
            [AgyRestore]::GetWindow($h, 4) -eq [IntPtr]::Zero -and
            (([AgyRestore]::GetWindowLong($h, -20) -band 0x80) -eq 0) -and
            (([AgyRestore]::GetWindowLong($h, -16) -band 0x00C00000) -eq 0x00C00000) -and
            [AgyRestore]::GetWindowTextLength($h) -gt 0 -and
            ($Target -ne 'Antigravity' -or [AgyRestore]::Cls($h) -eq 'Chrome_WidgetWin_1')) {
            [AgyRestore]::Show($h); $script:restored++
        }
        return $true
    }
    [void][AgyRestore]::EnumWindows($cb, [IntPtr]::Zero)
}
Write-Output "已结束锁定程序，恢复了 $restored 个窗口。"

if (-not $NoPrompt) {
    $a = Read-Host '要不要清掉锁定密码，下次启动时重新设置？(Y/N)'
    if ($a -match '^[Yy]') {
        Remove-Item (Join-Path $ConfigDir 'config.ini') -Force -ErrorAction SilentlyContinue
        Write-Output '密码已清除。'
    }
    $b = Read-Host '要不要取消开机自启？(Y/N)'
    if ($b -match '^[Yy]') {
        Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'AgyLock' -ErrorAction SilentlyContinue
        Write-Output '开机自启已取消。'
    }
}
