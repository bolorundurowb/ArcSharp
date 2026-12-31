param(
    [string] $Clang = "C:/Program Files/LLVM/bin/clang.exe",
    [int] $Runs = 5,
    [ValidateSet("baseline", "padded", "workers8", "idle-notify", "queue-reuse", "staging-stack", "staging-stack16", "task-empty-poll", "object-cache")]
    [string] $Experiment = "baseline",
    [switch] $StressOnly,
    [switch] $Followup,
    [ValidateSet("all", "staging", "slots", "tasks", "allocations")]
    [string] $Focus = "all"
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

function Measure-Case($exe, $case, $rounds, $size, $expected, $verify, $check = $false) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $exe
    $start.Arguments = "$case $rounds $size"
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    if ($check) { $start.EnvironmentVariables["ARC_CHECK"] = "1" }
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
        CpuMs = $process.TotalProcessorTime.TotalMilliseconds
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
    $compiler = Join-Path $root "bin/Release/net11.0/arcsharp.dll"
    if ($Experiment -eq "task-empty-poll") {
        # Build a separate compiler with an early return under the existing lock.
        $candidate = Join-Path $work "compiler"
        New-Item -ItemType Directory -Path $candidate | Out-Null
        $compilerFiles = @(git ls-files -- ArcSharp.csproj global.json src corelib ref analyzers runtime)
        if ($LASTEXITCODE -ne 0) { throw "Cannot enumerate compiler sources" }
        foreach ($file in $compilerFiles) {
            $destination = Join-Path $candidate $file
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
            Copy-Item -LiteralPath (Join-Path $root $file) -Destination $destination
        }
        $asyncSource = Join-Path $candidate "corelib/Async.cs"
        $source = [IO.File]::ReadAllText($asyncSource)
        $signature = "internal static void PollExternalUnlocked()" + [Environment]::NewLine + "    {"
        if (-not $source.Contains($signature)) { throw "Scheduler polling method changed" }
        $guard = @"
        if (_files == null && _net == null && _externalCompleted == null &&
            _external == null && _cancelTimers == null)
        {
            return;
        }

"@
        $source = $source.Replace($signature, $signature + [Environment]::NewLine + $guard)
        [IO.File]::WriteAllText($asyncSource, $source)
        Push-Location $candidate
        try {
            dotnet build -c Release | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "Candidate compiler build failed" }
        }
        finally {
            Pop-Location
        }
        $compiler = Join-Path $candidate "bin/Release/net11.0/arcsharp.dll"
    }
    elseif ($Experiment -ne "baseline") {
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
        elseif ($Experiment -in @("staging-stack", "staging-stack16")) {
            $io = Join-Path $copy "arc_io.inc"
            $source = [IO.File]::ReadAllText($io)
            $threshold = if ($Experiment -eq "staging-stack16") { 16384 } else { 65536 }
            $source = $source.Replace("unsigned char local[4096];", "unsigned char local[$threshold];")
            $source = $source.Replace("count <= 4096 ? local", "count <= $threshold ? local")
            [IO.File]::WriteAllText($io, $source)
        }
        elseif ($Experiment -eq "object-cache") {
            # One cached block per small size, per releasing thread.
            $source = [IO.File]::ReadAllText($runtime)
            $cache = @"
static _Thread_local void* g_small_cache[2];
static _Thread_local long long g_small_hits;
static _Atomic long long g_total_small_hits;

static int arc_small_index(intptr_t size) {
    return size == 32 ? 0 : size == 40 ? 1 : -1;
}

static void* arc_small_take(intptr_t size) {
    int index = arc_small_index(size);
    if (index < 0 || !g_small_cache[index]) return NULL;
    void* block = g_small_cache[index];
    g_small_cache[index] = NULL;
    memset(block, 0, (size_t)size);
    g_small_hits++;
    return block;
}

static void arc_small_return(ObjHeader* h) {
    int index = arc_small_index(h->type->instanceSize);
    if (index >= 0 && !g_small_cache[index]) {
        g_small_cache[index] = h;
        return;
    }
    free(h);
}

static void arc_small_cleanup(void) {
    for (int i = 0; i < 2; i++) {
        free(g_small_cache[i]);
        g_small_cache[i] = NULL;
    }
    atomic_fetch_add_explicit(&g_total_small_hits, g_small_hits, memory_order_relaxed);
    g_small_hits = 0;
}

static void arc_small_report(void) {
    arc_small_cleanup();
    fprintf(stderr, "[small-cache] hits=%lld\n",
        atomic_load_explicit(&g_total_small_hits, memory_order_relaxed));
}

"@
            $marker = "/* ---- accounting and verification (ARC_VERIFY builds only) ------------- */"
            if (-not $source.Contains($marker)) { throw "Runtime accounting section changed" }
            $source = $source.Replace("    free(h);", "    arc_small_return(h);")
            $source = $source.Replace($marker, $cache + [Environment]::NewLine + $marker)
            $source = $source.Replace("static void retire(ObjHeader* h) { free(h); }", "static void retire(ObjHeader* h) { arc_small_return(h); }")
            $source = $source.Replace('ObjHeader* h = (ObjHeader*)arc_zalloc((size_t)type->instanceSize, "an object");',
                'ObjHeader* h = checks_on() ? NULL : arc_small_take(type->instanceSize);' + [Environment]::NewLine +
                '    if (!h) h = (ObjHeader*)arc_zalloc((size_t)type->instanceSize, "an object");')
            $source = $source.Replace("static void arc_thread_cleanup(void) {", "static void arc_thread_cleanup(void) {" + [Environment]::NewLine + "    arc_small_cleanup();")
            $source = $source.Replace("void arc_report(void) {", "void arc_report(void) { arc_small_report();")
            [IO.File]::WriteAllText($runtime, $source)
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
    if ($Followup -and $Focus -eq "slots") {
        foreach ($layout in @("compact", "padded")) {
            $probe = Join-Path $work "$layout-probe.exe"
            $arguments = @("-O2", "-std=c11", "bench/slot_stripes.c", "-o", $probe)
            if ($layout -eq "padded") { $arguments += "-DPADDED" }
            & $Clang @arguments
            if ($LASTEXITCODE -ne 0) { throw "Stripe probe compilation failed" }
            foreach ($kind in 0..3) {
                foreach ($width in @(1, 4)) {
                    $rounds = 500000
                    $results = @(1..$Runs | ForEach-Object {
                        Measure-Case $probe $kind $rounds $width ($rounds * $width) $false
                    })
                    Write-Host ("stripe {0} kind={1} width={2} median_ms={3:F2} cpu_ms={4:F2} peak_MiB={5:F2}" -f
                        $layout, $kind, $width, (Median $results.Ms), (Median $results.CpuMs), (Median $results.PeakMiB))
                }
            }
        }
        return
    }
    if ($Followup) {
        $cases = @(
            @{ Name = "mixed"; Rounds = 300000; Size = 4096; Expected = 134999550000; Units = 600000; Focus = "allocations" },
            @{ Name = "mixed-reuse"; Rounds = 300000; Size = 4096; Expected = 134999550000; Units = 600000; Focus = "allocations" },
            @{ Name = "literal-ring"; Rounds = 500000; Size = 4096; Expected = 2500000; Units = 500000; Focus = "allocations" },
            @{ Name = "literal-ring-reuse"; Rounds = 500000; Size = 4096; Expected = 2500000; Units = 500000; Focus = "allocations" },
            @{ Name = "distinct"; Rounds = 100000; Size = 4096; Expected = 988890; Units = 100000; Focus = "allocations" },
            @{ Name = "mixed-parallel"; Rounds = 100000; Size = 1024; Expected = 59999400000; Units = 800000; Focus = "allocations" },
            @{ Name = "mixed-parallel-reuse"; Rounds = 100000; Size = 1024; Expected = 59999400000; Units = 800000; Focus = "allocations" },
            @{ Name = "literal-parallel"; Rounds = 100000; Size = 1024; Expected = 2000000; Units = 400000; Focus = "allocations" },
            @{ Name = "literal-parallel-reuse"; Rounds = 100000; Size = 1024; Expected = 2000000; Units = 400000; Focus = "allocations" },
            @{ Name = "completed"; Rounds = 1000000; Size = 1; Expected = 1000000; Units = 1000000; Focus = "tasks" },
            @{ Name = "pending"; Rounds = 2000; Size = 1; Expected = 14000; Units = 2000; Focus = "tasks" },
            @{ Name = "progress"; Rounds = 100; Size = 1; Expected = 100; Units = 100; Focus = "tasks" }
        )
        foreach ($size in @(1024, 4096, 4097, 16384, 16385, 65536, 65537, 262144)) {
            $rounds = [int][Math]::Ceiling(8388608 / $size)
            $cases += @{ Name = "binary-offset"; Rounds = $rounds; Size = $size; Expected = [long]$rounds * $size; Units = [long]$rounds * $size * 2; Focus = "staging" }
        }
    }
    if ($Followup -and $Focus -eq "staging" -and -not $StressOnly) {
        $stackObject = Join-Path $work "staging-stack.obj"
        & $Clang -O2 -fstack-usage -c $runtime -o $stackObject
        if ($LASTEXITCODE -ne 0) { throw "Stack usage probe failed" }
        Get-Content (Join-Path $work "staging-stack.su") |
            Select-String 'arc_io_read|arc_io_write' | Out-Host
    }
    Write-Host "Experiment: $Experiment"
    foreach ($mode in @("release", "verify")) {
        $base = Join-Path $work $mode
        $options = @($compiler, $(if ($Followup) { "bench/runtime_followup.cs" } else { "bench/runtime_costs.cs" }), "-o", $base,
            "--target", "windows", "--clang", $Clang, "--runtime", $runtime)
        if ($mode -eq "verify") { $options += "--verify" }
        if (-not $StressOnly) {
            & dotnet @options | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "Compilation failed" }
        }
        foreach ($case in $cases) {
            if ($StressOnly) { continue }
            if ($Followup -and $Focus -ne "all" -and $case.Focus -ne $Focus) { continue }
            if ($Experiment -in @("staging-stack", "staging-stack16") -and $case.Name -notin @("binary", "binary-offset")) { continue }
            if ($Experiment -eq "task-empty-poll" -and $case.Focus -ne "tasks") { continue }
            if ($Experiment -eq "object-cache" -and $case.Name -notin @("mixed", "mixed-parallel")) { continue }
            if ($Experiment -notin @("baseline", "staging-stack", "staging-stack16", "task-empty-poll", "object-cache") -and $case.Name -notin @("queue", "separate", "shared")) { continue }
            $results = @(1..$Runs | ForEach-Object {
                Measure-Case "$base.exe" $case.Name $case.Rounds $case.Size $case.Expected ($mode -eq "verify")
            })
            $ms = Median $results.Ms
            $peak = Median $results.PeakMiB
            $rate = $case.Units * 1000 / $ms
            $cpu = Median $results.CpuMs
            Write-Host ("{0} {1}/{2} median_ms={3:F2} peak_MiB={4:F2} units_per_sec={5:F0} cpu_ms={6:F2} {7}" -f
                $mode, $case.Name, $case.Size, $ms, $peak, $rate, $cpu, $results[0].Accounting)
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
        if ($Followup) {
            $contracts = Join-Path $work "$mode-contracts"
            $options[1] = "bench/runtime_contracts.cs"
            $options[3] = $contracts
            & dotnet @options | Out-Host
            if ($LASTEXITCODE -ne 0) { throw "Contract stress compilation failed" }
            $contractResults = @(1..$Runs | ForEach-Object {
                Measure-Case "$contracts.exe" "contracts" 100 1 42 ($mode -eq "verify")
            })
            Write-Host "$mode runtime contracts: $Runs passed $($contractResults[0].Accounting)"
            if ($mode -eq "verify") {
                $checked = Measure-Case "$contracts.exe" "contracts" 100 1 42 $true $true
                Write-Host "checking-mode runtime contracts: passed $($checked.Accounting)"
            }
        }
    }
}
finally {
    Pop-Location
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ($resolved -eq $work -and (Split-Path -Parent $resolved) -eq [IO.Path]::GetTempPath().TrimEnd([IO.Path]::DirectorySeparatorChar)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
