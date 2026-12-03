# Builds WifiBssidConnector.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# No Visual Studio or .NET SDK needed. The resulting single .exe runs on any Windows 10/11 PC
# (x64, x86 or ARM64) with a Wi-Fi adapter - just copy it over and double-click.
#   powershell -ExecutionPolicy Bypass -File .\Build.ps1          # build
#   powershell -ExecutionPolicy Bypass -File .\Build.ps1 -Run     # build and start

param([switch]$Run)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'csc.exe (.NET Framework 4.x) not found.' }

$out      = Join-Path $root 'WifiBssidConnector.exe'
$manifest = Join-Path $root 'src\app.manifest'
$icon     = Join-Path $root 'src\app.ico'
$sources  = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object FullName

& $csc /nologo /target:winexe /optimize+ /platform:anycpu "/out:$out" "/win32manifest:$manifest" "/win32icon:$icon" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll `
    $sources
if ($LASTEXITCODE -ne 0) { throw "Build failed (csc exit code $LASTEXITCODE)." }

Write-Host "Built $out" -ForegroundColor Green
if ($Run) { Start-Process $out }
