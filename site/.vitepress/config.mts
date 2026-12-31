import { defineConfig } from 'vitepress'

const base = process.env.GITHUB_PAGES ? '/ArcSharp/' : '/'

export default defineConfig({
  srcDir: 'content',
  base,
  title: 'ArcSharp',
  description: 'C# 12 to native executables with automatic reference counting and an LLVM backend.',
  cleanUrls: true,

  head: [
    ['link', { rel: 'icon', type: 'image/svg+xml', href: `${base}logo-mark.svg` }],
  ],

  markdown: {
    languageAlias: {
      'arc-output': 'log',
    },
  },

  themeConfig: {
    logo: '/logo-mark.svg',

    nav: [
      { text: 'Getting started', link: '/getting-started' },
      { text: 'Language reference', link: '/language-reference' },
      { text: 'Reference', items: [{ text: 'CLI', link: '/cli-reference' }, { text: 'Diagnostics', link: '/diagnostics' }, { text: 'Architecture', link: '/architecture' }, { text: 'Verification', link: '/verification' }, { text: 'Roadmap', link: '/roadmap' }] },
      { text: 'Download', link: 'https://github.com/bolorundurowb/ArcSharp/releases' },
    ],

    sidebar: [
      {
        text: 'Getting started',
        items: [
          { text: 'Overview', link: '/' },
          { text: 'Why ArcSharp', link: '/why-arcsharp' },
          { text: 'Getting started', link: '/getting-started' },
          { text: 'Projects and tooling', link: '/projects-and-tooling' },
        ],
      },
      {
        text: 'Core language & memory',
        items: [
          { text: 'Language reference', link: '/language-reference' },
          { text: 'Memory model', link: '/memory-model' },
          { text: 'Core library and LINQ', link: '/core-library' },
        ],
      },
      {
        text: 'Advanced features',
        items: [
          { text: 'Delegates, events and async', link: '/delegates-and-async' },
          { text: 'Spans, pointers and dynamic', link: '/low-level-and-interop' },
        ],
      },
      {
        text: 'Reference & debugging',
        items: [
          { text: 'Command-line reference', link: '/cli-reference' },
          { text: 'Diagnostics', link: '/diagnostics' },
          { text: 'Troubleshooting', link: '/troubleshooting' },
        ],
      },
      {
        text: 'Internals & status',
        items: [
          { text: 'Architecture', link: '/architecture' },
          { text: 'Verification & benchmarks', link: '/verification' },
          { text: 'Runtime cost investigation', link: '/runtime-costs' },
          { text: 'Runtime optimisation follow-ups', link: '/runtime-cost-followups' },
          { text: 'Roadmap', link: '/roadmap' },
        ],
      },
    ],

    socialLinks: [
      { icon: 'github', link: 'https://github.com/bolorundurowb/ArcSharp' },
    ],

    search: {
      provider: 'local',
    },

    outline: {
      level: [2, 3],
    },

    editLink: {
      pattern: 'https://github.com/bolorundurowb/ArcSharp/edit/master/site/content/:path',
      text: 'Edit this page on GitHub',
    },
  },
})
