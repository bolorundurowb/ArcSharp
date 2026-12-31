<script setup lang="ts">
import { computed, ref } from 'vue'

const metrics = [
  { key: 'elapsed', label: 'Elapsed time', unit: 'ms' },
  { key: 'workingSet', label: 'Peak working set', unit: 'MiB' },
  { key: 'commit', label: 'Peak private commit', unit: 'MiB' },
] as const

type Metric = typeof metrics[number]
const selected = ref<Metric>(metrics[0])
const runtimes = [
  { label: 'ArcSharp release', colour: 'release' },
  { label: 'ArcSharp verify', colour: 'verify' },
  { label: '.NET 11', colour: 'dotnet' },
]

// Five-run medians from tools/compare-gc.ps1 -Runs 5 -Mode Both, e7724d1, 31 Dec 2026.
const workloads = [
  {
    name: 'Baseline', description: 'Startup and exit',
    elapsed: [19.8, 20.4, 59.6], workingSet: [3.8, 3.8, 22.9], commit: [0.6, 0.6, 6.3],
  },
  {
    name: 'Retained', description: '400,000 nodes held until exit',
    elapsed: [52.7, 88.8, 73.9], workingSet: [25.0, 25.1, 35.2], commit: [23.4, 23.4, 18.7],
  },
  {
    name: 'Churn', description: 'Retained nodes plus five replacement batches',
    elapsed: [118.7, 235.3, 107.0], workingSet: [35.8, 35.8, 60.8], commit: [34.8, 34.8, 44.2],
  },
]
const maximum = computed(() => Math.max(...workloads.flatMap(workload => workload[selected.value.key])))
</script>

<template>
  <figure class="benchmark-comparison" aria-label="Benchmark comparison">
    <div class="metric-picker" role="group" aria-label="Benchmark metric">
      <button v-for="metric in metrics" :key="metric.key" type="button"
        :aria-pressed="selected.key === metric.key" @click="selected = metric">
        {{ metric.label }}
      </button>
    </div>
    <p class="chart-caption" aria-live="polite">{{ selected.label }} ({{ selected.unit }}) · lower is better · shared zero-based scale</p>
    <div class="benchmark-groups">
      <section v-for="workload in workloads" :key="workload.name" class="benchmark-group"
        :aria-label="workload.name">
        <div class="group-name">{{ workload.name }}</div>
        <div class="group-description">{{ workload.description }}</div>
        <div v-for="(runtime, index) in runtimes" :key="runtime.colour" class="benchmark-row">
          <span class="runtime-name">{{ runtime.label }}</span>
          <div class="bar-track" aria-hidden="true">
            <div class="bar-fill" :class="runtime.colour"
              :style="{ width: `${100 * workload[selected.key][index] / maximum}%` }"></div>
          </div>
          <span class="metric-value">{{ workload[selected.key][index].toFixed(1) }} {{ selected.unit }}</span>
        </div>
      </section>
    </div>
    <figcaption>Windows x64, 31 December 2026 (e7724d1). Five measured launches per workload and runtime, after two warm-ups.</figcaption>
    <details class="benchmark-data">
      <summary>View all median values</summary>
      <div class="benchmark-table-wrapper">
        <table>
          <thead><tr><th>Workload</th><th>Runtime</th><th>Time (ms)</th><th>Working set (MiB)</th><th>Private commit (MiB)</th></tr></thead>
          <tbody>
            <template v-for="workload in workloads" :key="workload.name">
              <tr v-for="(runtime, index) in runtimes" :key="runtime.colour">
                <td>{{ workload.name }}</td><td>{{ runtime.label }}</td>
                <td>{{ workload.elapsed[index].toFixed(1) }}</td>
                <td>{{ workload.workingSet[index].toFixed(1) }}</td>
                <td>{{ workload.commit[index].toFixed(1) }}</td>
              </tr>
            </template>
          </tbody>
        </table>
      </div>
    </details>
  </figure>
</template>

<style scoped>
.benchmark-comparison { margin: 1.5rem 0; }
.metric-picker { display: flex; flex-wrap: wrap; gap: 0.5rem; }
.metric-picker button {
  border: 1px solid var(--vp-c-divider);
  border-radius: 6px;
  padding: 0.4rem 0.75rem;
  background: var(--vp-c-bg-soft);
  font-size: 0.85rem;
  font-weight: 600;
}
.metric-picker button[aria-pressed='true'] {
  color: var(--vp-c-brand-1);
  background: var(--vp-c-brand-soft);
  border-color: var(--vp-c-brand-1);
}
.metric-picker button:focus-visible, summary:focus-visible {
  outline: 2px solid var(--vp-c-brand-1);
  outline-offset: 3px;
}
.chart-caption, figcaption, .group-description {
  color: var(--vp-c-text-2);
  font-size: 0.85rem;
  line-height: 1.4;
}
.chart-caption { margin: 0.75rem 0; }
.benchmark-groups { border: 1px solid var(--vp-c-divider); border-radius: 8px; }
.benchmark-group { padding: 0.8rem 1rem 1rem; }
.benchmark-group + .benchmark-group { border-top: 1px solid var(--vp-c-divider); }
.group-name { font-weight: 600; }
.group-description { margin: 0.15rem 0 0.65rem; }
.benchmark-row {
  display: grid;
  grid-template-columns: 8.5rem minmax(0, 1fr) 5.5rem;
  align-items: center;
  gap: 0.6rem;
  margin-top: 0.45rem;
  font-size: 0.82rem;
  line-height: 1.3;
}
.bar-track { height: 1rem; background: var(--vp-c-bg-soft); border-radius: 3px; }
.bar-fill { height: 100%; border-radius: 3px; }
.release { background: #16836e; }
.verify { background: var(--vp-c-brand-1); }
.dotnet { background: #9b86cb; }
.metric-value { font-variant-numeric: tabular-nums; text-align: right; white-space: nowrap; }
figcaption { margin-top: 0.7rem; }
.benchmark-data { margin-top: 1rem; }
.benchmark-data summary { cursor: pointer; font-weight: 600; }
.benchmark-table-wrapper { overflow-x: auto; }
.benchmark-table-wrapper table { font-size: 0.85rem; }
@media (max-width: 480px) {
  .benchmark-group { padding: 0.75rem; }
  .benchmark-row { grid-template-columns: 6.6rem minmax(0, 1fr) 4.5rem; gap: 0.4rem; font-size: 0.74rem; }
}
</style>
