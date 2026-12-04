[CmdletBinding()]
param(
    [string]$EditorPath = (Join-Path $PSScriptRoot '..\app\src-tauri\target\release\project-graph.exe')
)

$ErrorActionPreference = 'Stop'
$editor = Get-Item -LiteralPath $EditorPath
$output = Join-Path $PSScriptRoot 'out'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$bin = New-Item -ItemType Directory -Force (Join-Path $output 'bin')
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 "/out:$output\DesktopHost.exe" (Join-Path $PSScriptRoot 'DesktopHost.cs')
if ($LASTEXITCODE -ne 0) { throw "DesktopHost compilation failed ($LASTEXITCODE)" }
Copy-Item -LiteralPath $editor.FullName -Destination (Join-Path $bin.FullName 'project-graph.exe')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'start.cmd'),(Join-Path $PSScriptRoot 'stop.cmd') -Destination $output
Write-Output $output
