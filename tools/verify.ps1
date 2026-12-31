<#
  End-to-end verification: builds the compiler, uses LLVM and clang to compile
  every sample to a native executable, then checks its exit code, output and ARC accounting
  (the `[arc] alloc=.. dead=.. freed=.. live=..` line printed to stderr). The samples are
  built with --verify, which compiles the accounting and checks into the runtime. A release
  build (no --verify) is checked for the same exit codes and output, and for no accounting
  lines on stderr.

  Usage:
    powershell -ExecutionPolicy Bypass -File tools\verify.ps1
    powershell -ExecutionPolicy Bypass -File tools\verify.ps1 -Clang "C:/Program Files/LLVM/bin/clang.exe"
    powershell -ExecutionPolicy Bypass -File tools\verify.ps1 -OptLevel 0
    powershell -ExecutionPolicy Bypass -File tools\verify.ps1 -Scope Shared
    powershell -ExecutionPolicy Bypass -File tools\verify.ps1 -Scope Native
#>
param(
  [string] $Clang,
  [ValidateSet("windows", "windows-arm64", "linux-x64", "linux-arm64", "macos-arm64")]
  [string] $Target,
  [ValidateSet("0", "1", "2", "3")]
  [string] $OptLevel = "2",
  [string] $CompilerVersion,
  [string] $SdkFeed,
  [ValidateSet("Full", "Shared", "Native")]
  [string] $Scope = "Full",
  [int] $Jobs = 0
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
. "$PSScriptRoot/env.ps1"

if (-not $Target) {
    $arch = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture
    if ($env:OS -eq "Windows_NT" -and $arch -eq "X64") { $Target = "windows" }
    elseif ($env:OS -eq "Windows_NT" -and $arch -eq "Arm64") { $Target = "windows-arm64" }
    elseif ($IsLinux -and $arch -eq "X64") { $Target = "linux-x64" }
    elseif ($IsLinux -and $arch -eq "Arm64") { $Target = "linux-arm64" }
    elseif ($IsMacOS -and $arch -eq "Arm64") { $Target = "macos-arm64" }
    else { throw "Unsupported verification host." }
}
if (-not $Clang) {
    $Clang = if ($env:OS -eq "Windows_NT") { "C:/Program Files/LLVM/bin/clang.exe" } else { "clang" }
}

Push-Location $root
try {
    $build = Join-Path ([IO.Path]::GetTempPath()) "arc-verify"
    if (Test-Path $build) { Remove-Item -Recurse -Force $build }
    New-Item -ItemType Directory -Force -Path (Join-Path $build "out") | Out-Null
    if ($IsMacOS) { $build = (& /bin/sh -c 'cd "$1" && pwd -P' -- $build).Trim() }

    $buildArgs = @("build", "-c", "Release")
    if ($CompilerVersion) { $buildArgs += "-p:Version=$CompilerVersion" }
    dotnet @buildArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { Write-Host "BUILD FAILED"; exit 1 }

    $dll = Join-Path $root "bin/Release/net11.0/arcsharp.dll"
    $runtime = Join-Path $root "runtime/arc_runtime.c"
    $script:pass = 0
    $script:fail = 0
    $script:idleServers = [System.Collections.Generic.Stack[object]]::new()
    $script:servers = [System.Collections.Generic.List[object]]::new()
    $script:parallelEnabled = $false
    $script:parallelWork = New-Object System.Collections.Generic.List[object]
    $script:parallelLimit = if ($Jobs -gt 0) { $Jobs } else { [Math]::Max(1, [Environment]::ProcessorCount) }

    # Windows PowerShell turns a native command's stderr into an error record,
    # and PowerShell 7 does the same while ErrorActionPreference is Stop.
    # The compiler writes progress lines such as "[arcsharp] wrote ..." there,
    # so read both streams from the process instead of calling dotnet directly.
    function ConvertTo-CompilerServerJson {
        param([string[]] $CompilerArgs, [hashtable] $Environment)
        $encoded = foreach ($argument in $CompilerArgs) {
            $escaped = ([string]$argument).Replace('\', '\\').Replace('"', '\"').Replace("`r", '\r').Replace("`n", '\n').Replace("`t", '\t')
            '"' + $escaped + '"'
        }
        $json = '{"args":[' + ($encoded -join ',') + ']'
        if ($null -ne $Environment) {
            $pairs = foreach ($key in $Environment.Keys) {
                $name = ([string]$key).Replace('\', '\\').Replace('"', '\"')
                if ($null -eq $Environment[$key]) {
                    '"' + $name + '":null'
                } else {
                    $value = ([string]$Environment[$key]).Replace('\', '\\').Replace('"', '\"').Replace("`r", '\r').Replace("`n", '\n').Replace("`t", '\t')
                    '"' + $name + '":"' + $value + '"'
                }
            }
            $json += ',"environment":{' + ($pairs -join ',') + '}'
        }
        return $json + '}'
    }

    function Start-CompilerServer {
        $start = New-Object System.Diagnostics.ProcessStartInfo
        $start.FileName = "dotnet"
        $start.WorkingDirectory = $root
        $start.UseShellExecute = $false
        $start.RedirectStandardInput = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.CreateNoWindow = $true
        $start.Arguments = '"' + $dll + '" --server'
        $utf8 = New-Object System.Text.UTF8Encoding $false
        if ($null -ne $start.PSObject.Properties["StandardInputEncoding"]) {
            $start.StandardInputEncoding = $utf8
            $start.StandardOutputEncoding = $utf8
            $start.StandardErrorEncoding = $utf8
        }
        $process = New-Object System.Diagnostics.Process
        $process.StartInfo = $start
        [void]$process.Start()
        $script:servers.Add($process)
        [void]$process.StandardError.ReadToEndAsync()
        return $process
    }

    function Stop-CompilerServer {
        foreach ($server in $script:servers) {
            try {
                $server.StandardInput.Close()
                if (-not $server.WaitForExit(5000)) { $server.Kill() }
            } catch {
                try { $server.Kill() } catch { }
            } finally {
                $server.Dispose()
            }
        }
    }

    function Invoke-CompilerServer {
        param([string[]] $CompilerArgs, [hashtable] $Environment)
        $work = Start-Captured (@($dll) + $CompilerArgs) $Environment
        return Wait-Captured $work
    }

    function Wait-Captured {
        param($Work)
        $line = $Work.Response.GetAwaiter().GetResult()
        if ($null -eq $line) {
            return @{ Out = ""; Err = "error: compiler server exited"; ExitCode = 1 }
        }

        $script:idleServers.Push($Work.Server)
        $response = $line | ConvertFrom-Json
        return @{ Out = [string]$response.out; Err = [string]$response.err; ExitCode = [int]$response.exitCode }
    }

    function Invoke-Captured {
        param([string[]] $Arguments, [hashtable] $Environment, [string] $Executable = "dotnet",
            [byte[]] $StandardInput)
        if ($Executable -eq "dotnet" -and $Arguments.Count -ge 1 -and $Arguments[0] -eq $dll -and -not $PSBoundParameters.ContainsKey("StandardInput")) {
            $compilerArgs = if ($Arguments.Count -gt 1) { $Arguments[1..($Arguments.Count - 1)] } else { @() }
            return Invoke-CompilerServer $compilerArgs $Environment
        }

        $start = New-Object System.Diagnostics.ProcessStartInfo
        $start.FileName = $Executable
        $start.WorkingDirectory = $root
        $start.UseShellExecute = $false
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $start.CreateNoWindow = $true
        if ($null -ne $Environment) {
            foreach ($key in $Environment.Keys) {
                if ($null -eq $Environment[$key]) {
                    $start.EnvironmentVariables.Remove($key)
                } else {
                    $start.EnvironmentVariables[$key] = [string]$Environment[$key]
                }
            }
        }
        $start.Arguments = ($Arguments | ForEach-Object {
            '"' + ($_ -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'
        }) -join ' '
        $start.RedirectStandardInput = $PSBoundParameters.ContainsKey("StandardInput")
        $restoreInputEncoding = $null
        if ($start.RedirectStandardInput) {
            $utf8NoBom = New-Object System.Text.UTF8Encoding $false
            if ($null -ne $start.PSObject.Properties["StandardInputEncoding"]) {
                $start.StandardInputEncoding = $utf8NoBom
            } else {
                # .NET Framework builds the redirected stdin writer from
                # Console.InputEncoding and flushes that encoding's preamble.
                try {
                    if ([Console]::InputEncoding.GetPreamble().Length -gt 0) {
                        $restoreInputEncoding = [Console]::InputEncoding
                        [Console]::InputEncoding = $utf8NoBom
                    }
                } catch {
                    # Leave the inherited encoding when the console cannot be changed.
                }
            }
        }

        $process = New-Object System.Diagnostics.Process
        $process.StartInfo = $start
        try {
            [void]$process.Start()
            $stdout = $process.StandardOutput.ReadToEndAsync()
            $stderr = $process.StandardError.ReadToEndAsync()
            if ($start.RedirectStandardInput) {
                $inputStream = $process.StandardInput.BaseStream
                $inputStream.Write($StandardInput, 0, $StandardInput.Length)
                $inputStream.Close()
            }
            [void]$process.WaitForExit()
            [void]$stdout.Wait()
            [void]$stderr.Wait()
            return @{ Out = $stdout.Result; Err = $stderr.Result; ExitCode = $process.ExitCode }
        } finally {
            if ($null -ne $restoreInputEncoding) {
                [Console]::InputEncoding = $restoreInputEncoding
            }
        }
    }

    function Start-Captured {
        param([string[]] $Arguments, [hashtable] $Environment)
        $server = if ($script:idleServers.Count) { $script:idleServers.Pop() } else { Start-CompilerServer }
        $compilerArgs = @($Arguments | Select-Object -Skip 1)
        $server.StandardInput.WriteLine((ConvertTo-CompilerServerJson $compilerArgs $Environment))
        return @{ Server = $server; Response = $server.StandardOutput.ReadLineAsync() }
    }

    function Complete-ParallelWork {
        foreach ($item in $script:parallelWork) {
            $run = Wait-Captured $item.Work
            & $item.Complete $run $item.Context
        }
        $script:parallelWork.Clear()
    }

    function Wait-ParallelSlot {
        if (-not $script:parallelEnabled -or $script:parallelLimit -le 1) {
            return
        }

        while ($script:parallelWork.Count -ge $script:parallelLimit) {
            $item = $script:parallelWork[0]
            $script:parallelWork.RemoveAt(0)
            $run = Wait-Captured $item.Work
            & $item.Complete $run $item.Context
        }
    }

    function Submit-ParallelWork {
        param($Work, $Context, [scriptblock] $Complete)
        if (-not $script:parallelEnabled -or $script:parallelLimit -le 1) {
            $run = Wait-Captured $Work
            & $Complete $run $Context
            return
        }

        $script:parallelWork.Add(@{ Work = $Work; Context = $Context; Complete = $Complete })
    }

    function Invoke-Sample {
        param(
            [string]   $Name,
            [string]   $Accounting,
            [string]   $Want,
            [string[]] $Sources,
            [int]      $ExpectedExitCode = 0,
            [switch]   $NoBounds,
            [switch]   $UseDefaultOptimisation,
            [switch]   $ResponseFile,
            [string]   $InputResponse,
            [string]   $LibraryDirectory,
            [hashtable] $Environment = @{ ARC_CHECK = "1" },
            [switch]   $Balanced,
            [int]      $Live = -1
        )
        $srcs = @($Sources | ForEach-Object { Join-Path $root "samples/$_.cs" })
        if ($InputResponse) { $srcs += "@$InputResponse" }
        if ($LibraryDirectory) {
            $srcs += @(Get-ChildItem -LiteralPath $LibraryDirectory -Filter "*.cs" -File | Sort-Object Name | ForEach-Object { $_.FullName })
        }
        $outBase = Join-Path $build "out/$Name"
        $a = @() + $srcs + @("-o", $outBase, "--target", $Target, "--clang", $Clang, "--runtime", $runtime, "--verify", "--run")
        if (-not $UseDefaultOptimisation) { $a += "-O$OptLevel" }
        if ($NoBounds) { $a += "--no-bounds" }
        if ($ResponseFile) {
            $responsePath = Join-Path $build "$Name arguments.rsp"
            $librarySource = Join-Path $build "$Name library.cs"
            Copy-Item -LiteralPath $srcs[1] -Destination $librarySource
            $lines = @("  # Shared library inputs", "", "--origin", "Sample.Library/1.0.0", $librarySource) + $a[$srcs.Count..($a.Count - 1)]
            [IO.File]::WriteAllLines($responsePath, [string[]]$lines)
            $a = @($srcs[0], "@$responsePath")
        }
        Wait-ParallelSlot
        $work = Start-Captured -Arguments (@($dll) + $a) -Environment $Environment
        Submit-ParallelWork $work @{
            Name = $Name
            Accounting = $Accounting
            Want = $Want
            Exit = $ExpectedExitCode
            OutBase = $outBase
            Balanced = [bool]$Balanced
            Live = [int]$Live
        } {
            param($run, $ctx)
            $out = $run.Out
            $err = $run.Err
            $arc = ($err -split "`r?`n" | Where-Object { $_ -match '\[arc\] alloc=' }) -join ""
            $wroteIr = Test-Path -LiteralPath "$($ctx.OutBase).ll"
            # Native completion timing and host-dependent paths can change allocation counts.
            $accountingOk = $arc -ceq "[arc] $($ctx.Accounting)"
            if ($ctx.Balanced) {
                $accountingOk = $arc -cmatch '^\[arc\] alloc=(\d+) dead=\1 freed=\1 live=0$'
            }
            elseif ($ctx.Live -ge 0) {
                $accountingOk = $arc -cmatch "^\[arc\] alloc=(\d+) dead=(\d+) freed=\2 live=$($ctx.Live)$"
            }
            $ok = ($run.ExitCode -eq $ctx.Exit) -and $accountingOk -and ($out -match [regex]::Escape($ctx.Want)) -and ($err -notmatch '\[arc-check\]') -and -not $wroteIr
            if ($ok) {
                Write-Host "PASS  $($ctx.Name)  ($arc; output ok)"
                $err -split "`r?`n" | Where-Object { $_ -match '^\[arc-stats\]' } | ForEach-Object {
                    Write-Host "      $($ctx.Name)  $_"
                }
                $script:pass++
            }
            else {
                Write-Host "FAIL  $($ctx.Name)  want_exit=$($ctx.Exit) got_exit=$($run.ExitCode) want='[arc] $($ctx.Accounting)' got='$arc' want_out='$($ctx.Want)' got_out='$out'"
                if ($wroteIr) { Write-Host "Native build unexpectedly wrote $($ctx.OutBase).ll" }
                Write-Host $err
                $script:fail++
            }
        }
    }

    # Same as Invoke-Sample, with ARC_LEAKS=1. Patterns are .NET regexes matched
    # against the whole stderr. Absent patterns must not match.
    function Invoke-LeakCheck {
        param(
            [string]   $Name,
            [int]      $Live,
            [string]   $Want,
            [string[]] $Sources,
            [string[]] $Patterns,
            [string[]] $Absent
        )
        $srcs = @($Sources | ForEach-Object { Join-Path $root "samples/$_.cs" })
        $outBase = Join-Path $build "out/leak_$Name"
        $a = @() + $srcs + @("-o", $outBase, "--target", $Target, "--clang", $Clang, "--runtime", $runtime, "--verify", "--run", "-O$OptLevel")
        Wait-ParallelSlot
        $work = Start-Captured -Arguments (@($dll) + $a) -Environment @{ ARC_LEAKS = "1"; ARC_CHECK = "1" }
        Submit-ParallelWork $work @{
            Name = $Name
            Live = $Live
            Want = $Want
            Patterns = $Patterns
            Absent = $Absent
            OutBase = $outBase
            Target = $Target
        } {
            param($run, $ctx)
            $out = $run.Out
            $err = $run.Err
            $arc = ($err -split "`r?`n" | Where-Object { $_ -match '\[arc\] alloc=' }) -join ""
            $gotLive = if ($arc -match 'live=(\d+)') { [int]$Matches[1] } else { -1 }
            $missing = @($ctx.Patterns | Where-Object { $err -notmatch $_ })
            $present = @($ctx.Absent | Where-Object { $err -match $_ })
            if ($ctx.Target -in @("windows", "windows-arm64") -and -not (Test-Path -LiteralPath "$($ctx.OutBase).pdb" -PathType Leaf)) {
                $missing += "$($ctx.OutBase).pdb"
            }
            $ok = ($run.ExitCode -eq 0) -and ($gotLive -eq $ctx.Live) -and ($out -match [regex]::Escape($ctx.Want)) -and ($err -notmatch '\[arc-check\]') -and ($missing.Count -eq 0) -and ($present.Count -eq 0)
            if ($ok) {
                Write-Host "PASS  leak/$($ctx.Name)  ($arc)"
                $script:pass++
            }
            else {
                Write-Host "FAIL  leak/$($ctx.Name)  want_live=$($ctx.Live) got='$arc' missing='$($missing -join ' | ')' unexpected='$($present -join ' | ')'"
                Write-Host $err
                $script:fail++
            }
        }
    }

    # A program that must be rejected. The compiler stops after emitting IR,
    # so this needs no clang. The expected code has to appear in the output.
    function Invoke-MustFail {
        param(
            [string]   $Name,
            [string]   $Code,
            [string[]] $Sources
        )
        $srcs = @($Sources | ForEach-Object { Join-Path $root "samples/negative/$_.cs" })
        $outBase = Join-Path $build "out/neg_$Name"
        $a = @() + $srcs + @("-o", $outBase, "--target", $Target, "--emit-llvm")
        Wait-ParallelSlot
        $work = Start-Captured (@($dll) + $a)
        Submit-ParallelWork $work @{ Name = $Name; Code = $Code } {
            param($run, $ctx)
            $text = $run.Out + $run.Err
            $ok = ($run.ExitCode -ne 0) -and ($text -match [regex]::Escape($ctx.Code))
            if ($ok) {
                Write-Host "PASS  neg/$($ctx.Name)  ($($ctx.Code))"
                $script:pass++
            }
            else {
                Write-Host "FAIL  neg/$($ctx.Name)  want_code=$($ctx.Code) exit=$($run.ExitCode) output='$text'"
                $script:fail++
            }
        }
    }

    # A program that compiles and then aborts at run time with exit code 70 and
    # a message on stderr. The sources live in samples/negative. When
    # $Accounting is given, the complete [arc] line must match it as well.
    function Invoke-RuntimeAbort {
        param(
            [string]   $Name,
            [string]   $Want,
            [string[]] $Sources,
            [string]   $Accounting = ""
        )
        $srcs = @($Sources | ForEach-Object { Join-Path $root "samples/negative/$_.cs" })
        $outBase = Join-Path $build "out/abort_$Name"
        $a = @() + $srcs + @("-o", $outBase, "--target", $Target, "--clang", $Clang, "--runtime", $runtime, "--verify", "--run", "-O$OptLevel")
        Wait-ParallelSlot
        $work = Start-Captured -Arguments (@($dll) + $a) -Environment @{ ARC_CHECK = "1" }
        Submit-ParallelWork $work @{ Name = $Name; Want = $Want; Accounting = $Accounting } {
            param($run, $ctx)
            $ok = ($run.ExitCode -eq 70) -and ($run.Err -match [regex]::Escape($ctx.Want)) -and ($run.Out -notmatch "not reached")
            if ($ok -and $ctx.Accounting -ne "") {
                $arc = ($run.Err -split "`r?`n" | Where-Object { $_ -match '\[arc\] alloc=' }) -join ""
                $ok = ($arc -ceq "[arc] $($ctx.Accounting)")
            }

            if ($ok) {
                Write-Host "PASS  abort/$($ctx.Name)  ($($ctx.Want))"
                $script:pass++
            }
            else {
                Write-Host "FAIL  abort/$($ctx.Name)  want='$($ctx.Want)' exit=$($run.ExitCode) output='$($run.Out)' errors='$($run.Err)'"
                $script:fail++
            }
        }
    }

    # A release build, without --verify, run with the verification environment
    # variables set. They must have no effect: stderr has no [arc] lines and the
    # exit code and output match the verify build.
    function Invoke-Release {
        param(
            [string]   $Name,
            [int]      $ExpectedExitCode,
            [string]   $Want,
            [string]   $Source,
            [string]   $Stderr = ""
        )
        $src = Join-Path $root "samples/$Source.cs"
        $outBase = Join-Path $build "out/release_$Name"
        $a = @($src, "-o", $outBase, "--target", $Target, "--clang", $Clang, "--runtime", $runtime, "--run", "-O$OptLevel")
        Wait-ParallelSlot
        $work = Start-Captured -Arguments (@($dll) + $a) -Environment @{ ARC_CHECK = "1"; ARC_LEAKS = "1"; ARC_STATS = "1" }
        Submit-ParallelWork $work @{
            Name = $Name
            Exit = $ExpectedExitCode
            Want = $Want
            Stderr = $Stderr
        } {
            param($run, $ctx)
            $accounting = '\[arc\] (alloc|survivor|cycle|allocation stack)|\[arc-'
            $ok = ($run.ExitCode -eq $ctx.Exit) -and ($run.Out -match [regex]::Escape($ctx.Want)) -and ($run.Err -notmatch $accounting) -and ($ctx.Stderr -eq "" -or $run.Err -match [regex]::Escape($ctx.Stderr))
            if ($ok) {
                Write-Host "PASS  release/$($ctx.Name)  (exit $($ctx.Exit); no accounting output)"
                $script:pass++
            }
            else {
                Write-Host "FAIL  release/$($ctx.Name)  want_exit=$($ctx.Exit) got_exit=$($run.ExitCode) want_out='$($ctx.Want)' got_out='$($run.Out)' err='$($run.Err)'"
                $script:fail++
            }
        }
    }

    # A command line that must be rejected without crashing the compiler.
    function Invoke-Usage {
        param(
            [string]   $Name,
            [string]   $Want,
            [string[]] $Arguments
        )
        $run = Invoke-Captured (@($dll) + $Arguments)
        $text = $run.Out + $run.Err
        $ok = ($run.ExitCode -eq 2) -and ($text -match [regex]::Escape($Want))
        if ($ok) {
            Write-Host "PASS  usage/$Name  ($Want)"
            $script:pass++
        }
        else {
            Write-Host "FAIL  usage/$Name  want='$Want' exit=$($run.ExitCode) output='$text'"
            $script:fail++
        }
    }

    # A program that compiles, with a diagnostic either present or absent.
    function Invoke-Warns {
        param(
            [string]   $Name,
            [string]   $Code,
            [bool]     $Expected,
            [string[]] $Sources
        )
        $srcs = @($Sources | ForEach-Object { Join-Path $root "samples/$_.cs" })
        $outBase = Join-Path $build "out/warn_$Name"
        $a = @() + $srcs + @("-o", $outBase, "--target", $Target, "--emit-llvm")
        Wait-ParallelSlot
        $work = Start-Captured (@($dll) + $a)
        Submit-ParallelWork $work @{
            Name = $Name
            Code = $Code
            Expected = $Expected
            OutBase = $outBase
        } {
            param($run, $ctx)
            $text = $run.Out + $run.Err
            $found = $text -match [regex]::Escape($ctx.Code)
            $ok = ($run.ExitCode -eq 0) -and ($found -eq $ctx.Expected) -and (Test-Path -LiteralPath "$($ctx.OutBase).ll" -PathType Leaf)
            if ($ok) {
                $want = if ($ctx.Expected) { "warns" } else { "clean" }
                Write-Host "PASS  warn/$($ctx.Name)  ($($ctx.Code) $want)"
                $script:pass++
            }
            else {
                Write-Host "FAIL  warn/$($ctx.Name)  want_code=$($ctx.Code) expected=$($ctx.Expected) exit=$($run.ExitCode) output='$text'"
                $script:fail++
            }
        }
    }

    function Write-SdkResult {
        param([string] $Name, [bool] $Ok, [string] $Detail, [string] $Output = "")
        if ($Ok) {
            Write-Host "PASS  $Name  ($Detail)"
            $script:pass++
        }
        else {
            Write-Host "FAIL  $Name  ($Detail)"
            if ($Output) { Write-Host $Output }
            $script:fail++
        }
    }

    Write-Host "=== ArcSharp verification ($Target, $Scope) ==="
    $runShared = $Scope -in "Full", "Shared"
    $runNative = $Scope -in "Full", "Native"

    if ($runShared) {
    Write-Host "--- server target machine reuse ---"
    # Stop after object emission deliberately. Cross-target linking depends on
    # toolchains and system libraries that are outside the host verification.
    foreach ($case in @(
        @{ Target = "windows"; Opt = 0; Extension = ".obj" },
        @{ Target = "linux-arm64"; Opt = 2; Extension = ".o" },
        @{ Target = "windows-arm64"; Opt = 1; Extension = ".obj" },
        @{ Target = "linux-x64"; Opt = 3; Extension = ".o" },
        @{ Target = "macos-arm64"; Opt = 2; Extension = ".o" },
        @{ Target = "windows"; Opt = 2; Extension = ".obj" }
    )) {
        $outBase = Join-Path $build "out/server-target-$($case.Target)-$($case.Opt)"
        $missingRuntime = Join-Path $build "missing-runtime.c"
        $run = Invoke-Captured @($dll, (Join-Path $root "samples/literal_constants.cs"), "--target", $case.Target, "-O$($case.Opt)", "--runtime", $missingRuntime, "-o", $outBase)
        $object = $outBase + $case.Extension
        $ok = ($run.ExitCode -eq 2) -and ($run.Err -match 'runtime source.*was not found') -and (Test-Path $object) -and ((Get-Item $object).Length -gt 0)
        Write-SdkResult "server-target/$($case.Target)-O$($case.Opt)" $ok "object emission completed" ($run.Out + $run.Err)
    }

    Write-Host "--- lower every core library type ---"
    $lowerAll = Invoke-Captured @($dll, (Join-Path $root "samples/inherit.cs"), "--check", "--lower-all", "--target", $Target)
    if ($lowerAll.ExitCode -eq 0) {
        Write-Host "PASS  lower-all  (core library lowered)"
        $script:pass++
    }
    else {
        Write-Host "FAIL  lower-all  exit=$($lowerAll.ExitCode)"
        Write-Host ($lowerAll.Out + $lowerAll.Err)
        $script:fail++
    }

    Write-Host "--- scheduler cleanup discovery ---"
    foreach ($case in @(
        @{ Name = "synchronous"; Sources = @("bench/churn.cs", "bench/types.cs"); Expected = $false },
        @{ Name = "indirect-async"; Sources = @("samples/async_shutdown.cs"); Expected = $true }
    )) {
        $outBase = Join-Path $build "out/scheduler_$($case.Name)"
        $sources = @($case.Sources | ForEach-Object { Join-Path $root $_ })
        $run = Invoke-Captured (@($dll) + $sources + @("--emit-llvm", "--target", $Target, "-o", $outBase))
        $schedulerPresent = $false
        if ($run.ExitCode -eq 0 -and (Test-Path "$outBase.ll")) {
            $schedulerPresent = [bool](Select-String -Path "$outBase.ll" -Pattern '^define .*AsyncScheduler__')
        }
        Write-SdkResult "scheduler/$($case.Name)" (($run.ExitCode -eq 0) -and (Test-Path "$outBase.ll") -and ($schedulerPresent -eq $case.Expected)) "scheduler present=$schedulerPresent" ($run.Out + $run.Err)
    }

    Write-Host "--- compiler server input reuse ---"
    $editSource = Join-Path $build "server-input.cs"
    $serverOut = Join-Path $build "out/server-input"
    foreach ($case in @(
        @{ Name = "executable"; Source = 'class Program { static void Main() { Console.WriteLine(42); } }'; Options = @(); Expected = 0 },
        @{ Name = "library"; Source = 'using System.Runtime.InteropServices; class Library { [UnmanagedCallersOnly(EntryPoint = "test_export")] public static int Export() => 42; }'; Options = @("--library"); Expected = 0 },
        @{ Name = "invalid"; Source = 'class Program { static void Main() { Missing(); } }'; Options = @(); Expected = 1 },
        @{ Name = "missing-entry"; Source = 'class Program { static int Value() => 7; }'; Options = @(); Expected = 1 },
        @{ Name = "edited"; Source = 'class Program { static void Main() { Console.WriteLine(7); } }'; Options = @(); Expected = 0 }
    )) {
        Set-Content -LiteralPath $editSource -Value $case.Source -Encoding UTF8
        $arguments = @($dll, $editSource, "--emit-llvm", "--target", $Target, "-o", $serverOut) + $case.Options
        $cold = Invoke-Captured $arguments -StandardInput ([byte[]]@())
        $coldIr = if ($cold.ExitCode -eq 0) { (Get-FileHash "$serverOut.ll").Hash } else { "" }
        $warm = Invoke-Captured $arguments
        $warmIr = if ($warm.ExitCode -eq 0) { (Get-FileHash "$serverOut.ll").Hash } else { "" }
        $matches = ($cold.ExitCode -eq $case.Expected) -and ($warm.ExitCode -eq $cold.ExitCode) -and ($warm.Out -ceq $cold.Out) -and ($warm.Err -ceq $cold.Err) -and ($warmIr -eq $coldIr)
        Write-SdkResult "server-input/$($case.Name)" $matches "exit=$($warm.ExitCode), identical diagnostics and IR" ($warm.Out + $warm.Err + $cold.Out + $cold.Err)
    }

    # The analyser ships with its own Roslyn tests. They run here so the
    # harness stays the single gate; the samples below do the end-to-end work.
    Write-Host "--- analyser unit tests ---"
    $testProject = Join-Path $root "analyzers/ArcSharp.Analyzers.Tests/ArcSharp.Analyzers.Tests.csproj"
    $tests = Invoke-Captured @("test", $testProject, "-c", "Release", "--nologo", "-v", "q")
    if ($tests.ExitCode -eq 0) {
        Write-Host "PASS  analyser tests"
        $script:pass++
    }
    else {
        Write-Host "FAIL  analyser tests"
        Write-Host ($tests.Out + $tests.Err)
        $script:fail++
    }

    Write-Host "--- language server unit tests ---"
    $lspTestProject = Join-Path $root "lsp/ArcSharp.LanguageServer.Tests/ArcSharp.LanguageServer.Tests.csproj"
    $lspTests = Invoke-Captured @("test", $lspTestProject, "-c", "Release", "--nologo", "-v", "q")
    if ($lspTests.ExitCode -eq 0) {
        Write-Host "PASS  language server tests"
        $script:pass++
    }
    else {
        Write-Host "FAIL  language server tests"
        Write-Host ($lspTests.Out + $lspTests.Err)
        $script:fail++
    }

    Write-Host "--- reference surface ---"
    $surfaceDll = Join-Path $root "ref/ArcSharp.References/bin/Release/net11.0/ArcSharp.References.dll"
    $surfaceProject = Join-Path $root "ref/ArcSharp.References.Check/ArcSharp.References.Check.csproj"
    $surface = Invoke-Captured @("run", "--project", $surfaceProject, "-c", "Release", "-v", "q", "--", $surfaceDll)
    if ($surface.ExitCode -eq 0) {
        Write-Host "PASS  reference surface"
        $script:pass++
    }
    else {
        Write-Host "FAIL  reference surface"
        Write-Host ($surface.Out + $surface.Err)
        $script:fail++
    }
    Write-Host "--- loop scratch IR ---"
    $loopIrBase = Join-Path $build "out/loop-scratch-ir"
    $loopIr = Invoke-Captured @($dll, (Join-Path $root "samples/loop_scratch.cs"), "--emit-llvm", "--target", $Target, "-o", $loopIrBase)
    $outsidePrologue = 0
    $methodCount = 0
    if ($loopIr.ExitCode -eq 0 -and (Test-Path "$loopIrBase.ll")) {
        $module = Get-Content -LiteralPath "$loopIrBase.ll" -Raw
        foreach ($method in [regex]::Matches($module, '(?ms)^define [^\r\n]*\{.*?^\}')) {
            if ($method.Value -notmatch '(?m)^prologue:') { continue }
            $methodCount++
            $block = ""
            foreach ($line in ($method.Value -split "`r?`n")) {
                if ($line -match '^([\w.]+):') { $block = $Matches[1] }
                if ($block -ne "prologue" -and $line -match ' = alloca ') { $outsidePrologue++ }
            }
        }
    }
    Write-SdkResult "loop-scratch/ir" (($loopIr.ExitCode -eq 0) -and ($methodCount -gt 0) -and ($outsidePrologue -eq 0)) "method allocas outside prologue=$outsidePrologue" ($loopIr.Out + $loopIr.Err)

    Write-Host "--- runtime check IR ---"
    $checkIrBase = Join-Path $build "out/runtime-checks-ir"
    $checkIr = Invoke-Captured @($dll, (Join-Path $root "samples/runtime_checks.cs"), "--emit-llvm", "--target", $Target, "-o", $checkIrBase)
    $failureCalls = 0
    $hotCalls = 0
    if ($checkIr.ExitCode -eq 0 -and (Test-Path "$checkIrBase.ll")) {
        $block = ""
        foreach ($line in (Get-Content -LiteralPath "$checkIrBase.ll")) {
            if ($line -match '^([\w.]+):') { $block = $Matches[1] }
            if ($line -match 'call void @arc_(null|bounds|div|overflow)_check\(') {
                if ($block -match '^fail\d+$') { $failureCalls++ } else { $hotCalls++ }
            }
        }
    }
    Write-SdkResult "runtime-checks/ir" (($checkIr.ExitCode -eq 0) -and ($failureCalls -gt 0) -and ($hotCalls -eq 0)) "check helpers on success paths=$hotCalls" ($checkIr.Out + $checkIr.Err)

    }

    if ($runNative) {
    Write-Host "--- ArcSharp.Sdk (dotnet build and dotnet run) ---"
    # The SDK is packed into a local feed. The sample's nuget.config names that feed alone,
    # because the SDK resolver ignores -p:RestoreSources. The cache is private to this run,
    # so an earlier packed copy cannot be reused.
    $sdkProject = Join-Path $root "sdk/ArcSharp.Sdk/ArcSharp.Sdk.csproj"
    if (!$SdkFeed) { $SdkFeed = Join-Path $build "sdk-feed" }
    $sdkEnv = @{ NUGET_PACKAGES = Join-Path $build "sdk-packages"; ARCSHARP_HOME = "" }
    $sdkProps = @(
        "-p:ArcSharpCompilerPath=$dll",
        "-p:ArcSharpClangPath=$Clang",
        "-p:ArcSharpRuntimePath=$runtime",
        "-p:ArcSharpTarget=$Target"
    )
    $sdkNuGetConfig = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="arcsharp-verify" value="$SdkFeed" />
  </packageSources>
</configuration>
"@

    # A project folder with the sample project file, a nuget.config for the local feed,
    # and the given program. Each project gets its own folder under the build directory.
    function New-SdkProject {
        param([string] $Name, [string] $Program)
        $dir = Join-Path $build "sdk/$Name"
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        Copy-Item -LiteralPath (Join-Path $root "samples/sdk/sdk_hello/sdk_hello.csproj") -Destination $dir
        Copy-Item -LiteralPath $Program -Destination (Join-Path $dir "Program.cs")
        Set-Content -LiteralPath (Join-Path $dir "nuget.config") -Value $sdkNuGetConfig -Encoding utf8
        return (Join-Path $dir "sdk_hello.csproj")
    }

    $pack = Invoke-Captured @("pack", $sdkProject, "-c", "Release", "-o", $SdkFeed, "-v", "q") -Environment $sdkEnv
    Write-SdkResult "sdk/pack" ($pack.ExitCode -eq 0) "exit=$($pack.ExitCode)" ($pack.Out + $pack.Err)

    $appProject = New-SdkProject "sdk-app" (Join-Path $root "samples/sdk/sdk_hello/Program.cs")
    $debugRun = Invoke-Captured (@("run", "--project", $appProject) + $sdkProps) -Environment $sdkEnv
    $debugArc = ($debugRun.Err -split "`r?`n" | Where-Object { $_ -match '\[arc\] alloc=' }) -join ""
    Write-SdkResult "sdk/run-debug" (($debugRun.ExitCode -eq 0) -and ($debugRun.Out -match "Hello, ArcSharp SDK!") -and ($debugArc -ceq "[arc] alloc=6 dead=6 freed=6 live=0")) "exit=$($debugRun.ExitCode) $debugArc" ($debugRun.Out + $debugRun.Err)

    # Release builds omit --verify, so the program prints no accounting line.
    $releaseRun = Invoke-Captured (@("run", "--project", $appProject, "-c", "Release") + $sdkProps) -Environment $sdkEnv
    Write-SdkResult "sdk/run-release" (($releaseRun.ExitCode -eq 0) -and ($releaseRun.Out -match "Hello, ArcSharp SDK!") -and ($releaseRun.Err -notmatch '\[arc\] alloc=')) "exit=$($releaseRun.ExitCode), no accounting line" ($releaseRun.Out + $releaseRun.Err)

    function Test-SdkIncrementalBuild {
        param([string] $Name, [bool] $ExpectCompile, [string[]] $Options = @())
        $result = Invoke-Captured (@("build", $appProject) + $sdkProps + $Options) -Environment $sdkEnv
        $output = $result.Out + $result.Err
        $compiled = $output -match '\[arcsharp\] wrote '
        Write-SdkResult "sdk/$Name" (($result.ExitCode -eq 0) -and ($compiled -eq $ExpectCompile)) "exit=$($result.ExitCode), compiled=$compiled" $output
    }

    $appDirectory = Split-Path -Parent $appProject
    $extraSource = Join-Path $appDirectory "Extra.cs"
    $sdkExecutable = "sdk_hello"
    if ($Target -in @("windows", "windows-arm64")) { $sdkExecutable += ".exe" }

    Test-SdkIncrementalBuild "incremental-unchanged" $false
    Add-Content -LiteralPath (Join-Path $appDirectory "Program.cs") -Value "// Edited source"
    Test-SdkIncrementalBuild "incremental-edited-source" $true
    Set-Content -LiteralPath $extraSource -Value "class Extra {}"
    (Get-Item -LiteralPath $extraSource).LastWriteTimeUtc = [DateTime]::UtcNow.AddDays(-1)
    Test-SdkIncrementalBuild "incremental-added-source" $true
    Remove-Item -LiteralPath $extraSource
    Test-SdkIncrementalBuild "incremental-removed-source" $true
    Test-SdkIncrementalBuild "incremental-changed-option" $true @("-p:ArcSharpVerify=false")
    Test-SdkIncrementalBuild "incremental-same-option" $false @("-p:ArcSharpVerify=false")
    Remove-Item -LiteralPath (Join-Path $appDirectory "bin/Debug/$sdkExecutable") -ErrorAction SilentlyContinue
    Test-SdkIncrementalBuild "incremental-missing-executable" $true @("-p:ArcSharpVerify=false")
    if ($Target -in @("windows", "windows-arm64")) {
        Remove-Item -LiteralPath (Join-Path $appDirectory "bin/Debug/sdk_hello.pdb") -ErrorAction SilentlyContinue
        Test-SdkIncrementalBuild "incremental-missing-pdb" $true @("-p:ArcSharpVerify=false")
    }

    $noCompiler = Invoke-Captured @("build", $appProject) -Environment $sdkEnv
    Write-SdkResult "sdk/missing-compiler" (($noCompiler.ExitCode -ne 0) -and (($noCompiler.Out + $noCompiler.Err) -match "Set ArcSharpCompilerPath")) "exit=$($noCompiler.ExitCode), names the property" ($noCompiler.Out + $noCompiler.Err)

    $diagProject = New-SdkProject "sdk-diagnostic" (Join-Path $root "samples/negative/break.cs")
    $diag = Invoke-Captured (@("build", $diagProject) + $sdkProps) -Environment $sdkEnv
    Write-SdkResult "sdk/diagnostic" (($diag.ExitCode -ne 0) -and (($diag.Out + $diag.Err) -match "CS0139")) "exit=$($diag.ExitCode), compiler error reported" ($diag.Out + $diag.Err)

    # Native shared library output, C ABI and runtime boundary.
    $sharedExt = if ($Target -in @("windows", "windows-arm64")) { ".dll" } elseif ($Target -eq "macos-arm64") { ".dylib" } else { ".so" }
    $cliLibBase = Join-Path $build "native_lib_cli"
    $cliLibPath = $cliLibBase + $sharedExt
    $cliHeaderPath = $cliLibBase + ".h"
    $cliLib = Invoke-Captured @($dll, (Join-Path $root "samples/native_lib.cs"), "--library", "-o", $cliLibBase, "--target", $Target, "--clang", $Clang, "--runtime", $runtime, "--verify")
    $cliLibExists = (Test-Path -LiteralPath $cliLibPath) -and (Test-Path -LiteralPath $cliHeaderPath)
    Write-SdkResult "native-lib/cli" (($cliLib.ExitCode -eq 0) -and $cliLibExists) "exit=$($cliLib.ExitCode), output=$(Split-Path -Leaf $cliLibPath)" ($cliLib.Out + $cliLib.Err)

    # Windows import names and Linux and macOS symbol names are ASCII in the
    # executable. The TLS program shows that the pattern can find them.
    $networkCode = if ($Target -in @("windows", "windows-arm64")) { '(?i)ws2_32\.dll|secur32\.dll|crypt32\.dll' } else { 'arc_tls_create' }
    foreach ($case in @(@{ Name = "without-network"; Source = "inherit"; Expected = $false }, @{ Name = "with-tls"; Source = "m20_tls"; Expected = $true })) {
        $linkBase = Join-Path $build "out/link_$($case.Name)"
        $link = Invoke-Captured @($dll, (Join-Path $root "samples/$($case.Source).cs"), "-o", $linkBase, "--target", $Target, "--clang", $Clang, "--runtime", $runtime, "-O$OptLevel")
        $linkImage = $linkBase + $(if ($Target -in @("windows", "windows-arm64")) { ".exe" } else { "" })
        $linked = $null
        if ($link.ExitCode -eq 0) {
            $linked = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($linkImage)) -match $networkCode
        }
        Write-SdkResult "link/$($case.Name)" ($linked -eq $case.Expected) "network code linked=$linked" ($link.Out + $link.Err)
    }

    $cHostExe = Join-Path $build ("native_lib_host" + $(if ($Target -in @("windows", "windows-arm64")) { ".exe" } else { "" }))
    $cHostLinkArgs = if ($Target -in @("windows", "windows-arm64")) {
        @((Join-Path $root "samples/native_lib_host.c"), "-I$build", ($cliLibBase + ".lib"), "-o", $cHostExe)
    } else {
        @((Join-Path $root "samples/native_lib_host.c"), "-I$build", $cliLibPath, "-Wl,-rpath,$build", "-o", $cHostExe)
    }
    $cHostBuild = Invoke-Captured $cHostLinkArgs -Executable $Clang
    $balancedLibrary = '(?m)^\[arc\] alloc=4 dead=4 freed=4 live=0\r?$'
    $nativeHostResults = 'sum=42 mixed=65110 fma=11\.5 acc=12'
    if ($cHostBuild.ExitCode -eq 0) {
        $cHostRun = Invoke-Captured @() -Executable $cHostExe
        Write-SdkResult "native-lib/c-host" (($cHostRun.ExitCode -eq 0) -and ($cHostRun.Out -match "library state finalised") -and ($cHostRun.Out -match $nativeHostResults) -and ($cHostRun.Err -match $balancedLibrary)) "exit=$($cHostRun.ExitCode)" ($cHostRun.Out + $cHostRun.Err)
    } else {
        Write-SdkResult "native-lib/c-host" $false "clang exit=$($cHostBuild.ExitCode)" ($cHostBuild.Out + $cHostBuild.Err)
    }

    $dotnetHostDir = Join-Path $build "native-lib-dotnet"
    New-Item -ItemType Directory -Force -Path $dotnetHostDir | Out-Null
    foreach ($file in @("native_lib_dotnet_host.cs", "native_lib_dotnet_host.csproj")) {
        Copy-Item -LiteralPath (Join-Path $root "samples/$file") -Destination $dotnetHostDir
    }
    $dotnetHostProject = Join-Path $dotnetHostDir "native_lib_dotnet_host.csproj"
    $dotnetHost = Invoke-Captured @("run", "--project", $dotnetHostProject, "--", $cliLibPath)
    Write-SdkResult "native-lib/dotnet-host" (($dotnetHost.ExitCode -eq 0) -and ($dotnetHost.Out -match "library state finalised") -and ($dotnetHost.Out -match $nativeHostResults) -and ($dotnetHost.Err -match $balancedLibrary)) "exit=$($dotnetHost.ExitCode)" ($dotnetHost.Out + $dotnetHost.Err)

    $cliLibRun = Invoke-Captured @($dll, (Join-Path $root "samples/native_lib.cs"), "--library", "--run", "-o", $cliLibBase, "--target", $Target, "--clang", $Clang, "--runtime", $runtime)
    Write-SdkResult "native-lib/cli-reject-run" (($cliLibRun.ExitCode -eq 2) -and ($cliLibRun.Err -match "--run cannot be used with --library")) "exit=$($cliLibRun.ExitCode)" ($cliLibRun.Out + $cliLibRun.Err)

    $dupExport = Invoke-Captured @($dll, (Join-Path $root "samples/negative/export_duplicate.cs"), "--library", "-o", (Join-Path $build "export_dup"), "--target", $Target, "--clang", $Clang, "--runtime", $runtime)
    Write-SdkResult "native-lib/reject-duplicate" (($dupExport.ExitCode -ne 0) -and ($dupExport.Err -match "ARC2020")) "exit=$($dupExport.ExitCode)" ($dupExport.Out + $dupExport.Err)

    $badExport = Invoke-Captured @($dll, (Join-Path $root "samples/negative/export_unsupported.cs"), "--library", "-o", (Join-Path $build "export_bad"), "--target", $Target, "--clang", $Clang, "--runtime", $runtime)
    Write-SdkResult "native-lib/reject-unsupported" (($badExport.ExitCode -ne 0) -and ($badExport.Err -match "ARC2019.*bad_bool") -and ($badExport.Err -match "ARC2019.*reserved prefix")) "exit=$($badExport.ExitCode)" ($badExport.Out + $badExport.Err)

    $sdkLibDir = Join-Path $build "sdk/native-lib"
    New-Item -ItemType Directory -Force -Path $sdkLibDir | Out-Null
    Copy-Item -LiteralPath (Join-Path $root "samples/sdk/native_lib/native_lib.csproj") -Destination $sdkLibDir
    Copy-Item -LiteralPath (Join-Path $root "samples/sdk/native_lib/Library.cs") -Destination $sdkLibDir
    Set-Content -LiteralPath (Join-Path $sdkLibDir "nuget.config") -Value $sdkNuGetConfig -Encoding utf8
    $sdkLibProject = Join-Path $sdkLibDir "native_lib.csproj"
    $sdkLibBuild = Invoke-Captured (@("build", $sdkLibProject) + $sdkProps) -Environment $sdkEnv
    $sdkLibOutput = Join-Path $sdkLibDir "bin/Debug/native_lib$sharedExt"
    $sdkLibExists = (Test-Path -LiteralPath $sdkLibOutput) -and (Test-Path -LiteralPath (Join-Path $sdkLibDir "bin/Debug/native_lib.h"))
    $sdkLibPdbOk = ($Target -notin @("windows", "windows-arm64")) -or (Test-Path -LiteralPath (Join-Path $sdkLibDir "bin/Debug/native_lib.pdb"))
    Write-SdkResult "native-lib/sdk" (($sdkLibBuild.ExitCode -eq 0) -and $sdkLibExists -and $sdkLibPdbOk) "exit=$($sdkLibBuild.ExitCode), output=$(Split-Path -Leaf $sdkLibOutput)" ($sdkLibBuild.Out + $sdkLibBuild.Err)

    # Keep the graph outside the repository and exercise the packed SDK, including paths with spaces.
    $graph = Join-Path $build "source projects"
    foreach ($folder in @("libs/Numbers", "libs/TextTools", "sdk/source_app")) {
        $destination = Join-Path $graph $folder
        New-Item -ItemType Directory -Force -Path $destination | Out-Null
        Get-ChildItem -LiteralPath (Join-Path $root "samples/$folder") -File |
            Where-Object { $_.Extension -in ".cs", ".csproj" } |
            Copy-Item -Destination $destination
    }
    Set-Content -LiteralPath (Join-Path $graph "nuget.config") -Value $sdkNuGetConfig -Encoding utf8
    $numbers = Join-Path $graph "libs/Numbers/Numbers.csproj"
    $scale = Join-Path $graph "libs/Numbers/Scale.cs"
    $textTools = Join-Path $graph "libs/TextTools/TextTools.csproj"
    $sourceApp = Join-Path $graph "sdk/source_app/source_app.csproj"
    $response = Join-Path $graph "sdk/source_app/obj/Debug/source_app.rsp"
    $managed = Invoke-Captured @("build", $textTools) -Environment $sdkEnv
    Write-SdkResult "sdk/library-dotnet" ($managed.ExitCode -eq 0) "exit=$($managed.ExitCode)" ($managed.Out + $managed.Err)

    $native = Invoke-Captured (@("run", "--project", $sourceApp) + $sdkProps) -Environment $sdkEnv
    $nativeArc = ($native.Err -split "`r?`n" | Where-Object { $_ -match '\[arc\] alloc=' }) -join ""
    $nativeOk = $native.ExitCode -eq 0 -and $native.Out.Contains("twice=42") -and
        $nativeArc -ceq "[arc] alloc=3 dead=3 freed=3 live=0"
    Write-SdkResult "sdk/source-app" $nativeOk "exit=$($native.ExitCode) $nativeArc" ($native.Out + $native.Err)

    $projectRun = Invoke-Captured (@("run", "--no-build", "--project", $sourceApp) + $sdkProps) -Environment $sdkEnv

    function Invoke-SourceBuild {
        return Invoke-Captured (@("build", $sourceApp) + $sdkProps) -Environment $sdkEnv
    }

    $expectedInputs = @((Join-Path $graph "sdk/source_app/Program.cs"), "--origin", "Numbers", $scale,
        "--origin", "TextTools", (Join-Path $graph "libs/TextTools/Labels.cs"))
    $initialInputs = @(Get-Content -LiteralPath $response -ErrorAction SilentlyContinue)
    $unchanged = Invoke-SourceBuild
    $stable = $unchanged.ExitCode -eq 0 -and ($unchanged.Out + $unchanged.Err) -notmatch '\[arcsharp\] wrote ' -and
        ($initialInputs -join "|") -ceq ($expectedInputs -join "|")
    Write-SdkResult "sdk/source-order" $stable "application, dependency, library, unchanged build" (($initialInputs -join " ") + $unchanged.Out + $unchanged.Err)

    $firstIr = Join-Path $build "out/source_first"
    $secondIr = Join-Path $build "out/source_second"
    $firstEmit = Invoke-Captured @($dll, "@$response", "--target", $Target, "--emit-llvm", "-o", $firstIr)
    $appXml = [IO.File]::ReadAllText($sourceApp)
    [IO.File]::WriteAllText($sourceApp, $appXml.Replace('</ItemGroup>', '<ProjectReference Include="../../libs/Numbers/Numbers.csproj" /></ItemGroup>'))
    $shared = Invoke-SourceBuild
    $sharedInputs = @(Get-Content -LiteralPath $response -ErrorAction SilentlyContinue)
    Write-SdkResult "sdk/shared-dependency" ($shared.ExitCode -eq 0 -and ($sharedInputs -join "|") -ceq ($expectedInputs -join "|")) "one copy of Numbers" ($shared.Out + $shared.Err)
    $secondEmit = Invoke-Captured @($dll, "@$response", "--target", $Target, "--emit-llvm", "-o", $secondIr)
    $sameIr = $firstEmit.ExitCode -eq 0 -and $secondEmit.ExitCode -eq 0 -and
        (Get-FileHash -LiteralPath "$firstIr.ll").Hash -eq (Get-FileHash -LiteralPath "$secondIr.ll").Hash
    Write-SdkResult "sdk/source-ir" $sameIr "identical LLVM IR with shared dependency" ($firstEmit.Err + $secondEmit.Err)
    Invoke-Sample source_shuffled "alloc=3 dead=3 freed=3 live=0" "twice=42" @("libs/TextTools/Labels", "sdk/source_app/Program") -LibraryDirectory (Join-Path $root "samples/libs/Numbers")
    [IO.File]::WriteAllText($sourceApp, $appXml)

    $numbersXml = [IO.File]::ReadAllText($numbers)
    [IO.File]::WriteAllText($numbers, $numbersXml.Replace('</Project>', '<ItemGroup><Compile Remove="Excluded.cs" /></ItemGroup></Project>'))
    [IO.File]::WriteAllText((Join-Path $graph "libs/Numbers/Excluded.cs"), 'this is not C#')
    $added = Join-Path $graph "libs/Numbers/Added.cs"
    [IO.File]::WriteAllText($added, 'namespace Sample.Numbers; class Added {}')
    $included = Invoke-SourceBuild
    $ordered = @(Get-Content -LiteralPath $response -ErrorAction SilentlyContinue)
    Write-SdkResult "sdk/library-items" ($included.ExitCode -eq 0 -and $ordered[3] -ceq $added -and $ordered[4] -ceq $scale) "evaluated Compile items in ordinal order" ($included.Out + $included.Err)
    Remove-Item -LiteralPath $added
    $removed = Invoke-SourceBuild
    Write-SdkResult "sdk/library-removed" ($removed.ExitCode -eq 0 -and ($removed.Out + $removed.Err) -match '\[arcsharp\] wrote ') "source deletion triggers compilation" ($removed.Out + $removed.Err)

    $originalScale = [IO.File]::ReadAllText($scale)
    [IO.File]::WriteAllText($scale, 'namespace System; public class Bad {}')
    $broken = Invoke-SourceBuild
    $messages = $broken.Out + $broken.Err
    Write-SdkResult "sdk/library-origin" ($broken.ExitCode -ne 0 -and $messages -match 'Scale.cs.*ARC2018.*\[from Numbers\]') "transitive edit names the library" $messages
    [IO.File]::WriteAllText($scale, $originalScale)
    [IO.File]::WriteAllText($numbers, $numbersXml.Replace('true', 'false'))
    $unmarked = Invoke-SourceBuild
    Write-SdkResult "sdk/library-opt-in" ($unmarked.ExitCode -ne 0 -and ($unmarked.Out + $unmarked.Err) -match 'Numbers.csproj.*ArcSharpLibrary') "unmarked dependency rejected" ($unmarked.Out + $unmarked.Err)
    [IO.File]::WriteAllText($numbers, $numbersXml.Replace('</Project>', '<ItemGroup><ProjectReference Include="../TextTools/TextTools.csproj" /></ItemGroup></Project>'))
    $circular = Invoke-Captured (@("build", $sourceApp, "--no-restore") + $sdkProps) -Environment $sdkEnv
    Write-SdkResult "sdk/library-cycle" ($circular.ExitCode -ne 0 -and ($circular.Out + $circular.Err) -match "Circular ArcSharp project reference") "circular dependency rejected" ($circular.Out + $circular.Err)

    # Source packages: pack Numbers, TextTools (with PrivateAssets="analyzers;build") and ArcSharp.Analyzers.
    $pkgRoot = Join-Path $build "source packages"
    New-Item -ItemType Directory -Force -Path $pkgRoot | Out-Null
    Set-Content -LiteralPath (Join-Path $pkgRoot "nuget.config") -Value $sdkNuGetConfig -Encoding utf8
    $analyserPack = Invoke-Captured @("pack", (Join-Path $root "analyzers/ArcSharp.Analyzers/ArcSharp.Analyzers.csproj"), "-c", "Release", "-o", $SdkFeed, "-v", "q")

    $pkgNumbersDir = Join-Path $pkgRoot "Numbers"
    New-Item -ItemType Directory -Force -Path $pkgNumbersDir | Out-Null
    Copy-Item -LiteralPath (Join-Path $root "samples/libs/Numbers/Scale.cs") -Destination $pkgNumbersDir
    Copy-Item -LiteralPath (Join-Path $root "samples/libs/Numbers/Numbers.csproj") -Destination $pkgNumbersDir
    $numPack = Invoke-Captured @("pack", (Join-Path $pkgNumbersDir "Numbers.csproj"), "-c", "Release", "-o", $SdkFeed, "-v", "q") -Environment $sdkEnv

    $pkgTextDir = Join-Path $pkgRoot "TextTools"
    New-Item -ItemType Directory -Force -Path $pkgTextDir | Out-Null
    Copy-Item -LiteralPath (Join-Path $root "samples/libs/TextTools/Labels.cs") -Destination $pkgTextDir
    Copy-Item -LiteralPath (Join-Path $root "samples/libs/TextTools/TextTools.csproj") -Destination $pkgTextDir
    $txtPack = Invoke-Captured @("pack", (Join-Path $pkgTextDir "TextTools.csproj"), "-p:UseSourcePackages=true", "-c", "Release", "-o", $SdkFeed, "-v", "q") -Environment $sdkEnv
    $packsOk = $analyserPack.ExitCode -eq 0 -and $numPack.ExitCode -eq 0 -and $txtPack.ExitCode -eq 0
    Write-SdkResult "sdk/package-pack" $packsOk "Numbers, TextTools and analyser packed" ($analyserPack.Err + $numPack.Err + $txtPack.Err)

    $pkgAppDir = Join-Path $pkgRoot "app"
    New-Item -ItemType Directory -Force -Path $pkgAppDir | Out-Null
    Copy-Item -LiteralPath (Join-Path $root "samples/sdk/pkg_app/Program.cs") -Destination $pkgAppDir
    $pkgApp = Join-Path $pkgAppDir "pkg_app.csproj"
    Copy-Item -LiteralPath (Join-Path $root "samples/sdk/pkg_app/pkg_app.csproj") -Destination $pkgAppDir
    $pkgRun = Invoke-Captured (@("run", "--project", $pkgApp) + $sdkProps) -Environment $sdkEnv
    $pkgArc = ($pkgRun.Err -split "`r?`n" | Where-Object { $_ -match '\[arc\] alloc=' }) -join ""
    # Both packages must restore the version-matched skills without adding compiler inputs.
    foreach ($packageProject in @($sdkProject, (Join-Path $root "analyzers/ArcSharp.Analyzers/ArcSharp.Analyzers.csproj"))) {
        [xml] $projectXml = Get-Content -LiteralPath $packageProject -Raw
        $packageId = [string]$projectXml.Project.PropertyGroup.PackageId
        $version = [string]$projectXml.Project.PropertyGroup.Version
        if (!$version) { $version = [string]$projectXml.Project.PropertyGroup.VersionPrefix }
        $packageDirectory = Join-Path $sdkEnv.NUGET_PACKAGES "$($packageId.ToLowerInvariant())/$version"
        $skillsOk = $true
        foreach ($skill in @("arcsharp-build", "arcsharp-memory")) {
            $source = Join-Path $root "skills/$skill/SKILL.md"
            $installed = Join-Path $packageDirectory "skills/$skill/SKILL.md"
            if (!(Test-Path -LiteralPath $installed -PathType Leaf) -or
                (Get-FileHash -LiteralPath $installed).Hash -cne (Get-FileHash -LiteralPath $source).Hash) {
                $skillsOk = $false
            }
        }
        Write-SdkResult "skills/$packageId" $skillsOk "restored skill files match repository" $packageDirectory
    }
    $pkgRunOk = $pkgRun.ExitCode -eq 0 -and $pkgRun.Out.Contains("twice=42") -and $pkgArc -ceq "[arc] alloc=3 dead=3 freed=3 live=0"
    Write-SdkResult "sdk/package-app" $pkgRunOk "exit=$($pkgRun.ExitCode) $pkgArc" ($pkgRun.Out + $pkgRun.Err)

    $packageRun = Invoke-Captured (@("run", "--no-build", "--project", $pkgApp) + $sdkProps) -Environment $sdkEnv
    $same = $nativeOk -and $pkgRunOk -and $projectRun.ExitCode -eq 0 -and $packageRun.ExitCode -eq 0 -and
        $projectRun.Out.Trim() -ceq "twice=42" -and $projectRun.Out -ceq $packageRun.Out -and $nativeArc -ceq $pkgArc
    Write-SdkResult "sdk/library-parity" $same "identical stdout and ARC counts" ($projectRun.Out + $projectRun.Err + $packageRun.Out + $packageRun.Err)
    Invoke-Sample package_response "alloc=3 dead=3 freed=3 live=0" "twice=42" @() -InputResponse (Join-Path $pkgAppDir "obj/Debug/pkg_app.rsp")

    $pkgRsp = @(Get-Content -LiteralPath (Join-Path $pkgAppDir "obj/Debug/pkg_app.rsp") -ErrorAction SilentlyContinue)
    $pkgOrderOk = $pkgRsp.Count -eq 7 -and
        $pkgRsp[0] -ceq (Join-Path $pkgAppDir "Program.cs") -and
        $pkgRsp[1] -ceq "--origin" -and $pkgRsp[2] -ceq "Sample.Numbers/1.0.0" -and $pkgRsp[3].EndsWith("Scale.cs") -and
        $pkgRsp[4] -ceq "--origin" -and $pkgRsp[5] -ceq "Sample.TextTools/1.0.0" -and $pkgRsp[6].EndsWith("Labels.cs")
    Write-SdkResult "sdk/package-order" $pkgOrderOk "application, transitive package, direct package, analyser excluded" ($pkgRsp -join "`n")

    $lockFile = Join-Path $pkgAppDir "packages.lock.json"
    $lockedRestore = Invoke-Captured @("restore", $pkgApp, "--locked-mode") -Environment $sdkEnv
    Write-SdkResult "sdk/package-locked-restore" ((Test-Path -LiteralPath $lockFile) -and $lockedRestore.ExitCode -eq 0) "packages.lock.json verified in locked mode" ($lockedRestore.Out + $lockedRestore.Err)

    # Format sorts before Numbers but depends on it through a package with no source.
    $metaDir = Join-Path $pkgRoot "Bundle"
    New-Item -ItemType Directory -Force -Path $metaDir | Out-Null
    $metaProject = Join-Path $metaDir "Bundle.csproj"
    Set-Content -LiteralPath $metaProject -Encoding utf8 -Value @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <PackageId>Sample.Bundle</PackageId>
    <Version>1.0.0</Version>
    <IncludeBuildOutput>false</IncludeBuildOutput>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Sample.Numbers" Version="1.0.0" PrivateAssets="analyzers;build" />
  </ItemGroup>
</Project>
"@
    $bundle = Invoke-Captured @("pack", $metaProject, "-o", $SdkFeed) -Environment $sdkEnv
    $formatProject = Join-Path $pkgTextDir "TextTools.csproj"
    $formatXml = [IO.File]::ReadAllText($formatProject).Replace("Sample.TextTools", "Sample.Format").Replace("Sample.Numbers", "Sample.Bundle")
    [IO.File]::WriteAllText($formatProject, $formatXml)
    $format = Invoke-Captured @("pack", $formatProject, "-p:UseSourcePackages=true", "-o", $SdkFeed) -Environment $sdkEnv
    [IO.File]::WriteAllText($pkgApp, [IO.File]::ReadAllText($pkgApp).Replace("Sample.TextTools", "Sample.Format"))
    $stale = Invoke-Captured @("restore", $pkgApp, "--locked-mode") -Environment $sdkEnv
    Write-SdkResult "sdk/package-stale-lock" ($stale.ExitCode -ne 0 -and ($stale.Out + $stale.Err) -match "NU1004") "changed dependency rejected" ($stale.Out + $stale.Err)
    $viaBundle = Invoke-Captured (@("build", $pkgApp) + $sdkProps) -Environment $sdkEnv
    $bundleRsp = @(Get-Content -LiteralPath (Join-Path $pkgAppDir "obj/Debug/pkg_app.rsp") -ErrorAction SilentlyContinue)
    $bundleOk = $bundle.ExitCode -eq 0 -and $format.ExitCode -eq 0 -and $viaBundle.ExitCode -eq 0 -and
        $bundleRsp.Count -eq 7 -and $bundleRsp[2] -ceq "Sample.Numbers/1.0.0" -and $bundleRsp[5] -ceq "Sample.Format/1.0.0"
    Write-SdkResult "sdk/package-metapackage" $bundleOk "Numbers before Format, Bundle excluded" ($bundle.Out + $format.Out + $viaBundle.Out + ($bundleRsp -join " "))

    # Pack invalid source without asking the managed compiler to accept it first.
    $probeDir = Join-Path $pkgRoot "diagnostics"
    New-Item -ItemType Directory -Force -Path $probeDir | Out-Null
    $probeProject = Join-Path $probeDir "probe.csproj"
    Set-Content -LiteralPath (Join-Path $probeDir "Program.cs") -Value "class Program { static void Main() {} }"
    function Test-PackageDiagnostic {
        param([string] $Name, [string] $Source, [string] $Code, [string] $Extra = "")
        $id = "Sample.$Name"
        [IO.File]::WriteAllText((Join-Path $pkgNumbersDir "Scale.cs"), $Source)
        $packed = Invoke-Captured @("pack", (Join-Path $pkgNumbersDir "Numbers.csproj"), "--no-build", "-c", "Release", "-p:PackageId=$id", "-o", $SdkFeed) -Environment $sdkEnv
        $references = "<PackageReference Include='$id' Version='1.0.0' />" + $Extra
        [IO.File]::WriteAllText($probeProject, "<Project Sdk='ArcSharp.Sdk/0.5.1'><ItemGroup>$references</ItemGroup></Project>")
        $result = Invoke-Captured (@("build", $probeProject, "-p:TreatWarningsAsErrors=true") + $sdkProps) -Environment $sdkEnv
        $output = $result.Out + $result.Err
        $ok = $packed.ExitCode -eq 0 -and $result.ExitCode -ne 0 -and
            $output -match ("Scale\.cs.*" + $Code + ".*" + [regex]::Escape("$id/1.0.0"))
        if ($Extra) { $ok = $ok -and $output.Contains("Sample.Numbers/1.0.0") }
        Write-SdkResult "sdk/package-$Name" $ok "$Code from $id" ($packed.Out + $packed.Err + $output)
    }
    Test-PackageDiagnostic Unsupported 'class Bad { void Run() { System.Action a = delegate { }; } }' ARC3001
    Test-PackageDiagnostic MissingApi 'class Bad { System.Net.WebSockets.ClientWebSocket client; }' CS0234
    Test-PackageDiagnostic Reserved 'namespace System; class Bad {}' ARC2018
    Test-PackageDiagnostic Duplicate 'namespace Sample.Numbers; public static class Scale {}' CS0101 "<PackageReference Include='Sample.Numbers' Version='1.0.0' />"
    Test-PackageDiagnostic Cycle 'public class Node { public Node Next; }' ARC3100
    $quiet = Invoke-Captured @($dll, "--check", ("@" + (Join-Path $probeDir "obj/Debug/probe.rsp")), "-Werror", "--nowarn", "ARC3100")
    Write-SdkResult "sdk/package-nowarn" ($quiet.ExitCode -eq 0 -and $quiet.Err -notmatch "ARC3100") "package cycle suppressed" $quiet.Err

    # Untagged C# compile content package must be rejected.
    $untaggedDir = Join-Path $pkgRoot "Untagged"
    New-Item -ItemType Directory -Force -Path $untaggedDir | Out-Null
    Set-Content -LiteralPath (Join-Path $untaggedDir "Helper.cs") -Encoding utf8 -Value "namespace Sample.Untagged; public static class Helper {}"
    Set-Content -LiteralPath (Join-Path $untaggedDir "Untagged.csproj") -Encoding utf8 -Value @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <PackageId>Sample.Untagged</PackageId>
    <Version>1.0.0</Version>
    <IncludeBuildOutput>false</IncludeBuildOutput>
    <NoWarn>$(NoWarn);NU5128</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <Content Include="Helper.cs" Pack="true" PackagePath="contentFiles/cs/any/Helper.cs" BuildAction="Compile" />
  </ItemGroup>
</Project>
'@
    $null = Invoke-Captured @("pack", (Join-Path $untaggedDir "Untagged.csproj"), "-c", "Release", "-o", $SdkFeed, "-v", "q") -Environment $sdkEnv
    $untaggedAppDir = Join-Path $pkgRoot "untagged_app"
    New-Item -ItemType Directory -Force -Path $untaggedAppDir | Out-Null
    Set-Content -LiteralPath (Join-Path $untaggedAppDir "Program.cs") -Encoding utf8 -Value "class Program { static void Main() {} }"
    $untaggedApp = Join-Path $untaggedAppDir "untagged_app.csproj"
    Set-Content -LiteralPath $untaggedApp -Encoding utf8 -Value @'
<Project Sdk="ArcSharp.Sdk/0.5.1">
  <ItemGroup>
    <PackageReference Include="Sample.Untagged" Version="1.0.0" />
  </ItemGroup>
</Project>
'@
    $untaggedBuild = Invoke-Captured (@("build", $untaggedApp) + $sdkProps) -Environment $sdkEnv
    Write-SdkResult "sdk/package-untagged" ($untaggedBuild.ExitCode -ne 0 -and ($untaggedBuild.Out + $untaggedBuild.Err) -match "arcsharp-source") "untagged source package rejected" ($untaggedBuild.Out + $untaggedBuild.Err)

    # Assembly-only program library package must be rejected.
    $binaryDir = Join-Path $pkgRoot "BinaryLib"
    New-Item -ItemType Directory -Force -Path $binaryDir | Out-Null
    Set-Content -LiteralPath (Join-Path $binaryDir "Lib.cs") -Encoding utf8 -Value "namespace Sample.Binary; public static class Lib { public static int Value() => 1; }"
    Set-Content -LiteralPath (Join-Path $binaryDir "BinaryLib.csproj") -Encoding utf8 -Value @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <PackageId>Sample.BinaryLib</PackageId>
    <Version>1.0.0</Version>
  </PropertyGroup>
</Project>
'@
    $null = Invoke-Captured @("pack", (Join-Path $binaryDir "BinaryLib.csproj"), "-c", "Release", "-o", $SdkFeed, "-v", "q") -Environment $sdkEnv
    $binaryAppDir = Join-Path $pkgRoot "binary_app"
    New-Item -ItemType Directory -Force -Path $binaryAppDir | Out-Null
    Set-Content -LiteralPath (Join-Path $binaryAppDir "Program.cs") -Encoding utf8 -Value "class Program { static void Main() {} }"
    $binaryApp = Join-Path $binaryAppDir "binary_app.csproj"
    Set-Content -LiteralPath $binaryApp -Encoding utf8 -Value @'
<Project Sdk="ArcSharp.Sdk/0.5.1">
  <ItemGroup>
    <PackageReference Include="Sample.BinaryLib" Version="1.0.0" />
  </ItemGroup>
</Project>
'@
    $unrestored = Invoke-Captured (@("build", $binaryApp, "--no-restore") + $sdkProps) -Environment $sdkEnv
    Write-SdkResult "sdk/package-missing-assets" ($unrestored.ExitCode -ne 0 -and ($unrestored.Out + $unrestored.Err) -match "dotnet restore") "package validation requires restore" ($unrestored.Out + $unrestored.Err)
    $binaryBuild = Invoke-Captured (@("build", $binaryApp) + $sdkProps) -Environment $sdkEnv
    Write-SdkResult "sdk/package-assembly-only" ($binaryBuild.ExitCode -ne 0 -and ($binaryBuild.Out + $binaryBuild.Err) -match "Sample\.BinaryLib/1\.0\.0.*compiled assembly assets") "assembly-only package rejected" ($binaryBuild.Out + $binaryBuild.Err)

    $processBase = Join-Path $build "out/process_console"
    $processExe = $processBase + $(if ($Target -in @("windows", "windows-arm64")) { ".exe" } else { "" })
    $processBuild = Invoke-Captured @($dll, (Join-Path $root "samples/process_console.cs"), "-o", $processBase,
        "--target", $Target, "--clang", $Clang, "--runtime", $runtime, "--verify", "-O$OptLevel")
    if ($processBuild.ExitCode -eq 0) {
        $unicode = [string][char]0xe9 + [char]::ConvertFromUtf32(0x1f642)
        $inputBytes = [Text.Encoding]::UTF8.GetBytes(('x' * 301) + [char]0xe9 + "`r`n`rlast")
        $processRun = Invoke-Captured -Executable $processExe -Arguments @('two words', 'a"b', '', 'ends in \', $unicode) `
            -StandardInput $inputBytes -Environment @{
                ARC_CHECK = "1"
                ARCSHARP_PROCESS_PRESENT = "value $unicode"
                ARCSHARP_PROCESS_MISSING = $null
            }
        $processArc = '[arc] alloc=26 dead=26 freed=26 live=0'
        $ok = ($processRun.ExitCode -eq 23) -and ($processRun.Out -match '^process ok\r?\n$') `
            -and ($processRun.Err -match ('^process diagnostic\r?\n\r?\n' + [regex]::Escape($processArc) + '\r?\n$'))
        Write-SdkResult "process-console" $ok "exit=$($processRun.ExitCode), $processArc" ($processRun.Out + $processRun.Err)
    } else {
        Write-SdkResult "process-console" $false "compiler exit=$($processBuild.ExitCode)" ($processBuild.Out + $processBuild.Err)
    }

    $script:parallelEnabled = $true
    Invoke-Sample process_async_args "alloc=7 dead=7 freed=7 live=0" "async arguments=0" @("process_async_args")
    Invoke-Sample files_and_text "alloc=341 dead=341 freed=341 live=0" "lines=12 sum=66 replaced=3 strict=True parse=True cmp=True ex=True" @("files_and_text")
    Invoke-Sample time_and_json "alloc=382 dead=382 freed=382 live=0" "time_and_json PASS sum=1249975000" @("time_and_json")
    foreach ($parallelCase in @(
        @{ Name = "m17_publication"; Expected = "m17_publication PASS len=33"; ExpectShared = $true },
        @{ Name = "m17_safe_acquisition"; Expected = "m17_safe_acquisition PASS observed=second:second"; ExpectShared = $true },
        @{ Name = "m17_worker_pool"; Expected = "m17_worker_pool PASS sum=500500"; ExpectShared = $true },
        @{ Name = "m17_parallel_verify"; Expected = "m17_parallel_verify PASS reads="; ExpectShared = $true },
        @{ Name = "m17_confined_nonatomic"; Expected = "m17_confined_nonatomic PASS total=250000"; ExpectShared = $false },
        @{ Name = "m18_timers"; Expected = "m18 timers PASS"; ExpectShared = $false },
        @{ Name = "m18_timer_workers"; Expected = "m18 busy workers PASS"; ExpectShared = $true },
        @{ Name = "m18_cancellation"; Expected = "m18 cancellation PASS"; ExpectShared = $false },
        @{ Name = "m18_task_composition"; Expected = "m18 composition PASS"; ExpectShared = $true },
        @{ Name = "m18_cancellation_race"; Expected = "m18 cancellation race PASS"; ExpectShared = $true }
    )) {
        $pBase = Join-Path $build ("out/" + $parallelCase.Name)
        $pExe = $pBase + $(if ($Target -in @("windows", "windows-arm64")) { ".exe" } else { "" })
        $pBuild = Invoke-Captured @($dll, (Join-Path $root ("samples/" + $parallelCase.Name + ".cs")), "-o", $pBase,
            "--target", $Target, "--clang", $Clang, "--runtime", $runtime, "--verify", "-O$OptLevel")
        if ($pBuild.ExitCode -eq 0) {
            $pRun = Invoke-Captured -Executable $pExe -Arguments @() -Environment @{ ARC_CHECK = "1"; ARC_SHARED_STATS = "1" }
            $sharedOk = if ($parallelCase.ExpectShared) {
                $pRun.Err -match '\[arc-shared\] retain=[1-9]\d* release=[1-9]\d*'
            } else {
                $pRun.Err -match '\[arc-shared\] retain=0 release=0'
            }
            $pOk = ($pRun.ExitCode -eq 0) `
                -and ($pRun.Out -like ("*" + $parallelCase.Expected + "*")) `
                -and ($pRun.Err -match '\[arc\] alloc=(\d+) dead=\1 freed=\1 live=0') `
                -and $sharedOk
            Write-SdkResult $parallelCase.Name $pOk "exit=$($pRun.ExitCode), balanced live=0, shared=$($parallelCase.ExpectShared)" ($pRun.Out + $pRun.Err)
        } else {
            Write-SdkResult $parallelCase.Name $false "compiler exit=$($pBuild.ExitCode)" ($pBuild.Out + $pBuild.Err)
        }
    }

    $cliBase = Join-Path $build "out/m16_cli_report"
    $cliExe = $cliBase + $(if ($Target -in @("windows", "windows-arm64")) { ".exe" } else { "" })
    $cliBuild = Invoke-Captured @($dll, (Join-Path $root "samples/m16_cli_report.cs"), "-o", $cliBase,
        "--target", $Target, "--clang", $Clang, "--runtime", $runtime, "--verify", "-O$OptLevel")
    if ($cliBuild.ExitCode -eq 0) {
        $goodJsonPath = Join-Path $build "m16_good.json"
        $badJsonPath = Join-Path $build "m16_bad.json"
        $entries = New-Object System.Collections.Generic.List[string]
        for ($i = 1; $i -le 30; $i++) {
            $cat = if (($i % 2) -eq 0) { "caf$([char]0xe9)" } else { "books" }
            $entries.Add("{`"category`":`"$cat`",`"amount`":$i}")
        }
        $goodPayload = "[" + ($entries -join ",") + "]"
        [IO.File]::WriteAllText($goodJsonPath, $goodPayload, (New-Object Text.UTF8Encoding($false)))
        $badPayload = "[{`"category`":`"books`",`"amount`":1},{`"category`":`"broken`",`"amount`":}]"
        [IO.File]::WriteAllText($badJsonPath, $badPayload, (New-Object Text.UTF8Encoding($false)))

        $goodRun = Invoke-Captured -Executable $cliExe -Arguments @($goodJsonPath) -Environment @{ ARC_CHECK = "1" }
        $goodClean = $false
        if (Test-Path $goodJsonPath) { Remove-Item $goodJsonPath -Force; $goodClean = -not (Test-Path $goodJsonPath) }
        $goodOk = ($goodRun.ExitCode -eq 0) `
            -and ($goodRun.Out -match '"records":30,"cafe":240,"books":225,"generatedAt":"') `
            -and ($goodRun.Err -match 'processed records=30') `
            -and ($goodRun.Err -match '\[arc\] alloc=\d+ dead=\d+ freed=\d+ live=0') `
            -and $goodClean
        Write-SdkResult "m16-cli-success" $goodOk "exit=$($goodRun.ExitCode), live=0, handle closed" ($goodRun.Out + $goodRun.Err)

        $badRun = Invoke-Captured -Executable $cliExe -Arguments @($badJsonPath) -Environment @{ ARC_CHECK = "1" }
        $badClean = $false
        if (Test-Path $badJsonPath) { Remove-Item $badJsonPath -Force; $badClean = -not (Test-Path $badJsonPath) }
        $badOk = ($badRun.ExitCode -eq 2) `
            -and ($badRun.Out -eq "") `
            -and ($badRun.Err -match 'error: ') `
            -and ($badRun.Err -match '\[arc\] alloc=\d+ dead=\d+ freed=\d+ live=0') `
            -and $badClean
        Write-SdkResult "m16-cli-failure" $badOk "exit=$($badRun.ExitCode), live=0, handle closed" ($badRun.Out + $badRun.Err)
    } else {
        Write-SdkResult "m16-cli-success" $false "compiler exit=$($cliBuild.ExitCode)" ($cliBuild.Out + $cliBuild.Err)
        Write-SdkResult "m16-cli-failure" $false "compiler exit=$($cliBuild.ExitCode)" ($cliBuild.Out + $cliBuild.Err)
    }
    Invoke-Sample generics "alloc=72 dead=72 freed=72 live=0" "generics PASS" @("generics", "generics_lib")
    Invoke-Sample generic_structs "alloc=28 dead=28 freed=28 live=0" "layout=20,30,99,40" @("generic_structs")
    Invoke-Sample inherit       "alloc=5 dead=5 freed=5 live=0" "sum=42"                     @("inherit")
    Invoke-Sample interface     "alloc=8 dead=8 freed=8 live=0" "circle=75"                  @("interface")
    Invoke-Sample refarray      "alloc=7 dead=7 freed=7 live=0" "refarray sum=5"             @("refarray")
    Invoke-Sample statics       "alloc=3 dead=3 freed=3 live=0" "count=3"                    @("statics") -ExpectedExitCode 3
    Invoke-Sample fib           "alloc=22 dead=22 freed=22 live=0" "fib(10)=55"                 @("fib")
    Invoke-Sample floats        "alloc=7 dead=7 freed=7 live=0" "area=19.6349"               @("floats")
    Invoke-Sample weak_null     "alloc=4 dead=4 freed=4 live=0" "PASS"                       @("weak_null")
    Invoke-Sample cycle_weak    "alloc=4 dead=4 freed=4 live=0" "done (weak cycle)"          @("cycle_weak")
    Invoke-Sample cycle_weakref "alloc=4 dead=4 freed=4 live=0" "done (WeakReference cycle)" @("cycle_weakref")
    Invoke-Sample weakref_get   "alloc=4 dead=4 freed=4 live=0" "PASS under ARC"             @("weakref_get")
    Invoke-Sample cycle_strong  "alloc=3 dead=1 freed=1 live=2" "done (strong cycle)"        @("cycle_strong")   # intentional leak without weak
    Invoke-Sample lambdas       "alloc=14 dead=14 freed=14 live=0" "lambdas PASS"           @("lambdas")
    Invoke-Sample nested_closures "alloc=43 dead=43 freed=43 live=0" "nested closures ok" @("nested_closures")
    Invoke-Sample event_cycle "alloc=4 dead=1 freed=1 live=3" "event capture cycle" @("event_cycle")
    Invoke-Sample lambda_cycle  "alloc=4 dead=1 freed=1 live=3" "lambda capture cycle"     @("lambda_cycle")
    Invoke-Sample cycle_struct  "alloc=3 dead=1 freed=1 live=2" "done (struct cycle)"        @("cycle_struct")   # strong cycle through an inline struct field
    Invoke-Sample multifile     "alloc=4 dead=4 freed=4 live=0" "twice=42"                   @("mf_main", "mf_lib")   # two source files compiled together
    Invoke-Sample multifile_response "alloc=4 dead=4 freed=4 live=0" "twice=42" @("mf_main", "mf_lib") -ResponseFile
    Invoke-Sample numerics      "alloc=4 dead=4 freed=4 live=0" "18446744073709551615"                        @("numerics")             # byte/sbyte/short/ushort/uint/ulong
    Invoke-Sample byref         "alloc=0 dead=0 freed=0 live=0" "3"                          @("byref")                # ref/out/in parameters
    Invoke-Sample properties    "alloc=2 dead=2 freed=2 live=0" "Alice"                      @("properties")           # auto-properties
    Invoke-Sample isas          "alloc=5 dead=5 freed=5 live=0" "as Cat: null"               @("isas")                 # is/as runtime type checks
    Invoke-Sample covariance      "alloc=3 dead=3 freed=3 live=0" "stored Dog"                 @("covariance")           # array covariance runtime check
    Invoke-Sample longconcat      "alloc=7 dead=7 freed=7 live=0" "concat=20000000000 uint=3000000000" @("longconcat") # long and uint to string; C long is 32-bit on Windows
    Invoke-Sample using_stmt     "alloc=25 dead=25 freed=25 live=0" "disposals=3"                @("using_stmt")           # using/IDisposable: declaration, expression, virtual, interface, null, return
    Invoke-Sample structs        "alloc=66 dead=66 freed=66 live=0" "card=card copy tags=1,2"    @("structs")              # struct codegen: value semantics, reference fields, ref/out, nesting
    Invoke-Sample boolprint      "alloc=9 dead=9 freed=9 live=0" "cmp=False/True direct=False" @("boolprint")       # false comparison printed with WriteLine, and bool concatenation
    Invoke-Sample unicode        "alloc=9 dead=9 freed=9 live=0" "letter=A match=True units=2" @("unicode")         # \u and \U escapes
    Invoke-Sample string_library "alloc=104 dead=104 freed=104 live=0" "string library PASS" @("string_library")
    Invoke-Sample string_builder_growth "alloc=35 dead=35 freed=35 live=0" "StringBuilder growth PASS" @("string_builder_growth")
    Invoke-Sample literal_constants "alloc=5 dead=5 freed=5 live=0" "literal constants PASS" @("literal_constants")
    Invoke-Sample overloads      "alloc=19 dead=19 freed=19 live=0" "int=7 str=ok 4 4"           @("overloads")        # same-arity overloads, static and instance
    Invoke-Sample charprint      "alloc=5 dead=5 freed=5 live=0" "concat=B direct=A"          @("charprint")        # char prints as a character
    Invoke-Sample staticprop     "alloc=3 dead=3 freed=3 live=0" "count=4"                    @("staticprop")       # static auto-property
    Invoke-Sample leaks          "alloc=7 dead=1 freed=1 live=6" "leaks reported"             @("leaks")            # static root plus unreachable cycles; ARC_LEAKS report checked below
    Invoke-Sample leaks_deep     "alloc=20001 dead=1 freed=1 live=20000" "deep leaks built"   @("leaks_deep")       # a 10000-link static chain and a 10000-link cycle; ARC_LEAKS report checked below
    Invoke-Sample owners         "alloc=33 dead=33 freed=33 live=0" "owners=4,7,5,6,5,2"         @("owners")           # interior refs stay valid when the callee drops the owner
    Invoke-Sample destruction_points "alloc=3 dead=3 freed=3 live=0" "destruction points PASS" @("destruction_points")
    Invoke-Sample m2_dispatch_logic "alloc=6 dead=6 freed=6 live=0" "dispatch and logic PASS" @("m2_dispatch_logic")
    Invoke-Sample loop_scratch "alloc=13 dead=13 freed=13 live=0" "loop scratch PASS sum=5125000" @("loop_scratch")
    Invoke-Sample m2_initialisers "alloc=7 dead=7 freed=7 live=0" "initialisers PASS" @("m2_initialisers")
    Invoke-Sample m2_properties_narrowing "alloc=5 dead=5 freed=5 live=0" "properties and narrowing PASS" @("m2_properties_narrowing")
    Invoke-Sample lifetime_reads_and_moves "alloc=10 dead=10 freed=10 live=0" "lifetime reads and moves PASS" @("lifetime_reads_and_moves")
    Invoke-Sample lifetime_confined "alloc=6 dead=6 freed=6 live=0" "confined lifetimes PASS" @("lifetime_confined")
    Invoke-Sample finaliser_order "alloc=40 dead=40 freed=40 live=0" "finaliser order PASS" @("finaliser_order")             # derived, then base, then children
    Invoke-Sample finaliser_release_point "alloc=17 dead=17 freed=17 live=0" "finaliser release points PASS" @("finaliser_release_point") # at the last release, not at scope exit
    Invoke-Sample finaliser_suppress "alloc=8 dead=8 freed=8 live=0" "suppress finalizer PASS finalised=1" @("finaliser_suppress") # GC.SuppressFinalize, and the Collect no-ops
    Invoke-Sample finaliser_graph "alloc=55 dead=55 freed=55 live=0" "finaliser graph PASS" @("finaliser_graph")           # weak refs, nested release, arrays, generics
    Invoke-Sample finaliser_deep "alloc=100006 dead=100006 freed=100006 live=0" "deep graph finalised 100000" @("finaliser_deep") # 100000 links: no recursion
    Invoke-Sample finaliser_cycle "alloc=5 dead=3 freed=3 live=2" "cycle finalised 0" @("finaliser_cycle")                # a strong cycle never finalises
    Invoke-Sample exceptions_basic "alloc=16 dead=16 freed=16 live=0" "outer caught inner" @("exceptions_basic")          # try, catch, finally, throw
    Invoke-Sample exceptions_unwind "alloc=97 dead=97 freed=97 live=0" "exceptions unwind PASS" @("exceptions_unwind")    # cleanup on every unwind path
    Invoke-Sample exceptions_abandoned_return "alloc=13 dead=13 freed=13 live=0" "abandoned returns PASS" @("exceptions_abandoned_return")
    Invoke-Sample exceptions_runtime "alloc=60 dead=60 freed=60 live=0" "exceptions runtime PASS" @("exceptions_runtime") # runtime checks raise catchable exceptions
    Invoke-Sample arrays_wide_index "alloc=39 dead=39 freed=39 live=0" "arrays wide index PASS" @("arrays_wide_index") # long, uint and ulong array lengths and indices
    Invoke-Sample array_foreach "alloc=5 dead=5 freed=5 live=0" "array foreach PASS" @("array_foreach")
    Invoke-Sample enumerable_foreach "alloc=11 dead=11 freed=11 live=0" "enumerable foreach PASS" @("enumerable_foreach")
    Invoke-Sample iterators "alloc=120 dead=120 freed=120 live=0" "iterators done" @("iterators")                          # yield return and yield break in methods and getters, finally on dispose
    Invoke-Sample iterators_regions "alloc=99 dead=99 freed=99 live=0" "regions done" @("iterators_regions")              # struct, array and string locals; nested try regions; recursion
    Invoke-Sample variance "alloc=5 dead=5 freed=5 live=0" "variance PASS" @("variance")
    Invoke-Sample nullable_values "alloc=4 dead=4 freed=4 live=0" "nullable values PASS" @("nullable_values")
    Invoke-Sample operator_updates "alloc=9 dead=9 freed=9 live=0" "operator updates PASS" @("operator_updates")
    Invoke-Sample conditional_values "alloc=10 dead=10 freed=10 live=0" "conditional values PASS" @("conditional_values")
    Invoke-Sample patterns "alloc=6 dead=6 freed=6 live=0" "patterns PASS" @("patterns")
    Invoke-Sample events "alloc=9 dead=9 freed=9 live=0" "events PASS" @("events")
    Invoke-Sample delegates_basic "alloc=17 dead=17 freed=17 live=0" "delegates basic PASS" @("delegates_basic")           # method groups and explicit creation, static and instance
    Invoke-Sample delegates_multicast "alloc=127 dead=127 freed=127 live=0" "delegates multicast PASS" @("delegates_multicast") # combine, remove, equality, last result, null invoke
    Invoke-Sample delegates_targets "alloc=72 dead=72 freed=72 live=0" "delegates targets PASS" @("delegates_targets") # virtual, interface, ref, out, struct, generic, Func and Action
    Invoke-Sample delegates_lifetime "alloc=94 dead=94 freed=94 live=0" "after=finalised kept;" @("delegates_lifetime") # the delegate owns its target; handler exceptions; fields; arrays
Invoke-Sample delegates_lambdas "alloc=70 dead=70 freed=70 live=0" "delegates lambdas PASS" @("delegates_lambdas") # lambdas with captures, mixed with method groups in multicast lists
    Invoke-Sample struct_interfaces "alloc=9 dead=9 freed=9 live=0" "struct interfaces PASS" @("struct_interfaces")
    Invoke-Sample struct_storage "alloc=5 dead=5 freed=5 live=0" "struct storage PASS" @("struct_storage")
    Invoke-Sample struct_calls "alloc=6 dead=6 freed=6 live=0" "struct calls PASS" @("struct_calls")
    Invoke-Sample base_interfaces "alloc=2 dead=2 freed=2 live=0" "base interfaces PASS" @("base_interfaces")
    Invoke-Sample enums "alloc=2 dead=2 freed=2 live=0" "enums PASS" @("enums")
    Invoke-Sample static_constructor "alloc=11 dead=11 freed=11 live=0" "static constructor PASS" @("static_constructor")
    Invoke-Sample accessors "alloc=4 dead=4 freed=4 live=0" "accessors PASS" @("accessors")
    Invoke-Sample accessor_updates "alloc=13 dead=13 freed=13 live=0" "accessor updates PASS" @("accessor_updates")
    Invoke-Sample nullable_updates "alloc=3 dead=3 freed=3 live=0" "nullable updates PASS" @("nullable_updates") # lifted compound and increment, user-defined lifted operators and conversions
    Invoke-Sample nullable_struct_boxing "alloc=6 dead=6 freed=6 live=0" "nullable struct boxing PASS" @("nullable_struct_boxing") # boxing a nullable struct, as and casts back, interfaces
    Invoke-Sample decimals "alloc=292 dead=292 freed=292 live=0" "decimals PASS" @("decimals") # decimal arithmetic, scale, rounding, conversions, overflow, lifted decimal?
    Invoke-Sample object_initialisers "alloc=24 dead=24 freed=24 live=0" "object initialisers PASS" @("object_initialisers") # member initialisers, nested initialisers, evaluation order
    Invoke-Sample records "alloc=197 dead=197 freed=197 live=0" "records PASS" @("records") # record classes: equality, hashing, formatting, with, deconstruction, inheritance
    Invoke-Sample generic_dispatch "alloc=31 dead=31 freed=31 live=0" "generic dispatch PASS" @("generic_dispatch") # virtual, abstract and interface generic methods
    Invoke-Sample generic_inference "alloc=43 dead=43 freed=43 live=0" "generic inference PASS" @("generic_inference") # Roslyn inference for method type arguments
    Invoke-Sample static_abstract "alloc=21 dead=21 freed=21 live=0" "static abstract PASS" @("static_abstract")    # static abstract members called on a type parameter
    Invoke-Sample extensions "alloc=15 dead=15 freed=15 live=0" "extensions PASS" @("extensions_main", "extensions_lib") # extension methods and a partial class across two files
    Invoke-Sample arguments "alloc=9 dead=9 freed=9 live=0" "arguments PASS" @("arguments")
    Invoke-Sample operators_members "alloc=4 dead=4 freed=4 live=0" "operators and members PASS" @("operators_members")
    Invoke-Sample checked_arithmetic "alloc=13 dead=13 freed=13 live=0" "checked PASS" @("checked_arithmetic")
    Invoke-Sample bitwise "alloc=1 dead=1 freed=1 live=0" "bitwise PASS" @("bitwise")
    Invoke-Sample numeric_compound "alloc=10 dead=10 freed=10 live=0" "compound PASS" @("numeric_compound")
    Invoke-Sample increment "alloc=2 dead=2 freed=2 live=0" "increment PASS" @("increment")
    Invoke-Sample switch_statement "alloc=4 dead=4 freed=4 live=0" "switch PASS" @("switch_statement")
    Invoke-Sample loop_branches "alloc=3 dead=3 freed=3 live=0" "loop branches PASS" @("loop_branches")
    Invoke-Sample do_while "alloc=1 dead=1 freed=1 live=0" "do while PASS" @("do_while")
    Invoke-Sample runtime_checks "alloc=131 dead=131 freed=131 live=0" "runtime checks PASS" @("runtime_checks") # inline check boundaries and owned temporaries
    Invoke-Sample runtime_checks_no_opt "alloc=131 dead=131 freed=131 live=0" "runtime checks PASS" @("runtime_checks") -UseDefaultOptimisation
    Invoke-Sample exceptions_using "alloc=74 dead=74 freed=74 live=0" "exceptions using PASS" @("exceptions_using")       # Dispose runs while unwinding
    Invoke-Sample exceptions_finaliser "alloc=32 dead=32 freed=32 live=0" "exceptions finaliser PASS" @("exceptions_finaliser") # a throwing finaliser is reported and teardown continues
    Invoke-Sample collections "alloc=270 dead=270 freed=270 live=0" "collections PASS" @("collections") # List, Dictionary, HashSet, Queue, Stack; element equality and hashing; removal releases at once
    Invoke-Sample collection_enumeration "alloc=38 dead=38 freed=38 live=0" "collection enumeration PASS" @("collection_enumeration")
    Invoke-Sample linq_basic "alloc=987 dead=987 freed=987 live=0" "linq basic PASS" @("linq_basic") # filters, projections, set operators, quantifiers, element access, aggregates, conversions
    Invoke-Sample linq_ordering "alloc=899 dead=899 freed=899 live=0" "linq ordering PASS" @("linq_ordering") # OrderBy and ThenBy over primitives, strings, IComparable classes and IComparer keys; the sort is stable
    Invoke-Sample linq_grouping_joins "alloc=683 dead=683 freed=683 live=0" "linq grouping joins PASS" @("linq_grouping_joins") # GroupBy, ToLookup, Join, GroupJoin and ToDictionary
    Invoke-Sample linq_query "alloc=1327 dead=1327 freed=1327 live=0" "linq query PASS" @("linq_query") # query syntax, transparent identifiers, captures, and anonymous types
    Invoke-Sample linq_lifetime "alloc=212 dead=212 freed=212 live=0" "linq lifetime PASS" @("linq_lifetime") # early exit disposes the source, finalisers run at the last release, deferred execution
    Invoke-Sample linq_errors "alloc=350 dead=350 freed=350 live=0" "linq errors PASS" @("linq_errors") # empty and null sequences, ranges and overflow raise the .NET exceptions
    Invoke-Sample collection_fastpaths "alloc=113 dead=113 freed=113 live=0" "collection fastpaths PASS" @("collection_fastpaths")
    Invoke-Sample async_tasks "alloc=20 dead=20 freed=20 live=0" "async tasks PASS" @("async_tasks") 17
    Invoke-Sample async_control "alloc=125 dead=125 freed=125 live=0" "async control PASS" @("async_control")
    Invoke-Sample async_dispatch "alloc=25 dead=25 freed=25 live=0" "async dispatch PASS" @("async_dispatch")
    Invoke-Sample async_exceptions "alloc=56 dead=56 freed=56 live=0" "async exceptions PASS" @("async_exceptions")
    Invoke-Sample async_using "alloc=76 dead=76 freed=76 live=0" "async using PASS" @("async_using")
    Invoke-Sample async_files "alloc=97 dead=97 freed=97 live=0" "async files PASS" @("async_files") -Balanced -Environment @{ ARC_CHECK = "1"; ARC_IO_TEST_GATE = "1" }
    Invoke-Sample async_files_workers "alloc=48 dead=48 freed=48 live=0" "async files workers PASS" @("async_files_workers") -Balanced
    Invoke-Sample m18_async_disposal "alloc=297 dead=297 freed=297 live=0" "m18 async disposal PASS" @("m18_async_disposal") -Balanced -Environment @{ ARC_CHECK = "1" }
    Invoke-Sample m18_shutdown_unhandled "alloc=27 dead=27 freed=27 live=0" "" @("m18_shutdown_unhandled") 70 -Balanced -Environment @{ ARC_CHECK = "1" }
    Invoke-Sample m18_cli_async "alloc=302 dead=302 freed=302 live=0" "m18 cli async PASS bytes=35" @("m18_cli_async") -Balanced -Environment @{ ARC_CHECK = "1" }
    Invoke-Sample m19_numerics "alloc=37 dead=36 freed=36 live=1" "m19 numerics PASS" @("m19_numerics")
    Invoke-Sample decimal_fastpaths "live=0" "decimal_fastpaths PASS" @("decimal_fastpaths") -Live 0
    Invoke-Sample m19_strings "alloc=496 dead=493 freed=493 live=3" "m19 strings PASS" @("m19_strings")
    Invoke-Sample unicode_text_fastpaths "live=3" "unicode_text_fastpaths PASS" @("unicode_text_fastpaths") -Live 3
    Invoke-Sample m19_collections "alloc=95 dead=95 freed=95 live=0" "m19 collections PASS" @("m19_collections")
    Invoke-Sample range_sort "alloc=46 dead=46 freed=46 live=0" "range sort PASS" @("range_sort")
    Invoke-Sample m19_files "alloc=643 dead=643 freed=643 live=0" "m19 files PASS" @("m19_files") -Balanced
    Invoke-Sample m19_regressions "balanced" "m19 regressions PASS" @("m19_regressions") -Balanced
    Invoke-Sample m19_json "alloc=597 dead=597 freed=597 live=0" "m19 json PASS" @("m19_json")
    Invoke-Sample m19_sync "alloc=261 dead=261 freed=261 live=0" "m19 sync PASS" @("m19_sync") -Balanced
    Invoke-Sample m19_transform "alloc=844 dead=844 freed=844 live=0" "m19 transform PASS sum=50" @("m19_transform") -Balanced -Environment @{ ARC_CHECK = "1" }
    Invoke-Sample m20_net_foundations "live=10" "m20 net foundations PASS" @("m20_net_foundations") -Live 10
    Invoke-Sample m20_sockets "live=10" "m20 sockets PASS" @("m20_sockets") -Live 10
    Invoke-Sample m20_uri "live=0" "m20 uri PASS" @("m20_uri") -Live 0

    function Start-NetworkFixture {
        param([string] $Script, [string] $ReadyFile, [string[]] $FixtureArguments)
        $arguments = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", (Join-Path $root $Script)) + $FixtureArguments
        $quoted = ($arguments | ForEach-Object { '"' + ($_ -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"' }) -join ' '
        $launch = @{
            FilePath = (Get-Process -Id $PID).Path
            ArgumentList = $quoted
            PassThru = $true
            RedirectStandardOutput = "$ReadyFile.stdout"
            RedirectStandardError = "$ReadyFile.stderr"
        }
        if ($env:OS -eq "Windows_NT") { $launch.WindowStyle = "Hidden" }
        $process = Start-Process @launch
        $deadline = (Get-Date).AddSeconds(30)
        while (-not (Test-Path -LiteralPath $ReadyFile) -and -not $process.HasExited -and (Get-Date) -lt $deadline) {
            Start-Sleep -Milliseconds 100
        }
        if (-not (Test-Path -LiteralPath $ReadyFile) -or $process.HasExited) {
            if (-not $process.HasExited) { $process.Kill() }
            Get-Content -LiteralPath "$ReadyFile.stdout", "$ReadyFile.stderr" -ErrorAction SilentlyContinue | Out-Host
            throw "The network fixture $Script did not start."
        }
        return $process
    }

    function Stop-NetworkFixture {
        param($Process, [string] $ReadyFile, [string] $StopFile)
        if ($Process.HasExited) {
            Get-Content -LiteralPath "$ReadyFile.stdout", "$ReadyFile.stderr" -ErrorAction SilentlyContinue | Out-Host
            throw "The network fixture exited before its tests finished."
        }
        [IO.File]::WriteAllText($StopFile, "stop")
        if (-not $Process.WaitForExit(5000)) {
            $Process.Kill()
        }
    }

    $httpDir = Join-Path $build "http-client"
    New-Item -ItemType Directory -Force -Path $httpDir | Out-Null
    $httpPortFile = Join-Path $httpDir "port.txt"
    $httpStopFile = Join-Path $httpDir "stop"
    $httpFixture = Start-NetworkFixture "tools/http-client-fixture.ps1" $httpPortFile @("-PortFile", $httpPortFile, "-StopFile", $httpStopFile)
    $httpPort = [IO.File]::ReadAllText($httpPortFile).Trim()
    Invoke-Sample m20_http_client "live=0" "m20 http client PASS" @("m20_http_client") -Live 0 -Environment @{ ARC_CHECK = "1"; ARCSHARP_HTTP_PORT = $httpPort }
    Invoke-Sample m20_http "live=0" "m20 http PASS" @("m20_http") -Live 0 -Environment @{ ARC_CHECK = "1" }
    Invoke-Sample m20_http_json "live=0" "m20 http json PASS" @("m20_http_json") -Live 0 -Environment @{ ARC_CHECK = "1" }
    Complete-ParallelWork
    Stop-NetworkFixture $httpFixture $httpPortFile $httpStopFile
    $httpsDir = Join-Path $build "https"
    New-Item -ItemType Directory -Force -Path $httpsDir | Out-Null
    $httpsPortFile = Join-Path $httpsDir "port.txt"
    $httpsCertFile = Join-Path $httpsDir "root.cer"
    $httpsStopFile = Join-Path $httpsDir "stop"
    $httpsFixture = Start-NetworkFixture "tools/https-fixture.ps1" $httpsPortFile @("-PortFile", $httpsPortFile, "-CertFile", $httpsCertFile, "-StopFile", $httpsStopFile)
    $httpsPort = [IO.File]::ReadAllText($httpsPortFile).Trim()
    Invoke-Sample m20_tls "live=0" "m20 tls PASS" @("m20_tls") -Live 0 -Environment @{ ARC_CHECK = "1"; ARCSHARP_HTTPS_PORT = $httpsPort; ARCSHARP_TLS_TEST_ROOT = $httpsCertFile }
    Invoke-Sample m20_tls_reject "live=0" "m20 tls reject PASS" @("m20_tls") -Live 0 -Environment @{ ARC_CHECK = "1"; ARCSHARP_HTTPS_PORT = $httpsPort; ARCSHARP_HTTPS_EXPECT_FAILURE = "1" }
    Invoke-Sample m20_https "live=0" "m20 https PASS" @("m20_https") -Live 0 -Environment @{ ARC_CHECK = "1"; ARCSHARP_HTTPS_PORT = $httpsPort; ARCSHARP_TLS_TEST_ROOT = $httpsCertFile }
    Invoke-Sample m20_https_reject "live=0" "m20 https reject PASS" @("m20_https") -Live 0 -Environment @{ ARC_CHECK = "1"; ARCSHARP_HTTPS_PORT = $httpsPort; ARCSHARP_HTTPS_EXPECT_FAILURE = "1" }
    Complete-ParallelWork
    Stop-NetworkFixture $httpsFixture $httpsPortFile $httpsStopFile
    $mismatchDir = Join-Path $build "https-mismatch"
    New-Item -ItemType Directory -Force -Path $mismatchDir | Out-Null
    $mismatchPortFile = Join-Path $mismatchDir "port.txt"
    $mismatchCertFile = Join-Path $mismatchDir "root.cer"
    $mismatchStopFile = Join-Path $mismatchDir "stop"
    $mismatchFixture = Start-NetworkFixture "tools/https-fixture.ps1" $mismatchPortFile @("-PortFile", $mismatchPortFile, "-CertFile", $mismatchCertFile, "-StopFile", $mismatchStopFile, "-Mismatch")
    $mismatchPort = [IO.File]::ReadAllText($mismatchPortFile).Trim()
    Invoke-Sample m20_tls_mismatch "live=0" "m20 tls reject PASS" @("m20_tls") -Live 0 -Environment @{ ARC_CHECK = "1"; ARCSHARP_HTTPS_PORT = $mismatchPort; ARCSHARP_TLS_TEST_ROOT = $mismatchCertFile; ARCSHARP_HTTPS_EXPECT_FAILURE = "1" }
    Invoke-Sample m20_https_mismatch "live=0" "m20 https reject PASS" @("m20_https") -Live 0 -Environment @{ ARC_CHECK = "1"; ARCSHARP_HTTPS_PORT = $mismatchPort; ARCSHARP_TLS_TEST_ROOT = $mismatchCertFile; ARCSHARP_HTTPS_EXPECT_FAILURE = "1" }
    Complete-ParallelWork
    Stop-NetworkFixture $mismatchFixture $mismatchPortFile $mismatchStopFile
    $dotnetDir = Join-Path $build "dotnet-net"
    New-Item -ItemType Directory -Force -Path $dotnetDir | Out-Null
    $dotnetPortsFile = Join-Path $dotnetDir "ports.txt"
    $dotnetStopFile = Join-Path $dotnetDir "stop"
    $dotnetFixture = Start-NetworkFixture "tools/dotnet-net-fixture.ps1" $dotnetPortsFile @("-PortsFile", $dotnetPortsFile, "-StopFile", $dotnetStopFile)
    $dotnetPorts = @{}
    foreach ($line in [IO.File]::ReadAllLines($dotnetPortsFile)) {
        $parts = $line.Split("=")
        if ($parts.Length -eq 2) { $dotnetPorts[$parts[0]] = $parts[1] }
    }
    Invoke-Sample m20_dotnet_client "live=10" "m20 dotnet client PASS" @("m20_dotnet_client") -Live 10 -Environment @{
        ARC_CHECK = "1"
        ARCSHARP_DOTNET_HTTP_PORT = $dotnetPorts["http"]
        ARCSHARP_DOTNET_TCP_PORT = $dotnetPorts["tcp"]
        ARCSHARP_DOTNET_UDP_PORT = $dotnetPorts["udp"]
    }
    Complete-ParallelWork
    Stop-NetworkFixture $dotnetFixture $dotnetPortsFile $dotnetStopFile
    $arcServerBase = Join-Path $build "out/m20_arc_server"
    $arcServerExe = $arcServerBase + $(if ($Target -in @("windows", "windows-arm64")) { ".exe" } else { "" })
    $arcServerBuild = Invoke-Captured @($dll, (Join-Path $root "samples/m20_arc_server.cs"), "-o", $arcServerBase,
        "--target", $Target, "--clang", $Clang, "--runtime", $runtime, "--verify", "-O$OptLevel")
    $arcServerPortFile = Join-Path $build "arc-server-ports.txt"
    if (Test-Path -LiteralPath $arcServerPortFile) { Remove-Item -LiteralPath $arcServerPortFile -Force }
    $arcServerOk = $false
    $arcServerDetail = "compiler exit=$($arcServerBuild.ExitCode)"
    $arcServerOutput = $arcServerBuild.Out + $arcServerBuild.Err
    if ($arcServerBuild.ExitCode -eq 0) {
        $arcStart = New-Object System.Diagnostics.ProcessStartInfo
        $arcStart.FileName = $arcServerExe
        $arcStart.WorkingDirectory = $root
        $arcStart.UseShellExecute = $false
        $arcStart.RedirectStandardOutput = $true
        $arcStart.RedirectStandardError = $true
        $arcStart.CreateNoWindow = $true
        $arcStart.EnvironmentVariables["ARC_CHECK"] = "1"
        $arcStart.EnvironmentVariables["ARCSHARP_PORT_FILE"] = $arcServerPortFile
        $arcServer = New-Object System.Diagnostics.Process
        $arcServer.StartInfo = $arcStart
        [void]$arcServer.Start()
        $arcOut = $arcServer.StandardOutput.ReadToEndAsync()
        $arcErr = $arcServer.StandardError.ReadToEndAsync()
        $arcDeadline = (Get-Date).AddSeconds(30)
        while (-not (Test-Path -LiteralPath $arcServerPortFile) -and -not $arcServer.HasExited -and (Get-Date) -lt $arcDeadline) {
            Start-Sleep -Milliseconds 50
        }
        if (Test-Path -LiteralPath $arcServerPortFile) {
            $arcPorts = @{}
            foreach ($line in [IO.File]::ReadAllLines($arcServerPortFile)) {
                $parts = $line.Split("=")
                if ($parts.Length -eq 2) { $arcPorts[$parts[0]] = $parts[1] }
            }
            try {
                $httpRequest = [System.Net.HttpWebRequest]::Create("http://127.0.0.1:$($arcPorts['http'])/hello")
                $httpRequest.Timeout = 5000
                $httpRequest.ReadWriteTimeout = 5000
                $httpResponse = $httpRequest.GetResponse()
                $httpReader = New-Object System.IO.StreamReader($httpResponse.GetResponseStream())
                $httpBody = $httpReader.ReadToEnd()
                $httpReader.Close()
                $httpResponse.Close()
                $tcpClient = [System.Net.Sockets.TcpClient]::new()
                $tcpClient.ReceiveTimeout = 5000
                $tcpClient.SendTimeout = 5000
                $tcpClient.Connect("127.0.0.1", [int]$arcPorts["tcp"])
                $tcpStream = $tcpClient.GetStream()
                $tcpPayload = [Text.Encoding]::UTF8.GetBytes("hello-tcp")
                $tcpStream.Write($tcpPayload, 0, $tcpPayload.Length)
                $tcpBuffer = New-Object byte[] 32
                $tcpRead = 0
                while ($tcpRead -lt $tcpPayload.Length) {
                    $count = $tcpStream.Read($tcpBuffer, $tcpRead, $tcpPayload.Length - $tcpRead)
                    if ($count -eq 0) { break }
                    $tcpRead += $count
                }
                $tcpText = [Text.Encoding]::UTF8.GetString($tcpBuffer, 0, $tcpRead)
                $tcpClient.Close()
                $udpClient = [System.Net.Sockets.UdpClient]::new()
                $udpClient.Client.ReceiveTimeout = 5000
                $udpPayload = [Text.Encoding]::UTF8.GetBytes("hello-udp")
                [void]$udpClient.Send($udpPayload, $udpPayload.Length, "127.0.0.1", [int]$arcPorts["udp"])
                $udpRemote = [System.Net.IPEndPoint]::new([System.Net.IPAddress]::Any, 0)
                $udpBytes = $udpClient.Receive([ref]$udpRemote)
                $udpText = [Text.Encoding]::UTF8.GetString($udpBytes)
                $udpClient.Close()
                if (-not $arcServer.WaitForExit(15000)) {
                    $arcServer.Kill()
                }
                $arcStdout = $arcOut.GetAwaiter().GetResult()
                $arcStderr = $arcErr.GetAwaiter().GetResult()
                $arcLine = ($arcStderr -split "`r?`n" | Where-Object { $_ -match '\[arc\] alloc=' }) -join ""
                $arcServerOk = ($arcServer.ExitCode -eq 0) -and ($httpBody -eq "hello-from-arcsharp") -and ($tcpText -eq "hello-tcp") -and ($udpText -eq "hello-udp") -and ($arcStdout -match "m20 arc server PASS") -and ($arcLine -cmatch '^\[arc\] alloc=(\d+) dead=(\d+) freed=\2 live=10$') -and ($arcStderr -notmatch '\[arc-check\]')
                $arcServerDetail = "exit=$($arcServer.ExitCode) $arcLine"
                $arcServerOutput = $arcStdout + $arcStderr
            }
            catch {
                if (-not $arcServer.HasExited) { $arcServer.Kill() }
                $arcServerDetail = $_.Exception.Message
                $arcServerOutput = $arcOut.GetAwaiter().GetResult() + $arcErr.GetAwaiter().GetResult()
            }
        }
        else {
            if (-not $arcServer.HasExited) { $arcServer.Kill() }
            $arcServerDetail = "port file missing"
            $arcServerOutput = $arcOut.GetAwaiter().GetResult() + $arcErr.GetAwaiter().GetResult()
        }
    }
    Write-SdkResult "m20/dotnet-server" $arcServerOk $arcServerDetail $arcServerOutput
    Invoke-Sample async_shutdown "alloc=13 dead=13 freed=13 live=0" "async shutdown PASS" @("async_shutdown")
    Invoke-Sample memory_owner "alloc=6 dead=6 freed=6 live=0" "memory ownership PASS" @("memory_owner")
    Invoke-Sample ref_array_scope "alloc=14 dead=14 freed=14 live=0" "array ref local PASS" @("ref_array_scope")
    Invoke-Sample array_span_scope "alloc=4 dead=4 freed=4 live=0" "array span scope PASS" @("array_span_scope")
    Invoke-Sample managed_references "alloc=3 dead=3 freed=3 live=0" "managed references PASS" @("managed_references")
    Invoke-Sample span_covariance "alloc=10 dead=10 freed=10 live=0" "array covariance PASS" @("span_covariance")
    Invoke-Sample reflection "alloc=88 dead=88 freed=88 live=0" "reflection PASS" @("reflection")
    Invoke-Sample dynamic "alloc=87 dead=87 freed=87 live=0" "dynamic PASS" @("dynamic")
    Invoke-Sample unsafe_pointers "alloc=8 dead=8 freed=8 live=0" "unsafe pointers PASS" @("unsafe_pointers")
    Invoke-Sample unsafe_pointer_bounds "alloc=4 dead=4 freed=4 live=0" "pointer bounds PASS" @("unsafe_pointer_bounds") -NoBounds

    # The samples above are compiled with -O$OptLevel. Keep the default,
    # unoptimised object path covered as well, whatever the harness level is.
    Write-Host "--- default build without optimisation ---"
    Invoke-Sample inherit_no_opt "alloc=5 dead=5 freed=5 live=0" "sum=42" @("inherit") -UseDefaultOptimisation
    Invoke-Sample loop_scratch_no_opt "alloc=13 dead=13 freed=13 live=0" "loop scratch PASS sum=5125000" @("loop_scratch") -UseDefaultOptimisation
    Invoke-Sample finaliser_release_point_no_opt "alloc=17 dead=17 freed=17 live=0" "finaliser release points PASS" @("finaliser_release_point") -UseDefaultOptimisation

    Complete-ParallelWork
    Write-Host "--- leak detector (ARC_LEAKS=1) ---"
    Invoke-LeakCheck leaks 6 "leaks reported" @("leaks") @(
        "type=Node .*root=static",
        "type=Parent .*root=unreachable",
        "type=Child .*root=unreachable",
        "type=Cell .*root=unreachable",
        "type=<ref\[\]> .*root=unreachable",
        "site=leaks\.cs:",
        "\[arc\] cycle (Parent -> Child -> Parent|Child -> Parent -> Child)",
        "\[arc\] cycle (<ref\[\]> -> Cell -> <ref\[\]>|Cell -> <ref\[\]> -> Cell)"
    ) @()
    Invoke-LeakCheck cycle_strong 2 "done (strong cycle)" @("cycle_strong") @(
        "type=Parent .*root=unreachable\r?\n\[arc\] allocation stack: Program__Link__0 <- Program__Main__0\r?\n",
        "type=Child .*root=unreachable\r?\n\[arc\] allocation stack: Program__Link__0 <- Program__Main__0\r?\n",
        "site=cycle_strong\.cs:",
        "\[arc\] cycle (Parent -> Child -> Parent|Child -> Parent -> Child)"
    ) @("root=static")
    Invoke-LeakCheck cycle_struct 2 "done (struct cycle)" @("cycle_struct") @(
        "type=Owner .*root=unreachable",
        "site=cycle_struct\.cs:",
        "\[arc\] cycle Owner -> Owner -> Owner"
    ) @("root=static")
    Invoke-LeakCheck cycle_weak 0 "done (weak cycle)" @("cycle_weak") @() @("\[arc\] survivor", "\[arc\] allocation stack")
    Invoke-LeakCheck leaks_deep 20000 "deep leaks built" @("leaks_deep") @(
        "type=Link .*root=static",
        "type=Ring .*root=unreachable",
        "\[arc\] cycle Ring -> Ring"
    ) @("type=Link .*root=unreachable", "type=Ring .*root=static")
    }

    Complete-ParallelWork
    if ($runShared) {
    Write-Host "--- unsupported constructs must be rejected (ARC3001 / CS / ARC2011 / ARC2012 / ARC2013 / ARC2015 / ARC2016) ---"
    Invoke-MustFail pointer_escape "ARC3001" @("pointer_escape")
    Invoke-MustFail pointer_cast "ARC3001" @("pointer_cast")
    Invoke-MustFail pointer_field_offset "ARC3001" @("pointer_field_offset")
    Invoke-MustFail pointer_stackalloc "ARC3001" @("pointer_stackalloc")
    Invoke-MustFail pointer_unassigned "ARC3001" @("pointer_unassigned")
    Invoke-MustFail pointer_string "ARC3001" @("pointer_string")
    Invoke-MustFail pointer_byref "ARC3001" @("pointer_byref")
    Invoke-MustFail pointer_copy "ARC3001" @("pointer_copy")
    Invoke-MustFail pointer_capture "ARC3001" @("pointer_capture")
    Invoke-MustFail pointer_storage "ARC3001" @("pointer_storage")
    Invoke-MustFail pointer_function "ARC3001" @("pointer_function")
    Invoke-MustFail do_while_condition "CS0029" @("do_while_condition")
    Invoke-MustFail break           "CS0139" @("break")
    Invoke-MustFail exception_filter "ARC3001" @("exception_filter")
    Invoke-MustFail iterator_struct "an iterator in a struct is not supported" @("iterator_struct")
    Invoke-MustFail async_struct "ARC3001" @("async_struct")
    Invoke-MustFail iterator_local_function "'yield' is supported only in the body of a method or a property getter" @("iterator_local_function")
    Invoke-MustFail throw_expression "throw expressions are not supported" @("throw_expression")
    Invoke-MustFail throw_non_exception "CS0029" @("throw_non_exception")
    Invoke-MustFail list_pattern "ARC3001" @("list_pattern")
    Invoke-MustFail switch_pattern "ARC3001" @("switch_pattern")
    Invoke-MustFail accessor_update_struct "ARC3001" @("accessor_update_struct")
    Invoke-MustFail extension_scope "CS1061" @("extension_scope")
    Invoke-MustFail generic_interface_struct "ARC3001" @("generic_interface_struct")
    Invoke-MustFail initialiser_struct "ARC3001" @("initialiser_struct")
    Invoke-MustFail initialiser_collection "ARC3001" @("initialiser_collection")
    Invoke-MustFail record_struct "ARC3001" @("record_struct")
    Invoke-MustFail record_generic "ARC3001" @("record_generic")
    Invoke-MustFail record_struct_member "ARC3001" @("record_struct_member")
    Invoke-MustFail record_array_member "ARC3001" @("record_array_member")
    Invoke-MustFail decimal_constructor "ARC3001" @("decimal_constructor")
    Invoke-MustFail string_format_array "ARC3001" @("string_format_array")
    Invoke-MustFail static_abstract_generic "ARC3001" @("static_abstract_generic")
    Invoke-MustFail foreach         "ARC3001" @("foreach")
    Invoke-MustFail lambda          "ARC3001" @("lambda")
    Invoke-MustFail event_accessors "ARC3001" @("event_accessors")
    Invoke-MustFail delegate_struct_target "ARC3001" @("delegate_struct_target")
    Invoke-MustFail delegate_library_method "ARC3001" @("delegate_library_method")
Invoke-MustFail lambda_ref_parameter "ARC3001" @("lambda_ref_parameter")
    Invoke-MustFail generic         "CS0246" @("generic")
    Invoke-MustFail generic_arity "CS0305" @("generic_arity")
    Invoke-MustFail generic_constraint "CS0452" @("generic_constraint")
    Invoke-MustFail generic_interface_constraint "CS0311" @("generic_interface_constraint")
    Invoke-MustFail generic_method_constraint "CS0453" @("generic_method_constraint")
    Invoke-MustFail generic_constructor_constraint "CS0310" @("generic_constructor_constraint")
    Invoke-MustFail generic_expansion "ARC2013" @("generic_expansion")
    Invoke-MustFail checked_constant "CS0220" @("checked_constant")
    Invoke-MustFail shift           "CS0019" @("shift")
    Invoke-MustFail readonly_field "CS0191" @("readonly_field")
    Invoke-MustFail nested_generic_outer "ARC3001" @("nested_generic_outer")
    Invoke-MustFail operator_update "ARC2001" @("operator_update")
    Invoke-MustFail expression_body "CS8701" @("expression_body")
    Invoke-MustFail named_arg       "CS1739" @("named_arg")
    Invoke-MustFail optional_param  "CS1737" @("optional_param")
    Invoke-MustFail base_interface_member "CS0535" @("base_interface_member")
    Invoke-MustFail enum_boxing "ARC3001" @("enum_boxing")
    Invoke-MustFail static_ctor_parameter "CS0132" @("static_ctor_parameter")
    Invoke-MustFail params_type "CS0225" @("params_type")
    Invoke-MustFail unmanaged_constraint "CS8377" @("unmanaged_constraint")
    Invoke-MustFail invalid_variance "CS1961" @("invalid_variance")
    Invoke-MustFail nullable_as "ARC3001" @("nullable_as")
    Invoke-MustFail nullable_boxing "ARC3001" @("nullable_boxing")
    Invoke-MustFail struct_boxing_missing_member "CS0535" @("struct_boxing_missing_member")
    Invoke-MustFail struct_array    "ARC3001" @("struct_array")
    Invoke-MustFail struct_self     "ARC3001" @("struct_self")
    Invoke-MustFail struct_return   "CS0165" @("struct_return")
    Invoke-MustFail using_bad       "ARC2011" @("using_bad")
    Invoke-MustFail bad_escape      "CS1009" @("bad_escape")
    Invoke-MustFail abstract_new    "ARC2012" @("abstract_new")
    Invoke-MustFail ref_escape      "CS8352" @("ref_escape")
    Invoke-MustFail ref_return_local "CS8168" @("ref_return_local")
    Invoke-MustFail ref_struct_heap_field "CS8345" @("ref_struct_heap_field")
    Invoke-MustFail ref_struct_scoped_return "CS8352" @("ref_struct_scoped_return")
    Invoke-MustFail span_scoped_return "CS8352" @("span_scoped_return")
    Invoke-MustFail reflection_open_generic "ARC3001" @("reflection_open_generic")
    Invoke-MustFail reflection_lookup "CS1501" @("reflection_lookup")
    Invoke-MustFail ref_struct_ref_field "CS8374" @("ref_struct_ref_field")
    Invoke-MustFail ref_owner       "ARC2015" @("ref_owner")
    Invoke-MustFail finaliser_resurrect "ARC2016" @("finaliser_resurrect")
    Invoke-MustFail gc_reregister   "ARC3001" @("gc_reregister")
    Invoke-MustFail collection_float_element "ARC3001" @("collection_float_element")
    Invoke-MustFail collection_object_key "ARC3001" @("collection_object_key")
    Invoke-MustFail dynamic_box "ARC3001" @("dynamic_box")
    Invoke-MustFail dynamic_binary "ARC3001" @("dynamic_binary")
    Invoke-MustFail dynamic_compound "ARC3001" @("dynamic_compound")
    Invoke-MustFail dynamic_index "ARC3001" @("dynamic_index")
    Invoke-MustFail dynamic_construct "ARC3001" @("dynamic_construct")
    Invoke-MustFail dynamic_invoke "ARC3001" @("dynamic_invoke")
    Invoke-MustFail dynamic_convert "ARC3001" @("dynamic_convert")
    Invoke-MustFail dynamic_convert_string "ARC3001" @("dynamic_convert_string")
    Invoke-MustFail dynamic_interface "ARC3001" @("dynamic_interface")
    Invoke-MustFail dynamic_foreach "ARC3001" @("dynamic_foreach")
    Invoke-MustFail dynamic_assign_value "ARC3001" @("dynamic_assign_value")
    Invoke-MustFail dynamic_named "ARC3001" @("dynamic_named")
    Invoke-MustFail dynamic_generic "ARC3001" @("dynamic_generic")
    Invoke-MustFail dynamic_switch "ARC3001" @("dynamic_switch")
    Invoke-MustFail dynamic_await "ARC3001" @("dynamic_await")
    Invoke-MustFail dynamic_library_call "ARC2017" @("dynamic_library_call")
    Invoke-MustFail dynamic_missing "ARC2017" @("dynamic_missing")
    Invoke-MustFail dynamic_object_member "ARC2017" @("dynamic_object_member")
    Invoke-MustFail dynamic_result "ARC2017" @("dynamic_result")
    Invoke-MustFail dynamic_private "ARC2017" @("dynamic_private")
    Invoke-MustFail dynamic_overload "ARC2017" @("dynamic_overload")
    Invoke-MustFail collection_struct_no_equals "must declare Equals(Plain)" @("collection_struct_no_equals")
    Invoke-MustFail collection_struct_no_hash "must declare GetHashCode()" @("collection_struct_no_hash")
    Invoke-MustFail linq_cast "ARC3001" @("linq_cast")
    Invoke-MustFail linq_thenby_unordered "CS1061" @("linq_thenby_unordered")
    Invoke-MustFail linq_order_key "declare CompareTo(Plain)" @("linq_order_key")
    Invoke-MustFail linq_float_distinct "collection element type 'double' is not supported" @("linq_float_distinct")
    Invoke-MustFail anonymous_generic "an anonymous type that uses a type parameter is not supported" @("anonymous_generic")
    }

    Complete-ParallelWork
    if ($runNative) {
    Write-Host "--- a finaliser that resurrects its object aborts the process ---"
    Invoke-RuntimeAbort finaliser_resurrect_call "ResurrectionException" @("finaliser_resurrect_call")

    Write-Host "--- an unhandled exception ends the program with exit code 70 ---"
    Invoke-RuntimeAbort exception_unhandled "Unhandled exception. System.InvalidOperationException: nobody catches this" @("exception_unhandled") "alloc=4 dead=4 freed=4 live=0"
    Invoke-RuntimeAbort runtime_check_unhandled "Unhandled exception. System.IndexOutOfRangeException: Index was outside the bounds of the array." @("runtime_check_unhandled") "alloc=4 dead=4 freed=4 live=0"
    Invoke-RuntimeAbort async_unhandled "Unhandled exception. System.InvalidOperationException: async entry fault" @("async_unhandled") "alloc=11 dead=11 freed=11 live=0"

    Write-Host "--- release build (no --verify) is quiet and keeps exit codes ---"
    Invoke-Release inherit 0 "sum=42" "inherit"
    Invoke-Release cycle_strong 0 "done (strong cycle)" "cycle_strong"
    Invoke-Release exception_unhandled 70 "" "negative/exception_unhandled" "Unhandled exception. System.InvalidOperationException: nobody catches this"
    Invoke-Release finaliser_resurrect_call 70 "" "negative/finaliser_resurrect_call" "ResurrectionException"
    Invoke-Release exceptions_finaliser 0 "exceptions finaliser PASS" "exceptions_finaliser" "exception in finaliser of"
    }

    Complete-ParallelWork
    if ($runShared) {
    $script:parallelEnabled = $false
    Write-Host "--- command line must report an error instead of crashing ---"
    Invoke-Usage missing_option "requires a value" @((Join-Path $root "samples/fib.cs"), "-o")
    Invoke-Usage missing_nowarn "option --nowarn requires a value" @("--nowarn")
    Invoke-Usage invalid_nowarn "option --nowarn requires a diagnostic code" @("--nowarn", "-Werror")
    Invoke-Usage missing_origin "option --origin requires a value" @("--origin")
    $checkDir = Join-Path $build "check-output"
    New-Item -ItemType Directory -Path $checkDir | Out-Null
    $checkBase = Join-Path $checkDir "library"
    function Invoke-LibraryCheck {
        param([string] $Name, [string[]] $Inputs, [int] $ExitCode, [string[]] $Diagnostics, [string[]] $Absent)
        $result = Invoke-Captured (@($dll, "--check", "-o", $checkBase) + $Inputs)
        $ok = $result.ExitCode -eq $ExitCode -and
            $result.Err -notmatch 'CS5001|ARC2050' -and
            @(Get-ChildItem -LiteralPath $checkDir -Force).Count -eq 0
        foreach ($diagnostic in $Diagnostics) {
            $ok = $ok -and $result.Err.Contains($diagnostic)
        }
        foreach ($unexpected in $Absent) {
            $ok = $ok -and !$result.Err.Contains($unexpected)
        }
        Write-SdkResult "check/$Name" $ok "exit=$($result.ExitCode)" $result.Err
    }

    Invoke-LibraryCheck "standalone" @("samples/mf_lib.cs", "--emit-llvm", "--run") 0
    $generic = Join-Path $build "GenericLibrary.cs"
    $consumer = Join-Path $build "LibraryConsumer.cs"
    [IO.File]::WriteAllText($generic, 'public class Library<T> { public static object Box() => 1; }')
    Invoke-LibraryCheck "open-generic" @($generic) 0
    [IO.File]::WriteAllText($consumer, 'class Consumer { public object Box() => Library<int>.Box(); }')
    Invoke-LibraryCheck "closed-generic" @($generic, $consumer) 1 @("ARC3001", "GenericLibrary.cs")
    [IO.File]::WriteAllText($generic, 'public class Library<T> { public int Bad() => Missing; public T Fail() => throw new Exception(); }')
    Invoke-LibraryCheck "generic-diagnostics" @($generic) 1 @("CS0103", "ARC3001", "GenericLibrary.cs")
    Invoke-LibraryCheck "labelled-errors" @("--origin", "Broken/1", $generic, "--nowarn", "CS0103", "--nowarn", "ARC3001") 1 @("CS0103", "ARC3001", "[from Broken/1]")
    [IO.File]::WriteAllText($generic, 'namespace Shared { public class Duplicate {} }')
    [IO.File]::WriteAllText($consumer, 'namespace Shared { public class Duplicate {} }')
    Invoke-LibraryCheck "duplicate-owners" @("--origin", "First/1", $generic, "--origin", "Second/2", $consumer) 1 @("CS0101", "LibraryConsumer.cs", "GenericLibrary.cs (First/1)", "[from Second/2]")
    [IO.File]::WriteAllText($generic, 'public class First { public Second Next; }')
    [IO.File]::WriteAllText($consumer, 'public class Second { public First Next; }')
    Invoke-LibraryCheck "cycle-origin" @("--origin", "First/1", $generic, "--origin", "Second/2", $consumer) 0 @("GenericLibrary.cs(1,14): warning ARC3100", "WeakReference<T>. [from First/1]") @("[from Second/2]")
    Invoke-LibraryCheck "cycle-suppressed" @("--origin", "Library", "samples/cycle_strong.cs", "-Werror", "--nowarn", "ARC3100") 0 @() @("ARC3100", "warning(s)")
    Invoke-LibraryCheck "info-preserved" @("--nowarn", "ARC3200", "--origin", "Library", "samples/finaliser_suppress.cs") 0 @("info ARC3200", "[from Library]")
    [IO.File]::WriteAllText($generic, 'public class Node { public Node Next; private int unused; }')
    Invoke-LibraryCheck "selective" @("--nowarn", "ARC3100", "-Werror", "--origin", "Nodes", $generic) 1 @("warning CS0169", "[from Nodes]") @("ARC3100")
    Invoke-LibraryCheck "repeat-nowarn" @("--nowarn", "CS0169", "--nowarn", "ARC3100", "-Werror", $generic) 0 @() @("CS0169", "ARC3100", "warning(s)")
    $boundary = Join-Path $build "Boundary.cs"
    [IO.File]::WriteAllText($boundary, 'namespace System { public class Widget {} }')
    Invoke-LibraryCheck "reserved-root" @("--origin", "Widgets/1", $boundary, "--nowarn", "ARC2018") 1 @("Boundary.cs(1,33): error ARC2018", "System.Widget", "[from Widgets/1]")
    Invoke-LibraryCheck "application-system" @($boundary) 0
    [IO.File]::WriteAllText($boundary, 'namespace @System.Tools; public delegate void Handler();')
    Invoke-LibraryCheck "reserved-file-scoped" @("--origin", "Tools", $boundary) 1 @("ARC2018", "System.Tools.Handler", "[from Tools]")
    [IO.File]::WriteAllText($boundary, 'namespace System { namespace Tools { enum Flag { One } struct Item {} interface IItem {} record Value(int Id); } }')
    Invoke-LibraryCheck "reserved-nested" @("--origin", "Tools", $boundary) 1 @("ARC2018", "System.Tools.Flag", "System.Tools.Item", "System.Tools.IItem", "System.Tools.Value")
    [IO.File]::WriteAllText($boundary, 'using System; namespace Systems { class Item {} } namespace Example.System { class Other {} }')
    Invoke-LibraryCheck "permitted-namespaces" @("--origin", "Tools", $boundary) 0 @() @("ARC2018")
    [IO.File]::WriteAllText($consumer, 'namespace System { partial class Shared {} }')
    [IO.File]::WriteAllText($boundary, 'namespace System { partial class Shared {} }')
    Invoke-LibraryCheck "reserved-partial" @($consumer, "--origin", "Tools", $boundary) 1 @("Boundary.cs", "ARC2018", "[from Tools]") @("LibraryConsumer.cs")
    Invoke-LibraryCheck "cycle-warning" @("samples/cycle_strong.cs") 0 @("ARC3100")
    Invoke-LibraryCheck "cycle-werror" @("samples/cycle_strong.cs", "-Werror") 1 @("ARC3100")

    $missingResponse = Join-Path $build "missing.rsp"
    Invoke-Usage missing_response_file "could not read response file '$missingResponse'" @("@$missingResponse")
    $nestedResponse = Join-Path $build "nested.rsp"
    [IO.File]::WriteAllLines($nestedResponse, [string[]]@("# Comment", "@other.rsp"))
    Invoke-Usage nested_response_file "nested response file in '$nestedResponse' at line 2" @("@$nestedResponse")
    $originResponse = Join-Path $build "origin.rsp"
    [IO.File]::WriteAllLines($originResponse, [string[]]@("--origin", "First/1.0.0", (Join-Path $root "samples/mf_main.cs"), "--origin", "Second/2.0.0"))
    Invoke-Usage origin_across_response_boundary "input not found: missing-library.cs [from Second/2.0.0]" @("@$originResponse", "missing-library.cs")
    Invoke-Usage unknown_target "unknown target" @((Join-Path $root "samples/fib.cs"), "--target", "invalid")
    $missingTool = Join-Path $build "no-such-tool.exe"
    Invoke-Usage missing_clang "could not run" @(
        (Join-Path $root "samples/fib.cs"),
        "-o", (Join-Path $build "out/missing_clang"),
        "--target", $Target,
        "--clang", $missingTool,
        "--runtime", $runtime)

    $script:parallelEnabled = $true
    Write-Host "--- cycle analysis (ARC3100) ---"
    Invoke-Warns cycle_strong  "ARC3100" $true  @("cycle_strong")
    Invoke-Warns event_cycle "ARC3100" $true  @("event_cycle")
    Invoke-Warns events      "ARC3100" $false @("events")
    Invoke-Warns lambda_cycle  "ARC3100" $true  @("lambda_cycle")
    Invoke-Warns lambdas       "ARC3100" $false @("lambdas")
    Invoke-Warns cycle_struct  "ARC3100" $true  @("cycle_struct")
    Invoke-Warns cycle_weak    "ARC3100" $false @("cycle_weak")
    Invoke-Warns cycle_weakref "ARC3100" $false @("cycle_weakref")
    Invoke-Warns finaliser_cycle "ARC3100" $true @("finaliser_cycle")
    Invoke-Warns leaks_deep    "ARC3100" $true  @("leaks_deep")

    Write-Host "--- GC calls that do nothing (ARC3200) ---"
    Invoke-Warns finaliser_suppress "ARC3200" $true  @("finaliser_suppress")
    Invoke-Warns finaliser_order    "ARC3200" $false @("finaliser_order")
    }

    Complete-ParallelWork
    Write-Host "=== $($script:pass) passed, $($script:fail) failed ==="
    if ($script:fail -ne 0) { exit 1 }
}
finally {
    if (Get-Command Stop-CompilerServer -ErrorAction SilentlyContinue) {
        Stop-CompilerServer
    }
    Pop-Location
}
