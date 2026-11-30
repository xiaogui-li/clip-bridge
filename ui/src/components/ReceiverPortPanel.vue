<script setup>
/**
 * 接收端监听端口面板：留空时按默认值 47831 处理，保存后由后端重启监听生效。
 * @author xiaogui
 * @since 2026-11-30 22:56:12
 */
import { computed } from 'vue'

const props = defineProps({
  form: { type: Object, required: true },
  saving: { type: Boolean, default: false },
  error: { type: String, default: '' },
  message: { type: String, default: '' },
  running: { type: Boolean, default: false },
  currentPort: { type: Number, default: 47831 }
})
const emit = defineEmits(['save'])

const valid = computed(() => {
  const raw = props.form.port.trim()
  if (!raw) return true
  const value = Number(raw)
  return Number.isInteger(value) && value >= 1 && value <= 65535
})
</script>

<template>
  <div class="card port-card">
    <div class="head">
      <h2>接收端端口</h2>
      <span class="hint">留空默认 47831，修改后自动重启接收端</span>
    </div>
    <div class="port-row">
      <label class="field">
        <span class="label">监听端口</span>
        <input v-model="form.port" type="text" inputmode="numeric" placeholder="47831" spellcheck="false" />
      </label>
      <button class="save" :disabled="!valid || saving" @click="emit('save')">
        {{ saving ? '保存中…' : '保存端口' }}
      </button>
    </div>
    <p class="note">当前监听端口：{{ currentPort }}<span v-if="running"> · 接收端运行中</span></p>
    <p v-if="message" class="success" role="status">✓ {{ message }}</p>
    <p v-if="error" class="error">{{ error }}</p>
  </div>
</template>

<style scoped>
.port-card { margin-bottom: var(--space-lg); }
.head { display: flex; align-items: baseline; gap: 12px; flex-wrap: wrap; margin-bottom: var(--space-md); }
.head h2 { margin: 0; }
.hint { font-size: 12px; color: var(--color-muted); }
.port-row { display: flex; align-items: flex-end; gap: 12px; flex-wrap: wrap; }
.field { display: flex; flex-direction: column; gap: 6px; }
.label { font-size: 12px; color: var(--color-muted); text-transform: uppercase; letter-spacing: 1px; }
input { width: 180px; background: var(--color-background); border: 1px solid var(--color-border); border-radius: 8px; padding: 10px 12px; color: var(--color-foreground); font-family: var(--font-head); font-size: 13px; outline: none; transition: border-color 200ms ease; }
input:focus { border-color: var(--color-primary); }
.save { background: var(--color-primary); color: #000; border: 1px solid var(--color-primary); border-radius: 8px; padding: 9px 18px; font-size: 13px; }
.save:hover { background: var(--color-secondary); }
.save:disabled { opacity: .5; cursor: not-allowed; }
.note { font-size: 12px; color: var(--color-muted); margin: 10px 0 0; }
.success { color: #86EFAC; font-size: 12px; margin: 10px 0 0; }
.error { color: #F87171; font-size: 12px; margin: 10px 0 0; }
</style>
