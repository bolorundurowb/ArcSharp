---
name: arcsharp-memory
description: Analyse ArcSharp application reference lifetimes, strong cycles, weak references, finalisation, leaks, and ARC verification output. Use when designing ownership, investigating ARC3100, or comparing ArcSharp memory behaviour with .NET.
---

# ArcSharp memory behaviour

Use the [memory model](https://bolorundurowb.github.io/ArcSharp/memory-model/) and [language reference](https://bolorundurowb.github.io/ArcSharp/language-reference/) for the installed release (docs/memory-model.md and docs/language-reference.md in the repository).

## Review lifetimes

- Strong references in locals, parameters, fields, arrays, structs and delegate targets can keep objects alive. Reference-containing structs copy their references with the value.
- Locals can retain objects until method exit, including locals declared inside nested blocks. Assignment releases the previous value; destruction releases fields and array entries. The compiler can borrow or move a reference when it proves the lifetime.
- Last strong release triggers deterministic destruction and user finalisers on the releasing thread. Finalisers run derived before base. Resurrection is forbidden and aborts the process. Using ensures Dispose() runs when leaving its scope, including exception paths.
- Strong cycles leak. Trace ownership through fields, collections, closure captures and event subscriptions, including through structs. ARC3100 is a warning for visible cycles; its absence does not establish that a graph is acyclic. Choose a non-owning edge using standard WeakReference<T> or remove the edge explicitly when appropriate (such as unsubscribing an event handler).
- Access weak targets with TryGetTarget(out T target) and handle the false case. Keep the acquired strong reference for the use. Only use weak links where the application allows the target to die.
- GC.Collect and GC.WaitForPendingFinalizers do not reclaim cycles. GC.SuppressFinalize has a supported purpose; consult the memory model before using finalisation APIs.
- Tasks may share references across threads. ARC protects reference acquisition and release through the runtime's publication protocol; application-level data races still require supported synchronisation. Consult the release's documented parallel task and Interlocked APIs.

## Verify behaviour

1. Construct a minimal reproducer with observable output proving the expected lifetime or behaviour. Exercise relevant exception and failure paths as well as successful paths.
2. Build with the CLI's --verify or SDK's -p:ArcSharpVerify=true. Capture stdout, stderr and exit status separately if possible.
3. Interpret [arc] alloc=A dead=D freed=F live=L. Normally expect live=0 after Main exits for a fully reclaimed program. Dead counts destroyed objects and freed counts reclaimed allocations; retained weak handles can delay freeing. Compare all counters and output when diagnosing a change. An intentional strong cycle can leave objects live.
4. Set ARC_LEAKS=1 for a verification build to report allocation stacks for survivors. ARC_STATS=1 reports retain and release operations. Inspect --dump-ownership and --emit-llvm if investigating compiler behaviour from source.
5. Fix the ownership graph or supported code path and repeat the same native run. Correct output and balanced accounting are both important.

See [Troubleshooting](https://bolorundurowb.github.io/ArcSharp/troubleshooting/) for common failures and [Diagnostics](https://bolorundurowb.github.io/ArcSharp/diagnostics/) for error codes. Ordinary .NET runs use tracing GC and can produce different finalisation timing. Report verification results only for runs actually performed.
