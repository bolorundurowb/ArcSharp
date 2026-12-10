import type { AnchorHTMLAttributes } from 'react'
import { basePath } from '@/lib/site'

// Full-page navigation: every doc page is static HTML, so client-side routing adds nothing
// and fails when RSC payload requests are blocked or proxied.
export default function PlainLink({
  href,
  ...props
}: AnchorHTMLAttributes<HTMLAnchorElement> & { href: string }) {
  const isInternal = href.startsWith('/')
  return <a href={isInternal ? `${basePath}${href}` : href} {...props} />
}
