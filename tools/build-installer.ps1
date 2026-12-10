param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?$')][string] $Version,
    [Parameter(Mandatory)][ValidateSet('win-x64', 'linux-x64', 'osx-arm64')][string] $Rid,
    [Parameter(Mandatory)][string] $Archive,
    [Parameter(Mandatory)][string] $WorkDir,
    [string] $PolyInstall = 'polyinstall'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
$payload = Join-Path $WorkDir 'payload'
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $Archive).Path, $payload)
$appHost = if ($Rid -eq 'win-x64') { 'arcsharp.exe' } else { 'arcsharp' }
foreach ($file in @($appHost, 'arcsharp.dll', 'ArcSharp.References.dll', 'runtime/arc_runtime.c', 'runtime/arc_decimal.inc', 'runtime/arc_strings.inc')) {
    if (!(Test-Path -LiteralPath (Join-Path $payload $file) -PathType Leaf)) {
        throw "Compiler archive is missing $file."
    }
}

Copy-Item -LiteralPath "$PSScriptRoot/../LICENSE" -Destination $payload

$target = if ($Rid -eq 'win-x64') { 'windows-x64' } else { $Rid }
$manifest = Join-Path $WorkDir 'installer.yaml'
$template = Get-Content -Raw "$PSScriptRoot/../packaging/installer.yaml"
$template.Replace('@VERSION@', $Version).Replace('@RID@', $Rid).Replace('@TARGET@', $target) |
    Set-Content -LiteralPath $manifest -Encoding utf8
& $PolyInstall validate $manifest
& $PolyInstall build $manifest --base $WorkDir
if (!$IsWindows -and $Rid -ne 'win-x64') {
    & chmod +x (Join-Path $WorkDir "dist/arcsharp-$Version-$Rid-setup")
}
