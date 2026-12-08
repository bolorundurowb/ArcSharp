param(
    [Parameter(Mandatory)][string] $Version,
    [Parameter(Mandatory)][string] $Rid,
    [Parameter(Mandatory)][string] $WorkDir
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path $PSScriptRoot
$build = Join-Path $root 'bin/Release/net11.0'
$publish = Join-Path $WorkDir 'compiler'
dotnet publish "$root/ArcSharp.csproj" -c Release --no-self-contained "-p:Version=$Version" -o $publish
# The reference assembly is copied by the compiler's Build target.
Copy-Item "$build/ArcSharp.References.dll" $publish -Force
$archive = Join-Path $WorkDir "arcsharp-$Version-$Rid.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($publish, $archive)
$installed = Join-Path $WorkDir 'installed'
[IO.Compression.ZipFile]::ExtractToDirectory($archive, $installed)

$app = Join-Path $WorkDir 'hello'
Copy-Item "$root/samples/sdk/sdk_hello" $app -Recurse
$project = Join-Path $app 'sdk_hello.csproj'
[xml] $xml = Get-Content $project -Raw
$xml.Project.Sdk = "ArcSharp.Sdk/$Version"
$xml.Save($project)
Set-Content "$app/nuget.config" '<configuration><packageSources><clear/><add key="release" value="../release-feed"/></packageSources></configuration>'
$env:NUGET_PACKAGES = Join-Path $WorkDir 'smoke-packages'
$clang = if ($IsWindows) { 'C:/Program Files/LLVM/bin/clang.exe' } else { 'clang' }
$output = dotnet run --project $project -c Release "-p:ArcSharpCompilerPath=$installed/arcsharp.dll" "-p:ArcSharpClangPath=$clang"
if ($output -notcontains 'Hello, ArcSharp SDK!')
{
    throw "Unexpected sdk_hello output: $output"
}
