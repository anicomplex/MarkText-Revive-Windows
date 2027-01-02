<#
.SYNOPSIS
  Installs the built installer for the current user, checks what it did, starts the program, updates and uninstalls it.
  For build servers: it changes the file associations of the account that runs it.
#>
param([string] $Setup = (Join-Path $PSScriptRoot '../../artifacts/MarkText-Revive-Setup-x64.exe'))
$ErrorActionPreference = 'Stop'
$folder = Join-Path $env:LOCALAPPDATA 'Programs/MarkText Revive'
$program = Join-Path $folder 'MarkTextRevive.exe'
$shortcut = Join-Path $env:APPDATA 'Microsoft/Windows/Start Menu/Programs/MarkText Revive.lnk'
$data = Join-Path $env:APPDATA 'MarkText Revive'

function Check([bool] $condition, [string] $what) {
  if (-not $condition) { throw "Failed: $what" }
  Write-Host "ok   $what"
}
function Run([string] $file, [string[]] $arguments) {
  $process = Start-Process $file $arguments -PassThru -Wait
  Check ($process.ExitCode -eq 0) "$(Split-Path $file -Leaf) $arguments (exit code $($process.ExitCode))"
}
function Command([string] $key) { (Get-ItemProperty "HKCU:\Software\Classes\$key" -ErrorAction SilentlyContinue).'(default)' }

New-Item -ItemType Directory $data -Force | Out-Null
Set-Content (Join-Path $data 'keep.txt') 'settings of the user'

# Opens the window of the installer in Chinese and reads what it shows. Silent runs would not notice garbled texts.
Add-Type @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class Windows {
  delegate bool Found(IntPtr window, IntPtr data);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Found found, IntPtr data);
  [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] static extern IntPtr Send(IntPtr window, uint message, IntPtr size, StringBuilder text);
  public static string TextOf(IntPtr parent) {
    var all = new List<string>();
    EnumChildWindows(parent, (window, _) => { var text = new StringBuilder(4096); Send(window, 0x000D, (IntPtr)text.Capacity, text); all.Add(text.ToString()); return true; }, IntPtr.Zero);
    return string.Join("\n", all);
  }
}
'@
$choice = 'HKCU:\Software\MarkText Revive'
foreach ($language in @(@('2052', '不需要管理员权限'), @('1041', '管理者権限'), @('1031', 'für Windows'))) {
  New-Item $choice -Force | Out-Null
  Set-ItemProperty $choice 'InstallerLanguage' $language[0]
  $window = Start-Process $Setup -PassThru
  $shown = ''
  for ($i = 0; $i -lt 60 -and -not $shown.Contains($language[1]); $i++) {
    Start-Sleep -Milliseconds 500
    $window.Refresh()
    if ($window.MainWindowHandle -ne 0) { $shown = [Windows]::TextOf($window.MainWindowHandle) }
  }
  $window.Kill()
  $window.WaitForExit()
  if (-not $shown.Contains($language[1])) { Write-Host $shown }
  Check ($shown.Contains($language[1])) "the installer shows its texts in language $($language[0])"
}
Remove-Item $choice -Recurse -Force

Run $Setup @('/S')
Check (Test-Path $program) 'the program is installed'
Check (Test-Path $shortcut) 'the start menu has a shortcut'
Check ((Command '.md') -eq 'MarkTextRevive.Markdown') '.md files belong to the program'
Check ((Command 'MarkTextRevive.Markdown\shell\open\command') -eq "`"$($program.Replace('/', '\'))`" `"%1`"") 'the command that opens them is right'

$file = Join-Path $env:TEMP 'verify 文档.md'
Set-Content $file "# Title`n`nText" -Encoding utf8
$process = Start-Process $program "`"$file`"" -PassThru
Start-Sleep 6
$process.Refresh()
Check (-not $process.HasExited) 'the program runs'
Check ($process.MainWindowTitle -match 'verify') "its window shows the file: $($process.MainWindowTitle)"
Write-Host "     working set with a small file: $([math]::Round($process.WorkingSet64 / 1MB)) MB"
$process.CloseMainWindow() | Out-Null
Check ($process.WaitForExit(10000)) 'it closes'

Set-Content (Join-Path $folder 'file of the user.txt') 'not ours'
Run $Setup @('/S')
Check (Test-Path $program) 'the program is there after an update'
Check ((Command '.md') -eq 'MarkTextRevive.Markdown') 'the association is there after an update'

Run (Join-Path $folder 'Uninstall.exe') @('/S', "_?=$($folder.Replace('/', '\'))")
Check (-not (Test-Path $program)) 'the program is gone'
Check (-not (Test-Path $shortcut)) 'the shortcut is gone'
Check ((Command '.md') -ne 'MarkTextRevive.Markdown') 'the association is gone'
Check (-not (Test-Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\MarkTextRevive')) 'the entry in the list of programs is gone'
Check (Test-Path (Join-Path $folder 'file of the user.txt')) 'files that the installer did not bring are still there'
Check (Test-Path (Join-Path $data 'keep.txt')) 'the settings of the user are still there'
Remove-Item $folder -Recurse -Force
Write-Host 'The installer works.'
