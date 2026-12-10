export const basePath = process.env.NEXT_PUBLIC_BASE_PATH ?? ''

export const GITHUB_URL = 'https://github.com/bolorundurowb/ArcSharp'

export type NavItem = { href: string; label: string; badge?: string }
export type NavGroup = { title: string; items: NavItem[] }

export const nav: NavGroup[] = [
  {
    title: 'Getting started',
    items: [
      { href: '/', label: 'Overview' },
      { href: '/why-arcsharp/', label: 'Why ArcSharp' },
      { href: '/getting-started/', label: 'Getting started' },
      { href: '/projects-and-tooling/', label: 'Projects and tooling' },
    ],
  },
  {
    title: 'Core language & memory',
    items: [
      { href: '/language-reference/', label: 'Language reference' },
      { href: '/memory-model/', label: 'Memory model' },
      { href: '/core-library/', label: 'Core library and LINQ' },
    ],
  },
  {
    title: 'Advanced features',
    items: [
      { href: '/delegates-and-async/', label: 'Delegates, events and async' },
      { href: '/low-level-and-interop/', label: 'Spans, pointers and dynamic' },
    ],
  },
  {
    title: 'Reference & debugging',
    items: [
      { href: '/cli-reference/', label: 'Command-line reference' },
      { href: '/diagnostics/', label: 'Diagnostics' },
      { href: '/troubleshooting/', label: 'Troubleshooting' },
    ],
  },
  {
    title: 'Internals & status',
    items: [
      { href: '/architecture/', label: 'Architecture' },
      { href: '/verification/', label: 'Verification & benchmarks' },
      { href: '/roadmap/', label: 'Roadmap' },
    ],
  },
]

export const flatNav = nav.flatMap((g) => g.items)

export function withBase(path: string) {
  return `${basePath}${path}`
}
