<#
.SYNOPSIS
  Writes the text of a release: what the changelogs of the two guides say about its version.
#>
param([Parameter(Mandatory)] [string] $Version)
$ErrorActionPreference = 'Stop'
function Changes([string] $guide) {
  $text = Get-Content (Join-Path $PSScriptRoot "../../docs/$guide") -Raw -Encoding utf8
  if ($text -notmatch "(?ms)^### $([regex]::Escape($Version))\b[^\n]*\n(.*?)(?=^#{2,3} |\z)") { throw "$guide does not mention $Version" }
  $Matches[1].Trim()
}
@"
Windows 原生的 Markdown 编辑器，使用 C# 和 WPF 编写。适用于 Windows 11，不需要管理员权限，也不用另装 .NET。

- **安装版**：``MarkText-Revive-Setup-x64.exe``
- **便携版**：``MarkText-Revive-Portable-x64.zip``，解压后运行
- 文件名带 ``arm64`` 的用于 ARM 处理器的电脑

程序还没有代码签名，Windows 可能提示“未知发布者”。

## 更新内容

$(Changes 'guide.zh-CN.md')

## Changes

A native Markdown editor for Windows, written in C# and WPF. Take the ``Setup`` file to install it, or the ``Portable`` archive to run it without installing. The files are not signed yet, so Windows may warn about an unknown publisher.

$(Changes 'guide.en.md')
"@
