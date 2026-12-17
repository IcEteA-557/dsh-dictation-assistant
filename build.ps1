# Build DSH Dictation Assistant with the C# compiler bundled with .NET Framework 4.x.
# No SDK, NuGet package, or internet connection is required.
# Run: powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    throw "Cannot find the .NET Framework 4.x compiler at $csc"
}
$icon = Join-Path $root 'assets\app.ico'
if (-not (Test-Path -LiteralPath $icon)) {
    Write-Host 'Icon not found; generating assets...'
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'tools\New-AppIcon.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Icon generation failed.' }
}
$outDir = Join-Path $root 'bin'
if (-not (Test-Path -LiteralPath $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
$appFileName = 'DSH' + [char]0x542C + [char]0x5199 + [char]0x52A9 + [char]0x624B + '.exe'
$out = Join-Path $root $appFileName

$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$manifest = Join-Path $root 'src\app.manifest'
$appConfig = Join-Path $root 'src\app.config'
$gac = Join-Path $env:WINDIR 'Microsoft.NET\assembly\GAC_MSIL'
$uiaRefs = @()
foreach ($name in @('UIAutomationClient', 'UIAutomationTypes', 'WindowsBase')) {
    $found = @(Get-ChildItem -LiteralPath (Join-Path $gac $name) -Filter "$name.dll" -Recurse -ErrorAction Stop | Sort-Object FullName -Descending)
    if ($found.Count -eq 0) { throw "Cannot find $name.dll in the .NET Framework GAC." }
    $uiaRefs += "/r:$($found[0].FullName)"
}
$compilerArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/debug-',
    '/codepage:65001', '/utf8output',
    "/win32icon:$icon",
    "/win32manifest:$manifest",
    "/out:$out",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll'
) + $uiaRefs + $sources

Write-Host "Compiling $($sources.Count) source files..."
& $csc @compilerArgs
if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
Copy-Item -LiteralPath $appConfig -Destination ($out + '.config') -Force
Write-Host "Build succeeded: $out ($((Get-Item -LiteralPath $out).Length) bytes)"
