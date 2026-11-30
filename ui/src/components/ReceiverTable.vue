<script setup>
/**
 * 接收端列表组件：展示本机发送端所连接的接收端目标及其连接状态。
 * 数据来自 /api/status 的 receivers，字段同时兼容 camelCase 与 PascalCase。
 * @author xiaogui
 * @since 2026-11-30 15:23:00
 */
import StatusBadge from './StatusBadge.vue'

defineProps({
  receivers: { type: Array, required: true },
  loaded: { type: Boolean, default: false }
})

/**
 * 兼容大小写读取字段，避免后端序列化策略变化导致显示为空。
 * @author xiaogui
 * @since 2026-11-30 15:23:01
 */
function field(row, camel, pascal) {
  return row?.[camel] ?? row?.[pascal] ?? ''
}
</script>

<template>
  <div v-if="!loaded" class="empty">正在加载状态…</div>
  <div v-else-if="receivers.length === 0" class="empty">
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true">
      <rect x="2" y="4" width="20" height="14" rx="2" /><path d="M8 21h8m-4-3v3" />
    </svg>
    <div>暂无接收端目标。在下方配置接收端 IP 与密钥后即可连接。</div>
  </div>
  <table v-else aria-label="接收端列表">
    <thead>
      <tr><th>接收端地址</th><th>端口</th><th>状态</th><th>最近错误</th></tr>
    </thead>
    <tbody>
      <tr v-for="receiver in receivers" :key="field(receiver, 'receiverId', 'receiverId') || field(receiver, 'target', 'target')">
        <td>{{ field(receiver, 'host', 'host') || field(receiver, 'target', 'target') || '—' }}</td>
        <td>{{ field(receiver, 'port', 'port') || '—' }}</td>
        <td><StatusBadge :online="field(receiver, 'connected', 'connected') === true" /></td>
        <td class="error-cell">{{ field(receiver, 'lastError', 'lastError') || '—' }}</td>
      </tr>
    </tbody>
  </table>
</template>

<style scoped>
table { width: 100%; border-collapse: collapse; font-size: 14px; }
th, td { text-align: left; padding: 12px 8px; border-bottom: 1px solid var(--color-border); }
th { font-family: var(--font-head); font-size: 11px; text-transform: uppercase; letter-spacing: 1px; color: var(--color-muted-foreground); font-weight: 500; }
td { font-family: var(--font-head); font-size: 13px; }
.error-cell { color: #F87171; word-break: break-all; }
.empty { text-align: center; padding: 40px 16px; color: var(--color-muted-foreground); }
.empty svg { width: 40px; height: 40px; opacity: .5; margin-bottom: 12px; }
@media (max-width: 640px) { table { font-size: 12px; } th, td { padding: 8px 4px; } }
</style>
