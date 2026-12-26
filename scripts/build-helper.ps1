# Compile the tiny native companion with the .NET Framework compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw "csc.exe not found at $csc" }
$bin = Join-Path $root 'bin'
New-Item -ItemType Directory -Force -Path $bin | Out-Null
$source = Join-Path $root 'native\QuickAwakeHelper.cs'
$output = Join-Path $bin 'QuickAwakeHelper.exe'
& $csc /nologo /target:winexe /optimize+ /out:$output `
  /r:System.Security.dll /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll `
  $source (Join-Path $root 'native\SessionMemory.cs') (Join-Path $root 'native\EdgeDock.cs')
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
Get-Item -LiteralPath $output | Select-Object FullName, Length, LastWriteTime
