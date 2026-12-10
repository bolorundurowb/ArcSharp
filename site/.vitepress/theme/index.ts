import DefaultTheme from 'vitepress/theme'
import type { Theme } from 'vitepress'
import Pipeline from './Pipeline.vue'
import './custom.css'

export default {
  extends: DefaultTheme,
  enhanceApp({ app }) {
    app.component('Pipeline', Pipeline)
  },
} satisfies Theme
