param(
    [Parameter(Mandatory)][string] $Installer,
    [Parameter(Mandatory)][string] $Version,
    [Parameter(Mandatory)][string] $Feed,
    [Parameter(Mandatory)][string] $WorkDir
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$Installer = (Resolve-Path -LiteralPath $Installer).Path
$Feed = (Resolve-Path -LiteralPath $Feed).Path
$WorkDir = [IO.Path]::GetFullPath($WorkDir)
$installed = Join-Path $WorkDir 'ArcSharp install'
$fixture = Join-Path $WorkDir 'hello'
New-Item -ItemType Directory -Path $fixture | Out-Null
Copy-Item "$PSScriptRoot/../samples/sdk/sdk_hello/*.cs" $fixture
$project = Join-Path $fixture 'sdk_hello.csproj'
[xml] $xml = Get-Content "$PSScriptRoot/../samples/sdk/sdk_hello/sdk_hello.csproj" -Raw
$xml.Project.Sdk = "ArcSharp.Sdk/$Version"
$xml.Save($project)
[xml] $nugetConfig = '<configuration><packageSources><clear/><add key="release" value=""/></packageSources></configuration>'
$nugetConfig.configuration.packageSources.add.SetAttribute('value', $Feed)
$nugetConfig.Save((Join-Path $fixture 'nuget.config'))
$environment = @{}
foreach ($name in @(
    'ARCSHARP_HOME', 'ArcSharpCompilerPath', 'DOTNET_CLI_HOME', 'DOTNET_CLI_TELEMETRY_OPTOUT',
    'DOTNET_NOLOGO', 'DOTNET_SKIP_FIRST_TIME_EXPERIENCE', 'DOTNET_SYSTEM_GLOBALIZATION_INVARIANT',
    'HOME', 'NUGET_PACKAGES', 'PATH', 'SHELL'
)) {
    $environment[$name] = [Environment]::GetEnvironmentVariable($name)
}
try {
    . "$PSScriptRoot/env.ps1"
    $env:NUGET_PACKAGES = Join-Path $WorkDir 'smoke-packages'
    $env:ArcSharpCompilerPath = $null
    $env:ARCSHARP_HOME = $null

    $originalPath = $env:PATH
    if ($IsWindows) {
        $scope = [EnvironmentVariableTarget]::User
        $userPath = [Environment]::GetEnvironmentVariable('Path', $scope) -split ';' -ne ''
        if ([Environment]::GetEnvironmentVariable('ARCSHARP_HOME', $scope)) {
            throw 'Run the Windows smoke test under a user without an existing ArcSharp installation.'
        }
        $target = 'windows'
    } else {
        $target = if ($IsMacOS) { 'macos-arm64' } else { 'linux-x64' }
        $testHome = Join-Path $WorkDir 'shell-home'
        New-Item -ItemType Directory -Path $testHome | Out-Null
        $env:HOME = $testHome
        $env:SHELL = if ($IsMacOS) { '/bin/zsh' } else { '/bin/bash' }
        $profilePath = if ($IsMacOS) { '.zshrc' } else { '.bashrc' }
        $env:DOTNET_CLI_HOME = $testHome
        Set-Content -LiteralPath (Join-Path $testHome $profilePath) -Value 'export ARCSHARP_SMOKE_SENTINEL=preserved'
        & chmod +x $Installer
    }

    function Read-InstalledEnvironment {
        $env:ARCSHARP_HOME = $null
        $env:PATH = $originalPath
        if ($IsWindows) {
            $env:ARCSHARP_HOME = [Environment]::GetEnvironmentVariable('ARCSHARP_HOME', $scope)
            $env:PATH += ';' + [Environment]::GetEnvironmentVariable('Path', $scope)
        } else {
            $values = & $env:SHELL -c '. "$HOME/$1"; printf "%s\n" "${ARCSHARP_HOME:-}" "$PATH" "$ARCSHARP_SMOKE_SENTINEL"' arcsharp-smoke $profilePath
            if ($values[2] -cne 'preserved') { throw 'The installer changed an unrelated shell setting.' }
            $env:ARCSHARP_HOME = $values[0]
            $env:PATH = $values[1]
        }
    }

    Push-Location $fixture
    try {
        & $Installer --install-dir $installed
        try {
            Read-InstalledEnvironment
            if ($env:ARCSHARP_HOME -ne $installed) { throw 'ARCSHARP_HOME does not point to the install directory.' }
            $launcher = Get-Command arcsharp -CommandType Application
            if ((Split-Path $launcher.Source) -ne $installed) { throw "PATH resolved arcsharp to $($launcher.Source)." }
            $source = (Get-ChildItem -File -Filter '*.cs').FullName
            $output = & arcsharp $source --target $target -o cli-hello --run
            if ($output -notcontains 'Hello, ArcSharp SDK!') { throw "Unexpected CLI output: $output" }
            $output = & dotnet run --project $project -c Release
            if ($output -notcontains 'Hello, ArcSharp SDK!') { throw "Unexpected SDK output: $output" }
        } finally {
            $env:PATH = $originalPath
            if ($IsWindows) {
                $uninstall = Start-Process -FilePath "$installed/Uninstall.exe" -ArgumentList '--uninstall', '--quiet' -Wait -PassThru
                if ($uninstall.ExitCode -ne 0) { throw "Uninstall exited with $($uninstall.ExitCode)." }
            } else {
                & $Installer --uninstall --install-dir $installed
            }
        }
        Read-InstalledEnvironment
        if ($env:ARCSHARP_HOME -or ($env:PATH -split [IO.Path]::PathSeparator) -contains $installed -or
            (Test-Path -LiteralPath "$installed/arcsharp.dll") -or
            (Test-Path -LiteralPath "$installed/runtime") -or (Test-Path -LiteralPath "$installed/.polyinstall")) {
            throw 'Uninstall left compiler files or discovery settings behind.'
        }
        if ($IsWindows) {
            $remainingPath = [Environment]::GetEnvironmentVariable('Path', $scope) -split ';' -ne ''
            if (($remainingPath -join ';') -cne ($userPath -join ';')) {
                throw 'Uninstall changed an unrelated user PATH entry.'
            }
        }
        Write-Host 'Installer CLI discovery, SDK discovery and uninstall passed.'
    } finally {
        Pop-Location
    }
} finally {
    foreach ($name in $environment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $environment[$name])
    }
}
