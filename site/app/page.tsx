import Link from '@/components/plain-link'
import { DocShell } from '@/components/doc-shell'
import { Pipeline } from '@/components/pipeline'
import { loadDoc } from '@/lib/content'
import { GITHUB_URL } from '@/lib/site'

export default function Home() {
  const doc = loadDoc('index')
  return (
    <DocShell href="/" toc={doc.toc}>
      <header className="max-w-2xl">
        <p className="font-mono text-sm text-accent">Proof of concept</p>
        <h1 className="mt-2">ArcSharp</h1>
        <p className="mt-4 text-xl text-muted text-pretty">
          Native C# without a garbage collector. ArcSharp compiles a subset of C# 12 to native
          executables for Windows x64, Linux x64, Linux ARM64 and macOS ARM64 using LLVM,
          reference-counting every object and destroying it at its last strong release.
        </p>
        <div className="mt-6 flex flex-wrap gap-3 text-sm font-medium">
          <Link
            href="/getting-started/"
            className="rounded-md bg-accent px-4 py-2.5 text-accent-foreground !no-underline !text-accent-foreground"
          >
            Getting started
          </Link>
          <Link
            href="/projects-and-tooling/"
            className="rounded-md border border-border px-4 py-2.5 !no-underline !text-foreground hover:border-accent"
          >
            Projects &amp; SDK
          </Link>
          <a
            href={GITHUB_URL}
            rel="noopener noreferrer"
            className="rounded-md border border-border px-4 py-2.5 !no-underline !text-foreground hover:border-accent"
          >
            GitHub
          </a>
        </div>
      </header>

      <section className="mt-12" aria-labelledby="pipeline-heading">
        <h2 id="pipeline-heading" className="!mt-0 !border-0 !pt-0">
          How it fits together
        </h2>
        <div className="mt-4">
          <Pipeline />
        </div>
      </section>

      <div dangerouslySetInnerHTML={{ __html: doc.html }} className="[&>*+*]:mt-[1.1rem]" />
    </DocShell>
  )
}
