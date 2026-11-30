<#
.SYNOPSIS
    Builds Smart Clipboard into bin\SmartClipboard.exe.
.DESCRIPTION
    Uses the C# compiler that ships with the .NET Framework 4.x (present on every
    Windows 10/11 machine), so no SDK or Visual Studio is required.
.PARAMETER Run
    Start the app after a successful build.
#>
param([switch]$Run)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'C# compiler not found. Smart Clipboard needs the .NET Framework 4.8 (built into Windows 10/11).' }

$icon = Join-Path $root 'assets\app.ico'
if (-not (Test-Path $icon)) { & (Join-Path $root 'tools\make-icon.ps1') -Out $icon }

$bin = Join-Path $root 'bin'
New-Item -ItemType Directory -Force $bin | Out-Null
$exe = Join-Path $bin 'SmartClipboard.exe'
$sources = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object FullName

$cscArgs = @(
    '/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', '/utf8output',
    "/out:$exe",
    "/win32icon:$icon",
    "/win32manifest:$(Join-Path $root 'assets\app.manifest')",
    "/resource:$icon,SmartClipboard.app.ico",
    '/reference:System.dll', '/reference:System.Core.dll', '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll'
) + $sources

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed (csc exit code $LASTEXITCODE)" }
Write-Host "Built $exe" -ForegroundColor Green

if ($Run) { Start-Process $exe }
