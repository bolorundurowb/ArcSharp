<#
  Sets the ArcSharp build environment. Dot-source it:

    . tools\env.ps1

  Assumes a system .NET 11 SDK and Clang installation. If LLVM is in the
  default Windows location it is added to PATH so `clang` is reachable.
#>
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
$env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT = "1"

# Add LLVM to PATH if present so `clang` is reachable.
$llvmBin = "C:/Program Files/LLVM/bin"
if (($env:OS -eq "Windows_NT") -and (Test-Path $llvmBin) -and ($env:PATH -notlike "*$llvmBin*")) {
    $env:PATH = "$llvmBin;$env:PATH"
}
