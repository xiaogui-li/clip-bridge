<script setup>
import StatusBadge from './StatusBadge.vue'

defineProps({
  senders: { type: Array, required: true },
  loaded: { type: Boolean, default: false }
})

function field(row, camel, pascal) {
  return row?.[camel] ?? row?.[pascal] ?? ''
}

function formatTime(value) {
  if (!value) return '—'
  const date = new Date(value)
  return isNaN(date) ? '—' : date.toLocaleTimeString('zh-CN', { hour12: false })
}
</script>

<template>
  <div v-if="!loaded" class="empty">正在加载状态…</div>
  <div v-else-if="senders.length === 0" class="empty">
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5" aria-hidden="true">
      <rect x="2" y="4" width="20" height="14" rx="2" /><path d="M8 21h8m-4-3v3" />
    </svg>
    <div>暂无发送端接入。启动云桌面发送端后将自动出现在此列表。</div>
  </div>
  <table v-else aria-label="发送端列表">
    <thead>
      <tr><th>机器名</th><th>来源 IP</th><th>发送端 ID</th><th>状态</th><th>最近心跳</th></tr>
    </thead>
    <tbody>
      <tr v-for="sender in senders" :key="field(sender, 'senderId', 'SenderId') || field(sender, 'machineName', 'MachineName')">
        <td>{{ field(sender, 'machineName', 'MachineName') || '—' }}</td>
        <td>{{ field(sender, 'remoteIp', 'RemoteIp') || '—' }}</td>
        <td>{{ field(sender, 'senderId', 'SenderId') || '—' }}</td>
        <td><StatusBadge :online="field(sender, 'isOnline', 'IsOnline') === true" /></td>
        <td>{{ formatTime(field(sender, 'lastSeenUtc', 'LastSeenUtc')) }}</td>
      </tr>
    </tbody>
  </table>
</template>

<style scoped>
table { width: 100%; border-collapse: collapse; font-size: 14px; }
th, td { text-align: left; padding: 12px 8px; border-bottom: 1px solid var(--color-border); }
th { font-family: var(--font-head); font-size: 11px; text-transform: uppercase; letter-spacing: 1px; color: var(--color-muted-foreground); font-weight: 500; }
td { font-family: var(--font-head); font-size: 13px; }
.empty { text-align: center; padding: 40px 16px; color: var(--color-muted-foreground); }
.empty svg { width: 40px; height: 40px; opacity: .5; margin-bottom: 12px; }
@media (max-width: 640px) { table { font-size: 12px; } th, td { padding: 8px 4px; } }
</style>
