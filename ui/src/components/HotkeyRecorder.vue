<script setup>
/**
 * 快捷键录制输入：点击后进入录制态，直接按下键盘组合键即完成录入，
 * 组合格式与后端 ParseHotKey 一致（Ctrl / Alt / Shift + 单个主键）；
 * Esc 取消录制且不改变原值，输入框失焦自动结束录制。
 * @author xiaogui
 * @since 2026-11-30 17:01:36
 */
import { onBeforeUnmount, ref } from 'vue'

const props = defineProps({
  modelValue: { type: String, default: '' },
  placeholder: { type: String, default: '点击后按下组合键' }
})
const emit = defineEmits(['update:modelValue', 'change'])

const recording = ref(false)

/**
 * 把键盘事件转成后端可解析的组合键文本。
 * 只接受 Ctrl / Alt / Shift 至少一个修饰键，主键限定字母与数字（与后端 ParseHotKey 一致，
 * 功能键无法被后端正确解析为虚拟键码，故不接受）。
 * @param {KeyboardEvent} event 键盘按下事件
 * @returns {string|null} 组合键文本，非法时返回 null
 * @author xiaogui
 * @since 2026-11-30 17:03:10
 */
function formatKey(event) {
  const parts = []
  if (event.ctrlKey) parts.push('Ctrl')
  if (event.altKey) parts.push('Alt')
  if (event.shiftKey) parts.push('Shift')
  const code = event.code || ''
  let main = ''
  if (/^Key[A-Z]$/.test(code)) main = code.slice(3)
  else if (/^Digit[0-9]$/.test(code)) main = code.slice(5)
  if (!parts.length || !main) return null
  return parts.join('+') + '+' + main
}

/**
 * 录制态下的按键处理：Esc 取消，合法组合键立即回写并结束录制。
 * @param {KeyboardEvent} event 键盘按下事件
 * @author xiaogui
 * @since 2026-11-30 17:01:44
 */
function onKeyDown(event) {
  if (!recording.value) return
  event.preventDefault()
  event.stopPropagation()
  if (event.key === 'Escape') {
    recording.value = false
    return
  }
  if (event.key === 'Control' || event.key === 'Alt' || event.key === 'Shift')
    return
  const combo = formatKey(event)
  if (!combo) return
  recording.value = false
  emit('update:modelValue', combo)
  emit('change', combo)
}

/**
 * 点击输入框进入录制态。
 * @author xiaogui
 * @since 2026-11-30 17:01:48
 */
function startRecording() {
  recording.value = true
}

/**
 * 失焦时结束录制，避免残留录制态。
 * @author xiaogui
 * @since 2026-11-30 17:01:50
 */
function stopRecording() {
  recording.value = false
}

onBeforeUnmount(stopRecording)
</script>

<template>
  <button
    type="button"
    class="hotkey-recorder"
    :class="{ recording }"
    @click="startRecording"
    @keydown="onKeyDown"
    @blur="stopRecording"
  >
    <span v-if="recording" class="recording-text">请按下组合键…（Esc 取消）</span>
    <span v-else-if="modelValue" class="value">{{ modelValue }}</span>
    <span v-else class="empty">{{ placeholder }}</span>
  </button>
</template>

<style scoped>
.hotkey-recorder {
  width: 100%;
  min-height: 42px;
  text-align: left;
  padding: 10px 12px;
  border: 1px solid var(--color-border);
  border-radius: 8px;
  background: var(--color-background);
  color: var(--color-foreground);
  font-family: var(--font-head);
  font-size: 13px;
  cursor: pointer;
}
.hotkey-recorder:hover { border-color: var(--color-primary); }
.hotkey-recorder:focus { outline: none; border-color: var(--color-primary); }
.hotkey-recorder.recording {
  border-color: var(--color-secondary);
  box-shadow: 0 0 0 2px #4ade8033;
}
.recording-text { color: var(--color-secondary); }
.empty { color: var(--color-muted-foreground); }
.value { color: var(--color-foreground); font-weight: 600; }
</style>
