import Link from '@/components/plain-link'
import { GITHUB_URL, flatNav, withBase } from '@/lib/site'
import type { TocItem } from '@/lib/content'
import { SideNav } from './side-nav'
import { Search } from './search'
import { ThemeToggle } from './theme-toggle'
import { CopyEnhancer } from './copy-enhancer'

function Toc({ toc, inline = false }: { toc: TocItem[]; inline?: boolean }) {
  if (toc.length < 3) return null
  const list = (
    <ul className="flex flex-col gap-1.5 text-sm">
      {toc.map((t) => (
        <li key={t.id} className={t.depth === 3 ? 'pl-3' : ''}>
          <a href={`#${t.id}`} className="text-muted hover:text-accent">
            {t.text}
          </a>
        </li>
      ))}
    </ul>
  )
  if (inline) {
    return (
      <details className="rounded-md border border-border bg-surface px-4 py-2 xl:hidden">
        <summary className="cursor-pointer text-sm font-medium">On this page</summary>
        <nav aria-label="On this page" className="py-3">
          {list}
        </nav>
      </details>
    )
  }
  return (
    <nav aria-label="On this page" className="sticky top-20 hidden w-52 shrink-0 self-start xl:block">
      <p className="mb-3 text-xs font-semibold uppercase tracking-wider text-muted">
        On this page
      </p>
      {list}
    </nav>
  )
}

export function DocShell({
  children,
  toc = [],
  href,
}: {
  children: React.ReactNode
  toc?: TocItem[]
  href: string
}) {
  const idx = flatNav.findIndex((n) => n.href === href)
  const prev = idx > 0 ? flatNav[idx - 1] : null
  const next = idx >= 0 && idx < flatNav.length - 1 ? flatNav[idx + 1] : null

  return (
    <>
      <a href="#content" className="skip-link">
        Skip to content
      </a>
      <div className="flex min-h-screen">
        <aside className="sticky top-0 hidden h-screen w-72 shrink-0 flex-col overflow-y-auto border-r border-border bg-surface px-4 py-8 md:flex">
          <Link href="/" className="mb-8 flex items-center gap-3 px-3">
            {/* eslint-disable-next-line @next/next/no-img-element */}
            <img src={withBase('/logo-mark.svg')} alt="" width={36} height={36} />
            <span>
              <span className="block text-xl font-bold leading-tight">
                ArcSharp <span className="text-accent">Docs</span>
              </span>
              <span className="block text-xs text-muted">Proof of concept</span>
            </span>
          </Link>
          <SideNav />
        </aside>

        <div className="flex min-w-0 flex-1 flex-col">
          <header className="sticky top-0 z-30 border-b border-border bg-background/95 backdrop-blur">
            <div className="flex h-14 items-center justify-between gap-4 px-4 md:px-8">
              <Link href="/" className="flex items-center gap-2.5 font-semibold md:invisible">
                {/* eslint-disable-next-line @next/next/no-img-element */}
                <img src={withBase('/logo-mark.svg')} alt="" width={28} height={28} />
                <span>
                  ArcSharp <span className="text-accent">Docs</span>
                </span>
              </Link>
              <div className="flex items-center gap-2">
                <Link
                  href="/roadmap/"
                  className="hidden h-9 items-center rounded-md px-3 text-sm hover:text-accent sm:flex"
                >
                  Roadmap
                </Link>
                <a
                  href={GITHUB_URL}
                  rel="noopener noreferrer"
                  className="hidden h-9 items-center rounded-md px-3 text-sm hover:text-accent sm:flex"
                >
                  GitHub
                </a>
                <Search />
                <ThemeToggle />
              </div>
            </div>
          </header>

          <SideNav mobile />

          <div className="flex gap-10 px-4 md:px-10">
            <main id="content" className="min-w-0 flex-1 py-8 md:py-10">
              <div className="flex flex-col gap-6">
                <Toc toc={toc} inline />
                <div className="article" id="article">
                  {children}
                </div>
                {(prev || next) && (
                  <nav
                    aria-label="Previous and next pages"
                    className="mt-8 flex max-w-[44rem] justify-between gap-4 border-t border-border pt-6 text-sm"
                  >
                    {prev ? (
                      <Link href={prev.href} className="text-accent">
                        <span className="block text-muted">Previous</span>
                        {prev.label}
                      </Link>
                    ) : (
                      <span />
                    )}
                    {next && (
                      <Link href={next.href} className="text-right text-accent">
                        <span className="block text-muted">Next</span>
                        {next.label}
                      </Link>
                    )}
                  </nav>
                )}
              </div>
            </main>
            <Toc toc={toc} />
          </div>

          <footer className="mt-12 border-t border-border py-8 text-sm text-muted">
            <div className="px-4 md:px-10">
              ArcSharp is a proof of concept, licensed under the GNU Affero General Public Licence
              v3.0. Documentation drawn from the{' '}
              <a href={GITHUB_URL} className="underline" rel="noopener noreferrer">
                repository
              </a>
              .
            </div>
          </footer>
        </div>
      </div>
      <CopyEnhancer />
    </>
  )
}
