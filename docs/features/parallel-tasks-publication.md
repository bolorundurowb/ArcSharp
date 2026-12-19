# Parallel tasks: publication protocol (M17.1)

ArcSharp distinguishes thread-confined objects (which keep non-atomic reference
counts) from shared objects reachable across worker threads (which use
synchronised reference counting). This document specifies the publication
protocol implemented in M17 step 1.

## Representation

Every heap object keeps the existing 24-byte, three-slot header (`strong`,
`weak`, `TypeInfo*`). Bit 34 of the `weak` word (`ARC_FLAG_SHARED`) marks an
object as shared:

- Fresh allocations start confined (`ARC_FLAG_SHARED == 0`).
- Once `ARC_FLAG_SHARED` is set on an object, it is never cleared for the rest
  of that object's lifetime.

## Graph publication (`arc_publish`)

Before a worker thread can observe an object graph (a captured delegate, a
task, a task result, an exception, or a static root), the runtime calls
`arc_publish(root)`:

1. An iterative worklist traverses every object reachable from `root` without
   recursion, so deep graphs cannot overflow the stack.
2. Each unshared object sets `ARC_FLAG_SHARED` with `memory_order_release`
   before its children are queued. Cycles and existing aliases are visited at
   most once.
3. Traversal follows strong class fields (`ArcSlot` kind 1), inline struct
   fields (`ArcSlot` kind 2), weak fields (`ArcSlot` kind 3), reference arrays,
   struct arrays, delegate targets/chains, and live `WeakReference<T>` targets.
4. When the worklist drains, `arc_publish` issues an
   `atomic_thread_fence(memory_order_release)` so every promotion and every
   prior field initialisation happens-before the release store that hands the
   published pointer to a worker.

## Write barriers for later stores

After publication, storing a confined object into a shared container must never
expose an unshared object to another thread:

- **Class fields, arrays, `ref` aliases, and `WeakReference<T>.SetTarget`**:
  the emitter (and `arc_weakref_set`) calls `arc_publish_if_shared` or
  `arc_publish_struct_if_shared` before writing the slot. When the container is
  confined, the barrier performs a single relaxed load of `weak` and returns.
- **Static fields**: single-threaded programs that never start parallel work
  keep `g_parallel_active == 0` so static stores do not promote confined graphs.
  On the first parallel dispatch, `arc_publish_all_roots` sets
  `g_parallel_active = 1` and publishes all registered strong static roots
  before any worker runs; subsequent static stores publish their values first.

## Verification

Under `ARC_CHECK=1` (`--verify` builds), `arc_destroy` verifies that no shared
object still holds a reference to a confined object. `samples/m17_publication.cs`
exercises cycles, aliases, weak targets, arrays, struct fields, and post-
publication stores into shared fields, arrays, weak references, and statics
with `live=0`.
