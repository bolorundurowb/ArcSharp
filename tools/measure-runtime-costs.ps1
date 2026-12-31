param(
    [string] $Clang = "C:/Program Files/LLVM/bin/clang.exe",
    [int] $Runs = 5,
    [ValidateSet("baseline", "padded", "workers8", "idle-notify", "queue-reuse", "staging-stack")]
    [string] $Experiment = "baseline",
    [switch] $StressOnly
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
. "$PSScriptRoot/env.ps1"
if ($Runs -lt 1) { throw "Runs must be positive." }
$work = Join-Path ([IO.Path]::GetTempPath()) ("arc-costs-" + [Guid]::NewGuid())
New-Item -ItemType Directory -Path $work | Out-Null

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class ArcPeak {
    [StructLayout(LayoutKind.Sequential)]
    public struct Counters {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    static extern bool GetProcessMemoryInfo(IntPtr hProcess, out Counters counters, uint size);

    public static bool TryRead(IntPtr handle, out long peakWorkingSet, out long peakCommit) {
        peakWorkingSet = 0;
        peakCommit = 0;
        Counters counters = new Counters();
        counters.cb = (uint)Marshal.SizeOf(typeof(Counters));
        if (!GetProcessMemoryInfo(handle, out counters, counters.cb)) return false;
        peakWorkingSet = (long)counters.PeakWorkingSetSize.ToUInt64();
        peakCommit = (long)counters.PeakPagefileUsage.ToUInt64();
        return peakWorkingSet > 0 || peakCommit > 0;
    }
}
"@

function Measure-Case($exe, $case, $rounds, $size, $expected, $verify) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $exe
    $start.Arguments = "$case $rounds $size"
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = New-Object Diagnostics.Process
    $process.StartInfo = $start
    $watch = [Diagnostics.Stopwatch]::StartNew()
    [void]$process.Start()
    $handle = $process.Handle
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit(120000)) {
        $process.Kill()
        throw "$case timed out"
    }
    $watch.Stop()
    $out = $stdout.Result.Trim()
    $err = $stderr.Result.Trim()
    if ($process.ExitCode -ne 0 -or $out -ne "checksum=$expected") {
        throw "$case failed: $out $err"
    }
    if ($verify -and $err -notmatch '\[arc\] alloc=(\d+) dead=\1 freed=\1 live=0') {
        throw "$case accounting failed: $err"
    }
    $peakWorkingSet = [int64]0
    $peakCommit = [int64]0
    if (-not [ArcPeak]::TryRead($handle, [ref]$peakWorkingSet, [ref]$peakCommit)) { throw "Cannot measure peak memory" }
    $result = [pscustomobject]@{
        Ms = $watch.Elapsed.TotalMilliseconds
        PeakMiB = $peakWorkingSet / 1MB
        Accounting = $err
    }
    $process.Dispose()
    return $result
}

