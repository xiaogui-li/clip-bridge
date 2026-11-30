<script setup>
defineProps({
  running: { type: Boolean, default: false },
  loading: { type: Boolean, default: false }
})
const emit = defineEmits(['start', 'stop'])
</script>

<template>
  <div class="control">
    <div class="state">
      <span class="dot" :class="running ? 'on' : 'off'"></span>
      接收端服务：{{ running ? '运行中' : '已停止' }}
    </div>
    <button v-if="!running" class="btn start" :disabled="loading" @click="emit('start')">
      {{ loading ? '启动中…' : '启动接收端' }}
    </button>
    <button v-else class="btn stop" :disabled="loading" @click="emit('stop')">
      {{ loading ? '停止中…' : '停止接收端' }}
    </button>
  </div>
</template>

<style scoped>
.control { display: flex; align-items: center; justify-content: space-between; gap: var(--space-md); background: var(--color-card); border: 1px solid var(--color-border); border-radius: 12px; padding: var(--space-md) var(--space-lg); margin-bottom: var(--space-lg); flex-wrap: wrap; }
.state { font-family: var(--font-head); font-size: 14px; color: var(--color-foreground); }
.btn { padding: 8px 18px; border-radius: 8px; font-size: 13px; transition: all 200ms ease; }
.btn.start { background: var(--color-primary); color: #000; border: 1px solid var(--color-primary); }
.btn.start:hover { background: var(--color-secondary); }
.btn.stop { background: transparent; color: #F87171; border: 1px solid var(--color-accent); }
.btn.stop:hover { background: #DC262622; }
.btn:disabled { opacity: .5; cursor: not-allowed; }
</style>
