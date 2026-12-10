'use client'

import { useEffect } from 'react'

export function CopyEnhancer() {
  useEffect(() => {
    const buttons = document.querySelectorAll<HTMLButtonElement>('[data-copy]')
    const handlers: [HTMLButtonElement, () => void][] = []
    buttons.forEach((btn) => {
      btn.hidden = false
      const code = btn.closest('.codeblock')?.querySelector('code')
      if (!code) return
      const onClick = async () => {
        try {
          await navigator.clipboard.writeText(code.textContent ?? '')
          btn.textContent = 'Copied'
        } catch {
          btn.textContent = 'Copy failed'
        }
        setTimeout(() => (btn.textContent = 'Copy'), 1800)
      }
      btn.addEventListener('click', onClick)
      handlers.push([btn, onClick])
    })
    return () => handlers.forEach(([b, h]) => b.removeEventListener('click', h))
  }, [])
  return null
}
