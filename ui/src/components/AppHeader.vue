<script setup>
/**
 * 页面头部：品牌标识与 exe 图标同源（绿色拱桥 + 双端点），展示当前页标题与接口状态。
 * @author xiaogui
 * @since 2026-11-30 15:51:32
 */
defineProps({
  apiOk: { type: Boolean, default: false },
  lastUpdate: { type: String, default: '' },
  title: { type: String, default: '' },
  sub: { type: String, default: '跨机剪贴板桥 · 实时监控' }
})
</script>

<template>
  <header>
    <div class="brand">
      <svg viewBox="0 0 24 24" fill="none" aria-hidden="true">
        <path d="M7 10 Q12 3 17 10" stroke="#4ADE80" stroke-width="2" stroke-linecap="round" />
        <path d="M7 10 L9.5 7.5 M7 10 L9.5 12.5" stroke="#4ADE80" stroke-width="2" stroke-linecap="round" />
        <rect x="2.5" y="10" width="5" height="8" rx="1.2" fill="#38BDF8" />
        <rect x="16.5" y="10" width="5" height="8" rx="1.2" fill="#94A3B8" />
      </svg>
      <div>
        <h1>ClipBridge</h1>
        <div class="sub">{{ sub }}</div>
        <div class="page-title">{{ title }}</div>
      </div>
    </div>
    <div class="meta">
      <span><span class="dot" :class="apiOk ? 'on' : 'off'"></span>{{ apiOk ? '接口在线' : '接口异常' }}</span>
      <span>更新 {{ lastUpdate || '—' }}</span>
    </div>
  </header>
</template>

<style scoped>
header { display: flex; align-items: center; justify-content: space-between; gap: var(--space-md); flex-wrap: wrap; margin-bottom: var(--space-xl); }
.brand { display: flex; align-items: center; gap: 12px; }
.brand svg { width: 28px; height: 28px; flex: 0 0 auto; }
.page-title { font-family: var(--font-head); font-size: 13px; color: var(--color-secondary); letter-spacing: 1px; margin-top: 4px; }
.meta { display: flex; align-items: center; gap: var(--space-md); font-size: 13px; color: var(--color-muted-foreground); }
</style>
