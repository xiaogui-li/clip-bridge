<script setup>
defineProps({
  intervalMs: { type: Number, required: true },
  loading: { type: Boolean, default: false }
})
const emit = defineEmits(['update:intervalMs', 'refresh'])
</script>

<template>
  <div class="ctrl">
    <label for="freq">轮询间隔</label>
    <select id="freq" :value="intervalMs" @change="emit('update:intervalMs', Number($event.target.value))">
      <option :value="2000">2 秒</option>
      <option :value="5000">5 秒</option>
      <option :value="10000">10 秒</option>
    </select>
    <button class="refresh" @click="emit('refresh')" :disabled="loading">{{ loading ? '刷新中…' : '立即刷新' }}</button>
  </div>
</template>

<style scoped>
.ctrl { display: flex; align-items: center; gap: 12px; font-size: 13px; color: var(--color-muted-foreground); }
select { background: var(--color-muted); color: var(--color-foreground); border: 1px solid var(--color-border); border-radius: 6px; padding: 4px 8px; font-family: var(--font-head); font-size: 12px; }
button.refresh { background: transparent; color: var(--color-secondary); border: 1px solid var(--color-primary); border-radius: 8px; padding: 8px 16px; font-size: 13px; transition: all 200ms ease; }
button.refresh:hover { background: #16A34A22; }
button.refresh:disabled { opacity: .5; cursor: not-allowed; }
</style>
