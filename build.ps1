# Build with the in-box C# compiler (.NET Framework 4.x), no SDK, no NuGet.
# -Version: semver version (e.g. 1.2.3) written into the exe; used by the release CI.
param(
    [string]$Version = '0.0.0'
)

$ErrorActionPreference = 'Stop'

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$bin = Join-Path $root 'bin'
$out = Join-Path $bin 'TrayDisplays.exe'
$manifest = Join-Path $root 'app.manifest'

if (-not (Test-Path $csc)) {
    throw "Compiler not found: $csc"
}

New-Item -ItemType Directory -Force -Path $bin | Out-Null

$sources = @(Get-ChildItem -Path (Join-Path $root 'src') -Filter '*.cs' | ForEach-Object { $_.FullName })
if ($sources.Count -eq 0) {
    throw "No .cs file in src\"
}

# Version in the exe properties (only the numeric x.y.z part for AssemblyVersion).
if ($Version -notmatch '^(\d+)\.(\d+)\.(\d+)') {
    throw "Invalid version: $Version (expected x.y.z)"
}
$numeric = "$($Matches[1]).$($Matches[2]).$($Matches[3]).0"
$obj = Join-Path $root 'obj'
New-Item -ItemType Directory -Force -Path $obj | Out-Null
$assemblyInfo = Join-Path $obj 'AssemblyInfo.cs'
@(
    'using System.Reflection;',
    '[assembly: AssemblyTitle("Tray Displays")]',
    "[assembly: AssemblyVersion(""$numeric"")]",
    "[assembly: AssemblyFileVersion(""$numeric"")]",
    "[assembly: AssemblyInformationalVersion(""$Version"")]"
) | Set-Content -Path $assemblyInfo -Encoding UTF8
$sources += $assemblyInfo

# NB: values are computed before the array, otherwise '+' concatenates arrays.
$options = @(
    '/target:winexe',
    '/platform:x64',
    '/optimize+',
    '/nologo',
    '/codepage:65001', # sources are UTF-8 without BOM
    ('/win32manifest:' + $manifest),
    ('/out:' + $out),
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.IO.Compression.dll',
    '/reference:System.IO.Compression.FileSystem.dll',
    '/reference:System.Web.Extensions.dll'
)

& $csc ($options + $sources)
if ($LASTEXITCODE -ne 0) {
    throw "Build failed (exit $LASTEXITCODE)"
}

Write-Host "OK : $out"
