'use client'

import Link from '@/components/plain-link'
import { usePathname } from 'next/navigation'
import {
  BookOpen,
  Boxes,
  Bug,
  Cpu,
  FileCode2,
  HelpCircle,
  Home,
  Layers,
  Lightbulb,
  ListChecks,
  Map,
  Package,
  Rocket,
  Terminal,
  Workflow,
  Zap,
  type LucideIcon,
} from 'lucide-react'
import { nav } from '@/lib/site'

const icons: Record<string, { icon: LucideIcon; tone: string }> = {
  '/': { icon: Home, tone: 'text-sky-500' },
  '/why-arcsharp/': { icon: Lightbulb, tone: 'text-amber-500' },
  '/getting-started/': { icon: Rocket, tone: 'text-sky-500' },
  '/projects-and-tooling/': { icon: Package, tone: 'text-indigo-500' },
  '/language-reference/': { icon: FileCode2, tone: 'text-cyan-500' },
  '/memory-model/': { icon: Cpu, tone: 'text-cyan-500' },
  '/core-library/': { icon: Boxes, tone: 'text-teal-500' },
  '/delegates-and-async/': { icon: Zap, tone: 'text-violet-500' },
  '/low-level-and-interop/': { icon: Layers, tone: 'text-orange-500' },
  '/cli-reference/': { icon: Terminal, tone: 'text-slate-500' },
  '/diagnostics/': { icon: Bug, tone: 'text-rose-500' },
  '/troubleshooting/': { icon: HelpCircle, tone: 'text-amber-500' },
  '/architecture/': { icon: Workflow, tone: 'text-sky-500' },
  '/verification/': { icon: ListChecks, tone: 'text-emerald-500' },
  '/roadmap/': { icon: Map, tone: 'text-emerald-500' },
}

function normalise(p: string) {
  return p === '/' ? '/' : p.replace(/\/?$/, '/')
}

export function SideNav({ mobile = false }: { mobile?: boolean }) {
  const pathname = normalise(usePathname() ?? '/')
  const current = nav.flatMap((g) => g.items).find((i) => i.href === pathname)

  const list = (
    <nav aria-label="Documentation" className="flex flex-col gap-6 text-sm">
      {nav.map((group) => (
        <div key={group.title}>
          <p className="mb-2 px-3 text-xs font-semibold uppercase tracking-wider text-accent/80">
            {group.title}
          </p>
          <ul className="flex flex-col gap-0.5">
            {group.items.map((item) => {
              const active = item.href === pathname
              const { icon: Icon, tone } = icons[item.href] ?? { icon: BookOpen, tone: 'text-muted' }
              return (
                <li key={item.href}>
                  <Link
                    href={item.href}
                    aria-current={active ? 'page' : undefined}
                    className={`flex items-center gap-3 rounded-md px-3 py-2 ${
                      active
                        ? 'bg-accent-soft font-semibold text-accent'
                        : 'text-muted hover:bg-accent-soft/60 hover:text-foreground'
                    }`}
                  >
                    <Icon aria-hidden className={`size-4 shrink-0 ${tone}`} />
                    <span className="flex-1">{item.label}</span>
                    {item.badge && <span className="badge badge-planned">{item.badge}</span>}
                  </Link>
                </li>
              )
            })}
          </ul>
        </div>
      ))}
    </nav>
  )

  if (!mobile) return list

  return (
    <details className="group border-b border-border bg-surface md:hidden">
      <summary className="flex cursor-pointer list-none items-center justify-between px-4 py-3 text-sm font-medium">
        <span>
          <span className="text-muted">Menu: </span>
          {current?.label ?? 'Documentation'}
        </span>
        <span aria-hidden className="text-muted group-open:rotate-180">
          ▾
        </span>
      </summary>
      <div className="px-2 pb-5 pt-2">{list}</div>
    </details>
  )
}
