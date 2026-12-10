import type { Metadata } from 'next'
import { notFound } from 'next/navigation'
import { DocShell } from '@/components/doc-shell'
import { listSlugs, loadDoc } from '@/lib/content'

export const dynamicParams = false

export function generateStaticParams() {
  return listSlugs()
    .filter((s) => s !== 'index')
    .map((slug) => ({ slug }))
}

export async function generateMetadata({
  params,
}: {
  params: Promise<{ slug: string }>
}): Promise<Metadata> {
  const { slug } = await params
  if (!listSlugs().includes(slug)) return {}
  const doc = loadDoc(slug)
  return { title: doc.title, description: doc.description }
}

export default async function DocPage({ params }: { params: Promise<{ slug: string }> }) {
  const { slug } = await params
  if (!listSlugs().includes(slug)) notFound()
  const doc = loadDoc(slug)
  return (
    <DocShell toc={doc.toc} href={`/${slug}/`}>
      <div dangerouslySetInnerHTML={{ __html: doc.html }} className="[&>*+*]:mt-[1.1rem]" />
    </DocShell>
  )
}
