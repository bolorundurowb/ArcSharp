const steps = [
  { name: 'C# source', note: 'Subset of C# 12 + corelib' },
  { name: 'Roslyn', note: 'Binds against ArcSharp.References' },
  { name: 'Ownership tree', note: 'Lifetime pass: borrows, moves' },
  { name: 'LLVMSharp', note: 'In-process IR, -O2, native object' },
  { name: 'Native binary', note: 'Linked with arc_runtime.c' },
]

export function Pipeline() {
  return (
    <figure aria-label="Compilation pipeline">
      <ol className="flex flex-col gap-0 md:flex-row md:items-stretch">
        {steps.map((s, i) => (
          <li key={s.name} className="flex flex-1 flex-col md:flex-row md:items-stretch">
            <div className="flex-1 rounded-md border border-border bg-surface px-4 py-3">
              <p className="font-mono text-sm font-medium">{s.name}</p>
              <p className="text-sm text-muted">{s.note}</p>
            </div>
            {i < steps.length - 1 && (
              <span
                aria-hidden
                className="flex items-center justify-center py-1 text-accent md:px-1.5 md:py-0"
              >
                <span className="md:hidden">↓</span>
                <span className="hidden md:inline">→</span>
              </span>
            )}
          </li>
        ))}
      </ol>
      <figcaption className="mt-2 text-sm text-muted">
        End-to-end compilation from C# source to a native executable. See Architecture for object
        layout and ARC rules.
      </figcaption>
    </figure>
  )
}
