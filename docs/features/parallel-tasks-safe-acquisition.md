# Parallel tasks: safe reference acquisition (M17.2)

M17 step 2 makes reference counting and mutable slot access safe across
threads for shared objects while keeping thread-confined objects on the
non-atomic fast path.

## Selective atomic reference counting

- **Confined objects (`ARC_FLAG_SHARED == 0`)**: `arc_retain`, `arc_release`,
  `arc_weak_retain`, `arc_weak_release`, and `arc_suppress_finalize` perform
  plain non-atomic integer operations with no lock or fence overhead.
- **Shared objects (`ARC_FLAG_SHARED != 0`)**:
  - `arc_retain` and `arc_weak_retain` use `atomic_fetch_add_explicit(..., memory_order_relaxed)`.
  - `arc_release` and `arc_weak_release` use `atomic_fetch_sub_explicit(..., memory_order_acq_rel)`
    so every prior access to the object happens-before the thread that observes
    the final decrement to zero and runs destruction.

## Coordinating shared slot loads and replacements

Reading a mutable reference field or array element while another thread
replaces it and drops the previous occupant's last reference is coordinated
through a 256-entry striped spinlock table (`g_slot_locks`, indexed by slot
address):

- **Shared load (`arc_load_strong_container`, `arc_load_strong_static`)**:
  acquires the slot's stripe lock, reads `*slot`, calls `arc_retain` on the
  value while holding the lock, and releases the lock. Confined containers skip
  the lock completely.
- **Shared replacement (`arc_assign_take_container`, `arc_assign_take_static`,
  `arc_store_weak_container`, `arc_store_weak_static`)**: publishes the new
  value before acquiring the lock, swaps `*slot` under the lock, releases the
  lock, and releases the displaced value *outside* the lock so finalisers and
  `__deinit` never execute while holding a slot lock.

## Weak promotion during destruction

`arc_load_weak` locks the weak slot's stripe and promotes a shared target with
an atomic compare-and-exchange loop on `strong`:

- Promotion fails immediately when `strong <= 0` or `strong >= ARC_FINALISE_BIAS`.
- During `run_finalisers`, the runtime sets `ARC_FLAG_FINALISING` and holds
  `strong` at `ARC_FINALISE_BIAS` (`1 << 48`) instead of `1`. This prevents
  an ABA race where a concurrent `arc_load_weak` could otherwise observe `1`
  during finalisation and promote a dying object.

## Lifetime pass and application synchronisation

- **Borrows and moves**: `LifetimeAnalysis` borrows only stable reads of
  stack-confined locals and parameters (`BoundLocal`, `BoundParam`). Field,
  array, and static reference reads always acquire an owned (`+1`) reference
  through `arc_load_strong_container` or `arc_load_strong_static`.
- **Compound mutations in application code**: ArcSharp guarantees memory safety
  (no use-after-free, no double release, no corrupted reference counts) on
  individual reference slot reads and writes. Application code that performs
  compound mutations (such as read-modify-write counters, check-then-act
  updates, or mutating shared collections like `List<T>` / `Dictionary<K, V>`)
  must still coordinate access across tasks or partition state per task and
  merge results after `await`.

## Verification

`samples/m17_safe_acquisition.cs` exercises shared field, array, and static
slot reads and replacements, live weak promotion, and rejection of weak
promotion during finalisation under `ARC_CHECK=1` with `live=0`.
