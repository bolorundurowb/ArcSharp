'use client'

import { useCallback, useEffect, useRef, useState } from 'react'
import { Search as SearchIcon } from 'lucide-react'
import { basePath } from '@/lib/site'

type Entry = { page: string; heading: string; href: string; text: string }

function score(e: Entry, terms: string[]) {
  const h = e.heading.toLowerCase()
  const p = e.page.toLowerCase()
  const t = e.text.toLowerCase()
  let s = 0
  for (const term of terms) {
    if (h.includes(term)) s += 5
    else if (p.includes(term)) s += 3
    else if (t.includes(term)) s += 1
    else return 0
  }
  return s
}

export function Search() {
  const dialog = useRef<HTMLDialogElement>(null)
  const input = useRef<HTMLInputElement>(null)
  const [index, setIndex] = useState<Entry[] | null>(null)
  const [query, setQuery] = useState('')

  const open = useCallback(() => {
    dialog.current?.showModal()
    input.current?.focus()
    if (!index) {
      fetch(`${basePath}/search-index.json`)
        .then((r) => r.json())
        .then(setIndex)
        .catch(() => setIndex([]))
    }
  }, [index])

  useEffect(() => {
    function onKey(e: KeyboardEvent) {
      if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault()
        open()
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [open])

  const terms = query.toLowerCase().split(/\s+/).filter(Boolean)
  const results =
    index && terms.length
      ? index
          .map((e) => ({ e, s: score(e, terms) }))
          .filter((r) => r.s > 0)
          .sort((a, b) => b.s - a.s)
          .slice(0, 8)
      : []

  return (
    <>
      <button
        type="button"
        onClick={open}
        aria-label="Search documentation"
        className="flex h-9 items-center gap-2 rounded-md border border-border px-3 text-sm text-muted hover:border-accent"
      >
        <SearchIcon className="size-4" />
        <span className="hidden sm:inline">Search</span>
        <kbd className="hidden rounded border border-border px-1.5 font-mono text-xs lg:inline">
          Ctrl K
        </kbd>
      </button>
      <dialog
        ref={dialog}
        aria-label="Search documentation"
        onClick={(e) => e.target === dialog.current && dialog.current?.close()}
        className="m-auto mt-[10vh] w-[min(40rem,calc(100vw-2rem))] rounded-lg border border-border bg-background p-0 text-foreground backdrop:bg-black/40"
      >
        <form method="dialog" className="border-b border-border p-3">
          <label htmlFor="search-input" className="sr-only">
            Search the documentation
          </label>
          <input
            id="search-input"
            ref={input}
            value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Search, for example ARC3100, ArcSharp.Sdk, WeakReference"
            autoComplete="off"
            className="w-full bg-transparent px-2 py-1.5 text-base outline-none"
          />
        </form>
        <div aria-live="polite" className="max-h-[60vh] overflow-y-auto p-2">
          {!terms.length && (
            <p className="p-3 text-sm text-muted">Type to search all documentation pages.</p>
          )}
          {terms.length > 0 && index && !results.length && (
            <p className="p-3 text-sm text-muted">No results for “{query}”.</p>
          )}
          <ul>
            {results.map(({ e }) => (
              <li key={e.href}>
                <a
                  href={`${basePath}${e.href}`}
                  onClick={() => dialog.current?.close()}
                  className="block rounded-md p-3 hover:bg-surface focus-visible:bg-surface"
                >
                  <span className="block text-xs text-muted">{e.page}</span>
                  <span className="block font-medium">{e.heading}</span>
                  <span className="line-clamp-2 text-sm text-muted">{e.text}</span>
                </a>
              </li>
            ))}
          </ul>
        </div>
      </dialog>
    </>
  )
}
