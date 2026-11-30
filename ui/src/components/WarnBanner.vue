<script setup>
defineProps({ show: { type: Boolean, default: false } })
</script>

<template>
  <div v-if="show" class="warn" role="alert">
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
      <path d="M12 9v4m0 4h.01M10.29 3.86 1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z" />
    </svg>
    <div>
      未检测到在线发送端。请检查云桌面发送端是否运行，以及本机<strong>接收端</strong>是否已启动（监听 <code>47831</code>）。
    </div>
  </div>
</template>

<style scoped>
.warn { display: flex; gap: 12px; align-items: flex-start; background: #DC262615; border: 1px solid #DC262655; border-radius: 12px; padding: var(--space-md) var(--space-lg); color: #FCA5A5; margin-bottom: var(--space-lg); font-size: 14px; }
.warn svg { flex: 0 0 auto; width: 20px; height: 20px; margin-top: 2px; }
.warn code { font-family: var(--font-head); background: #0006; padding: 2px 6px; border-radius: 4px; }
</style>