function Median($values) {
    $sorted = @($values | Sort-Object)
    $middle = [int][Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { return $sorted[$middle] }
    return ($sorted[$middle - 1] + $sorted[$middle]) / 2
}

$cases = @(
    @{ Name = "churn"; Rounds = 1000000; Size = 1; Expected = 499999500000; Units = 1000000 },
    @{ Name = "literal"; Rounds = 1000000; Size = 1; Expected = 25000000; Units = 1000000 },
    @{ Name = "churn-reuse"; Rounds = 1000000; Size = 1; Expected = 499999500000; Units = 1000000 },
    @{ Name = "literal-reuse"; Rounds = 1000000; Size = 1; Expected = 25000000; Units = 1000000 },
    @{ Name = "poll"; Rounds = 1000000; Size = 1; Expected = 1000000; Units = 1000000 },
    @{ Name = "queue"; Rounds = 2000; Size = 1; Expected = 2000; Units = 2000 },
    @{ Name = "queue"; Rounds = 500; Size = 16; Expected = 8000; Units = 8000 },
    @{ Name = "separate"; Rounds = 50000; Size = 1; Expected = 200000; Units = 200000 },
    @{ Name = "shared"; Rounds = 50000; Size = 1; Expected = 200000; Units = 200000 },
    @{ Name = "binary"; Rounds = 2000; Size = 4096; Expected = 8192000; Units = 16384000 },
    @{ Name = "binary"; Rounds = 250; Size = 65536; Expected = 16384000; Units = 32768000 },
    @{ Name = "async"; Rounds = 1000; Size = 4096; Expected = 4096000; Units = 8192000 },
    @{ Name = "async-wait"; Rounds = 1000; Size = 4096; Expected = 4096000; Units = 8192000 }
)

Push-Location $root
try {
    $runtime = Join-Path $root "runtime/arc_runtime.c"
    if ($Experiment -ne "baseline") {
        $copy = Join-Path $work "runtime"
        Copy-Item -LiteralPath (Join-Path $root "runtime") -Destination $copy -Recurse
        $runtime = Join-Path $copy "arc_runtime.c"
        $threads = Join-Path $copy "arc_threads.inc"
        if ($Experiment -eq "padded") {
            $source = [IO.File]::ReadAllText($runtime)
            $source = $source.Replace("static atomic_flag g_slot_locks[ARC_SLOT_LOCKS];",
                "static struct { _Alignas(64) atomic_flag flag; } g_slot_locks[ARC_SLOT_LOCKS];")
            $source = $source.Replace("&g_slot_locks[arc_slot_stripe(slot)]",
                "&g_slot_locks[arc_slot_stripe(slot)].flag")
            [IO.File]::WriteAllText($runtime, $source)
        }
        elseif ($Experiment -eq "workers8") {
            $source = [IO.File]::ReadAllText($threads).Replace("#define ARC_WORKER_COUNT 4", "#define ARC_WORKER_COUNT 8")
            [IO.File]::WriteAllText($threads, $source)
        }
        elseif ($Experiment -eq "staging-stack") {
            $io = Join-Path $copy "arc_io.inc"
            $source = [IO.File]::ReadAllText($io)
            $source = $source.Replace("unsigned char local[4096];", "unsigned char local[65536];")
            $source = $source.Replace("count <= 4096 ? local", "count <= 65536 ? local")
            [IO.File]::WriteAllText($io, $source)
        }
        elseif ($Experiment -eq "queue-reuse") {
            $source = [IO.File]::ReadAllText($threads)
            $cache = @"
static ArcWorkItem* g_work_head = 0;
static ArcWorkItem g_work_cache[64];
static unsigned char g_work_used[64];
"@
            $returnNode = @"
int cached = 0;
        arc_mutex_lock(&g_pool_mutex);
        for (int i = 0; i < 64; ++i) {
            if (item == &g_work_cache[i]) {
                g_work_used[i] = 0;
                cached = 1;
                break;
            }
        }
        arc_mutex_unlock(&g_pool_mutex);
        if (!cached) free(item);
"@
            $acquireNode = @"
item = 0;
    arc_mutex_lock(&g_pool_mutex);
    for (int i = 0; i < 64; ++i) {
        if (!g_work_used[i]) {
            g_work_used[i] = 1;
            item = &g_work_cache[i];
            break;
        }
    }
    arc_mutex_unlock(&g_pool_mutex);
    if (!item) item = (ArcWorkItem*)malloc(sizeof(ArcWorkItem));
"@
            $source = $source.Replace("static ArcWorkItem* g_work_head = 0;", $cache)
            $source = $source.Replace("free(item);", $returnNode)
            $source = $source.Replace("item = (ArcWorkItem*)malloc(sizeof(ArcWorkItem));", $acquireNode)
            [IO.File]::WriteAllText($threads, $source)
        }
        else {
            $source = [IO.File]::ReadAllText($threads)
            $source = $source.Replace("g_work_pending--;", "g_work_pending--;" + [Environment]::NewLine +
                "        int idle = g_work_pending == 0;")
            $oldNotify = @"
        /* Wake any thread waiting in AsyncScheduler.RunUntil. */
        arc_sched_lock();
        arc_sched_notify_all();
        arc_sched_unlock();
"@ -replace '\r?\n', [Environment]::NewLine
            $newNotify = @"
        /* Experimental notification after the pool becomes idle. */
        if (idle) {
            arc_sched_lock();
            arc_sched_notify_all();
            arc_sched_unlock();
        }
"@
            if (-not $source.Contains($oldNotify)) { throw "Worker notification block changed" }
            $source = $source.Replace($oldNotify, $newNotify)
            [IO.File]::WriteAllText($threads, $source)
        }
    }
    Write-Host "Experiment: $Experiment"
    foreach ($mode in @("release", "verify")) {
        $base = Join-Path $work $mode
        $options = @("bin/Release/net11.0/arcsharp.dll", "bench/runtime_costs.cs", "-o", $base,
            "--target", "windows", "--clang", $Clang, "--runtime", $runtime)
        if ($mode -eq "verify") { $options += "--verify" }
        if (-not $StressOnly) {
            & dotnet @options | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "Compilation failed" }
        }
        foreach ($case in $cases) {
            if ($StressOnly) { continue }
            if ($Experiment -eq "staging-stack" -and $case.Name -ne "binary") { continue }
            if ($Experiment -notin @("baseline", "staging-stack") -and $case.Name -notin @("queue", "separate", "shared")) { continue }
            $results = @(1..$Runs | ForEach-Object {
                Measure-Case "$base.exe" $case.Name $case.Rounds $case.Size $case.Expected ($mode -eq "verify")
            })
            $ms = Median $results.Ms
            $peak = Median $results.PeakMiB
            $rate = $case.Units * 1000 / $ms
            Write-Host ("{0} {1}/{2} median_ms={3:F2} peak_MiB={4:F2} units_per_sec={5:F0} {6}" -f
                $mode, $case.Name, $case.Size, $ms, $peak, $rate, $results[0].Accounting)
        }
        $stress = Join-Path $work "$mode-stress"
        $options[1] = "bench/scheduler_stress.cs"
        $options[3] = $stress
        & dotnet @options | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "Stress compilation failed" }
        $stressResults = @(1..$Runs | ForEach-Object {
            Measure-Case "$stress.exe" "stress" 100 1 42 ($mode -eq "verify")
        })
        Write-Host "$mode scheduler stress: $Runs passed $($stressResults[0].Accounting)"
    }
}
finally {
    Pop-Location
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ($resolved -eq $work -and (Split-Path -Parent $resolved) -eq [IO.Path]::GetTempPath().TrimEnd([IO.Path]::DirectorySeparatorChar)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
