param(
    [Parameter(Mandatory)][string] $Version,
    [Parameter(Mandatory)][string] $Rid,
    [Parameter(Mandatory)][string] $WorkDir
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path $PSScriptRoot
$build = Join-Path $root 'bin/Release/net11.0'
$archive = Join-Path $WorkDir "arcsharp-$Version-$Rid.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($build, $archive)
$installed = Join-Path $WorkDir 'installed'
[IO.Compression.ZipFile]::ExtractToDirectory($archive, $installed)

$app = Join-Path $WorkDir 'hello'
Copy-Item "$root/samples/sdk/sdk_hello" $app -Recurse
$project = Join-Path $app 'sdk_hello.csproj'
[xml] $xml = Get-Content $project -Raw
$xml.Project.Sdk = "ArcSharp.Sdk/$Version"
$xml.Save($project)
[xml] $nugetConfig = '<configuration><packageSources><clear/><add key="release" value=""/></packageSources></configuration>'
$nugetConfig.configuration.packageSources.add.SetAttribute('value', (Join-Path $WorkDir 'release-feed'))
$nugetConfig.Save((Join-Path $app 'nuget.config'))
$env:NUGET_PACKAGES = Join-Path $WorkDir 'smoke-packages'
$clang = if ($IsWindows) { 'C:/Program Files/LLVM/bin/clang.exe' } else { 'clang' }
$buildProperties = @(
    "-p:RuntimeIdentifier=$Rid"
    "-p:ArcSharpCompilerPath=$installed/arcsharp.dll"
    "-p:ArcSharpClangPath=$clang"
)
dotnet build $project -c Release @buildProperties --tl:off "-flp:logfile=$WorkDir/archive-build.log;verbosity=diagnostic"
$output = dotnet run --project $project -c Release --no-build @buildProperties
if ($output -notcontains 'Hello, ArcSharp SDK!')
{
    throw "Unexpected sdk_hello output: $output"
}
