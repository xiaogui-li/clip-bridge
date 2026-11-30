<script setup>
/**
 * 接收端密钥面板：默认掩码显示，可切换明文，支持一键复制；
 * 提供重新生成入口并在生成前二次告警（所有共用该密钥的发送端都需同步更新）。
 */
import { ref, computed, watch } from 'vue'

const props = defineProps({
  secret: { type: String, default: '' },
  regenerating: { type: Boolean, default: false },
  error: { type: String, default: '' },
  configFile: { type: String, default: '' }
})
const emit = defineEmits(['regenerate'])

const showPlain = ref(false)
const copied = ref(false)
const showConfirm = ref(false)
let copyTimer = null

const masked = computed(() => props.secret ? '•'.repeat(Math.min(props.secret.length, 24)) : '—')
const display = computed(() => showPlain.value ? (props.secret || '—') : masked.value)

// 重新生成后自动展开明文，方便立即复制给各发送端
watch(() => props.secret, () => {
  showPlain.value = true
  copied.value = false
})

async function copySecret() {
  if (!props.secret) return
  try {
    await navigator.clipboard.writeText(props.secret)
  } catch (error) {
    // WebView2 回环页面通常授权剪贴板；失败时退回到隐藏 textarea + execCommand
    const area = document.createElement('textarea')
    area.value = props.secret
    area.style.position = 'fixed'
    area.style.opacity = '0'
    document.body.appendChild(area)
    area.select()
    document.execCommand('copy')
    document.body.removeChild(area)
  }
  copied.value = true
  if (copyTimer) clearTimeout(copyTimer)
  copyTimer = setTimeout(() => { copied.value = false }, 1500)
}

function confirmRegenerate() {
  showConfirm.value = false
  emit('regenerate')
}
</script>

<template>
  <div class="card key-card">
    <div class="head">
      <h2>接收端密钥</h2>
      <span class="hint">接收方提供的固定密钥，多个发送方共用；复制并填入各发送端</span>
    </div>
    <div class="key-row">
      <code class="key" :title="showPlain ? secret : '点击显示切换明文'">{{ display }}</code>
      <button type="button" class="toggle" @click="showPlain = !showPlain">{{ showPlain ? '隐藏' : '显示明文' }}</button>
      <button type="button" class="copy" :disabled="!secret" @click="copySecret">{{ copied ? '已复制' : '复制' }}</button>
      <button type="button" class="regen" :disabled="regenerating" @click="showConfirm = true">
        {{ regenerating ? '生成中…' : '重新生成' }}
      </button>
    </div>
    <p v-if="error" class="error">{{ error }}</p>
    <p v-if="configFile" class="file-hint">配置已固化到工作目录：<code>{{ configFile }}</code></p>

    <div v-if="showConfirm" class="backdrop" @click.self="showConfirm = false">
      <div class="dialog" role="alertdialog" aria-modal="true" aria-labelledby="regen-title">
        <h3 id="regen-title">重新生成接收端密钥？</h3>
        <p class="warn">该密钥由多个发送方共用。重新生成后，所有仍在使用旧密钥的发送端都会断联，剪贴板同步立即中断。</p>
        <p class="detail">你必须逐一在每个发送端（含本机发送端与云桌面命令行发送端）重新填入新密钥，否则无法恢复。</p>
        <div class="dialog-actions">
          <button type="button" class="cancel" @click="showConfirm = false">取消</button>
          <button type="button" class="danger" @click="confirmRegenerate">确认重新生成</button>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.key-card { margin-bottom: var(--space-lg); position: relative; }
.head { display: flex; align-items: baseline; gap: 12px; flex-wrap: wrap; margin-bottom: var(--space-md); }
.head h2 { margin: 0; }
.hint { font-size: 12px; color: var(--color-muted); }
.key-row { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; }
.key { flex: 1; min-width: 160px; background: var(--color-background); border: 1px solid var(--color-border); border-radius: 8px; padding: 10px 12px; font-family: var(--font-head); font-size: 14px; color: var(--color-secondary); letter-spacing: 1px; user-select: all; }
.toggle { background: transparent; border: 1px solid var(--color-border); border-radius: 8px; color: var(--color-muted); padding: 8px 14px; font-size: 12px; }
.toggle:hover { color: var(--color-foreground); border-color: var(--color-primary); }
.copy { background: var(--color-primary); color: #000; border: 1px solid var(--color-primary); border-radius: 8px; padding: 8px 16px; font-size: 12px; }
.copy:disabled { opacity: .5; cursor: not-allowed; }
.regen { background: transparent; border: 1px solid #F87171; border-radius: 8px; color: #F87171; padding: 8px 14px; font-size: 12px; }
.regen:hover { background: rgba(248, 113, 113, .12); }
.regen:disabled { opacity: .5; cursor: not-allowed; }
.error { color: #F87171; font-size: 12px; margin: 10px 0 0; }
.file-hint { color: var(--color-muted); font-size: 11px; margin: 8px 0 0; overflow-wrap: anywhere; }
.file-hint code { font-family: var(--font-head); color: var(--color-secondary); }

.backdrop { position: fixed; inset: 0; z-index: 100; background: rgba(0, 0, 0, .72); display: flex; align-items: center; justify-content: center; padding: 24px; }
.dialog { width: min(480px, 100%); background: var(--color-background); border: 1px solid #F87171; border-radius: 12px; padding: 24px; box-shadow: 0 20px 60px rgba(0, 0, 0, .5); }
.dialog h3 { margin: 0 0 12px; color: #F87171; font-size: 18px; }
.warn { margin: 0 0 10px; font-size: 14px; line-height: 1.6; color: var(--color-foreground); }
.detail { margin: 0 0 20px; font-size: 12px; line-height: 1.6; color: var(--color-muted); }
.dialog-actions { display: flex; justify-content: flex-end; gap: 10px; }
.cancel { background: transparent; border: 1px solid var(--color-border); border-radius: 8px; color: var(--color-muted); padding: 8px 18px; font-size: 13px; }
.cancel:hover { color: var(--color-foreground); border-color: var(--color-primary); }
.danger { background: #F87171; color: #000; border: 1px solid #F87171; border-radius: 8px; padding: 8px 18px; font-size: 13px; }
.danger:hover { background: #FCA5A5; }
</style>
