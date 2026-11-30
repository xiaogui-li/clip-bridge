<script setup>
const props = defineProps({
  label: { type: String, required: true },
  tone: { type: String, default: 'normal' }
})
</script>

<template>
  <div class="stat">
    <div class="label">{{ label }}</div>
    <div class="value" :class="tone"><slot></slot></div>
  </div>
</template>

<style scoped>
.stat { background: var(--color-card); border: 1px solid var(--color-border); border-radius: 12px; padding: var(--space-lg); transition: border-color 200ms ease; }
.stat:hover { border-color: var(--color-primary); }
.label { font-size: 12px; color: var(--color-muted-foreground); text-transform: uppercase; letter-spacing: 1px; }
.value { font-family: var(--font-head); font-size: 30px; font-weight: 500; margin-top: 8px; }
.value.good { color: var(--color-secondary); }
.value.bad { color: var(--color-accent); }
.value.warn { color: #FBBF24; }
.value.small { font-size: 18px; margin-top: 12px; }
</style>
