<script setup>
/**
 * 通用服务开关：接收端与发送端共用，展示运行状态并触发启停。
 * 通过 label / detail / connected 区分不同服务的附加信息。
 */
defineProps({
  label: { type: String, required: true },
  running: { type: Boolean, default: false },
  loading: { type: Boolean, default: false },
  connected: { type: Boolean, default: false },
  detail: { type: String, default: '' },
  tone: { type: String, default: 'default' }
})
const emit = defineEmits(['start', 'stop'])
</script>

<template>
  <div class="toggle" :class="`tone-${tone}`">
    <div class="info">
      <div class="state">
        <span class="dot" :class="running ? 'on' : 'off'"></span>
        {{ label }}：{{ running ? '运行中' : '已停止' }}
      </div>
      <div v-if="detail" class="detail">{{ detail }}</div>
    </div>
    <button v-if="!running" class="btn start" :disabled="loading" @click="emit('start')">
      {{ loading ? '启动中…' : '启动' }}
    </button>
    <button v-else class="btn stop" :disabled="loading" @click="emit('stop')">
      {{ loading ? '停止中…' : '停止' }}
    </button>
  </div>
</template>

<style scoped>
.toggle { display: flex; align-items: center; justify-content: space-between; gap: var(--space-md); background: var(--color-card); border: 1px solid var(--color-border); border-radius: 12px; padding: var(--space-md) var(--space-lg); flex-wrap: wrap; }
.state { font-family: var(--font-head); font-size: 14px; color: var(--color-foreground); }
.dot { display: inline-block; width: 9px; height: 9px; border-radius: 50%; margin-right: 8px; vertical-align: middle; }
.dot.on { background: #4ADE80; box-shadow: 0 0 8px #4ADE8088; }
.dot.off { background: #64748B; }
.detail { font-family: var(--font-head); font-size: 11px; color: var(--color-muted); margin-top: 6px; }
.tone-send.running .dot.on { background: #60A5FA; }
.btn { padding: 8px 18px; border-radius: 8px; font-size: 13px; transition: all 200ms ease; }
.btn.start { background: var(--color-primary); color: #000; border: 1px solid var(--color-primary); }
.btn.start:hover { background: var(--color-secondary); }
.btn.stop { background: transparent; color: #F87171; border: 1px solid var(--color-accent); }
.btn.stop:hover { background: #DC262622; }
.btn:disabled { opacity: .5; cursor: not-allowed; }
</style>
