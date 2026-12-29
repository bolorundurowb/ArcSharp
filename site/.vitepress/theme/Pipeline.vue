<script setup lang="ts">
import { withBase } from 'vitepress'
const steps = [
  { name: 'C# source', note: 'Subset of C# 12 + corelib' },
  { name: 'Roslyn', note: 'Binds against ArcSharp.References' },
  { name: 'Ownership tree', note: 'Lifetime pass: borrows, moves' },
  { name: 'LLVMSharp', note: 'In-process IR, -O2, native object' },
  { name: 'Native binary', note: 'Linked with arc_runtime.c' },
]
</script>

<template>
  <figure class="arc-pipeline" aria-label="Compilation pipeline">
    <ol class="arc-pipeline-list">
      <li v-for="(step, i) in steps" :key="step.name" class="arc-pipeline-item">
        <div class="arc-pipeline-box">
          <div class="arc-pipeline-name">{{ step.name }}</div>
          <div class="arc-pipeline-note">{{ step.note }}</div>
        </div>
        <span v-if="i < steps.length - 1" class="arc-pipeline-arrow" aria-hidden="true">
          <span class="arrow-down">↓</span>
          <span class="arrow-right">→</span>
        </span>
      </li>
    </ol>
    <figcaption class="arc-pipeline-caption">
      End-to-end compilation from C# source to a native executable. See
      <a :href="withBase('/architecture')">Architecture</a> for object layout and ARC rules.
    </figcaption>
  </figure>
</template>

<style scoped>
.arc-pipeline {
  margin: 1.5rem 0;
}

.arc-pipeline-list {
  display: flex;
  flex-direction: column;
  gap: 0;
  list-style: none;
  padding: 0;
  margin: 0;
}

.arc-pipeline-item {
  display: flex;
  flex: 1;
  flex-direction: column;
  margin: 0;
}

.arc-pipeline-box {
  flex: 1;
  border: 1px solid var(--vp-c-divider);
  border-radius: 6px;
  background: var(--vp-c-bg-soft);
  padding: 0.75rem 0.9rem;
}

.arc-pipeline-name {
  font-family: var(--vp-font-family-mono);
  font-size: 0.85rem;
  font-weight: 600;
  color: var(--vp-c-text-1);
}

.arc-pipeline-note {
  font-size: 0.82rem;
  line-height: 1.4;
  color: var(--vp-c-text-2);
  margin-top: 0.2rem;
}

.arc-pipeline-arrow {
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 0.25rem 0;
  color: var(--vp-c-brand-1);
  font-weight: 600;
}

.arrow-right {
  display: none;
}

.arc-pipeline-caption {
  margin-top: 0.6rem;
  font-size: 0.85rem;
  color: var(--vp-c-text-2);
}

@media (min-width: 768px) {
  .arc-pipeline-list {
    flex-direction: row;
    align-items: stretch;
  }

  .arc-pipeline-item {
    flex-direction: row;
    align-items: stretch;
  }

  .arc-pipeline-arrow {
    padding: 0 0.35rem;
  }

  .arrow-down {
    display: none;
  }

  .arrow-right {
    display: inline;
  }
}
</style>
