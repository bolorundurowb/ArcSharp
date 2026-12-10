import fs from 'node:fs'
import path from 'node:path'
import GithubSlugger from 'github-slugger'
import { Marked, Renderer, type Tokens } from 'marked'
import { basePath } from './site'

const CONTENT_DIR = path.join(process.cwd(), 'content')

export type TocItem = { id: string; text: string; depth: number }
export type SearchEntry = {
  page: string
  title: string
  heading: string
  href: string
  text: string
}
export type Doc = {
  slug: string
  title: string
  description: string
  html: string
  toc: TocItem[]
  search: SearchEntry[]
}

function escapeHtml(s: string) {
  return s
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
}

function parseFrontmatter(raw: string) {
  const normalised = raw.replace(/\r\n/g, '\n')
  const match = normalised.match(/^---\n([\s\S]*?)\n---\n/)
  const meta: Record<string, string> = {}
  if (!match) return { meta, body: normalised }
  for (const line of match[1].split('\n')) {
    const i = line.indexOf(':')
    if (i > 0) meta[line.slice(0, i).trim()] = line.slice(i + 1).trim()
  }
  return { meta, body: normalised.slice(match[0].length) }
}

const BADGES: Record<string, string> = {
  Landed: 'landed',
  Complete: 'landed',
  Planned: 'planned',
  'In progress': 'progress',
}

function stripMarkdown(s: string) {
  return s
    .replace(/```[\s\S]*?```/g, ' ')
    .replace(/\[([^\]]+)\]\([^)]*\)/g, '$1')
    .replace(/[`*_>#|]/g, '')
    .replace(/\s+/g, ' ')
    .trim()
}

export function listSlugs() {
  return fs
    .readdirSync(CONTENT_DIR)
    .filter((f) => f.endsWith('.md'))
    .map((f) => f.replace(/\.md$/, ''))
}

export function loadDoc(slug: string): Doc {
  const raw = fs.readFileSync(path.join(CONTENT_DIR, `${slug}.md`), 'utf8')
  const { meta, body } = parseFrontmatter(raw)
  const slugger = new GithubSlugger()
  const toc: TocItem[] = []
  const baseRenderer = new Renderer()

  const marked = new Marked({
    gfm: true,
    renderer: {
      heading(token: Tokens.Heading) {
        const text = this.parser.parseInline(token.tokens)
        const id = slugger.slug(token.text.replace(/`/g, ''))
        if (token.depth === 2 || token.depth === 3) {
          toc.push({ id, text: token.text.replace(/`/g, ''), depth: token.depth })
        }
        const anchor =
          token.depth > 1
            ? `<a class="anchor" href="#${id}" aria-label="Link to this section">#</a>`
            : ''
        return `<h${token.depth} id="${id}">${text}${anchor}</h${token.depth}>\n`
      },
      code(token: Tokens.Code) {
        const [lang = '', ...rest] = (token.lang ?? '').split(/\s+/)
        const label = rest.join(' ') || (lang && lang !== 'arc-output' ? lang : '')
        let inner: string
        if (lang === 'arc-output') {
          inner = token.text
            .split('\n')
            .map((line) =>
              line.startsWith('[arc]')
                ? `<span class="line-arc">${escapeHtml(line)}</span>`
                : `<span class="line-out">${escapeHtml(line)}</span>`,
            )
            .join('\n')
        } else {
          inner = escapeHtml(token.text)
        }
        return `<figure class="codeblock" data-kind="${escapeHtml(lang || 'text')}">
<figcaption><span class="codeblock-label">${escapeHtml(label)}</span><button type="button" class="copy-btn" data-copy hidden>Copy</button></figcaption>
<pre tabindex="0"><code>${inner}</code></pre></figure>\n`
      },
      table(token: Tokens.Table) {
        const html = baseRenderer.table.call(this, token)
        return `<div class="table-wrap" role="region" aria-label="Scrollable table" tabindex="0">${html}</div>\n`
      },
      blockquote(token: Tokens.Blockquote) {
        const inner = this.parser.parse(token.tokens)
        const m = inner.match(/^<p>\[!(NOTE|WARNING|PLANNED)\]\s*/)
        if (!m) return `<blockquote>${inner}</blockquote>\n`
        const kind = m[1].toLowerCase()
        const title = { note: 'Note', warning: 'Caution', planned: 'Planned' }[kind]
        return `<aside class="callout callout-${kind}"><p class="callout-title">${title}</p>${inner.replace(m[0], '<p>')}</aside>\n`
      },
      link(token: Tokens.Link) {
        const text = this.parser.parseInline(token.tokens)
        const href = token.href
        const title = token.title ? ` title="${escapeHtml(token.title)}"` : ''
        if (/^https?:\/\//.test(href)) {
          return `<a href="${escapeHtml(href)}"${title} rel="noopener noreferrer">${text}</a>`
        }
        const resolved = href.startsWith('/') ? `${basePath}${href}` : href
        return `<a href="${escapeHtml(resolved)}"${title}>${text}</a>`
      },
    },
  })

  let html = marked.parse(body) as string
  html = html.replace(/<td>(Landed|Complete|Planned|In progress)<\/td>/g, (_, s: string) => {
    return `<td><span class="badge badge-${BADGES[s]}">${s}</span></td>`
  })

  const href = slug === 'index' ? '/' : `/${slug}/`
  const title = meta.title ?? slug
  const search: SearchEntry[] = []
  let current = { heading: title, id: '', text: '' }
  const flush = () => {
    if (current.text.trim() || current.id) {
      search.push({
        page: title,
        title,
        heading: current.heading,
        href: current.id ? `${href}#${current.id}` : href,
        text: stripMarkdown(current.text).slice(0, 600),
      })
    }
  }
  const searchSlugger = new GithubSlugger()
  for (const t of new Marked().lexer(body)) {
    if (t.type === 'heading' && (t.depth === 2 || t.depth === 3)) {
      flush()
      current = {
        heading: t.text.replace(/`/g, ''),
        id: searchSlugger.slug(t.text.replace(/`/g, '')),
        text: '',
      }
    } else if (t.type === 'heading') {
      searchSlugger.slug(t.text.replace(/`/g, ''))
    } else if ('raw' in t) {
      current.text += ' ' + t.raw
    }
  }
  flush()

  return { slug, title, description: meta.description ?? '', html, toc, search }
}

export function buildSearchIndex(): SearchEntry[] {
  return listSlugs().flatMap((s) => loadDoc(s).search)
}
