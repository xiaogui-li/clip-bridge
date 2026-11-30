<script setup>
const props = defineProps({
  online: { type: Boolean, required: true }
})
</script>

<template>
  <span class="badge" :class="online ? 'on' : 'off'">
    <span class="dot" :class="online ? 'on' : 'off'"></span>
    {{ online ? '在线' : '断联' }}
  </span>
</template>

<style scoped>
.badge { display: inline-flex; align-items: center; padding: 3px 10px; border-radius: 999px; font-size: 12px; font-family: var(--font-body); }
.badge.on { background: #16A34A22; color: var(--color-secondary); border: 1px solid #16A34A55; }
.badge.off { background: #DC262622; color: #F87171; border: 1px solid #DC262655; }
</style>
