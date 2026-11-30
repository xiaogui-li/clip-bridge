<script setup>
/**
 * 发送端配置面板：填入接收方提供的 IP 与共享密钥（不在此生成密钥），
 * 保存后展示成功/失败提示，由后端决定是否重启发送端。
 * @author xiaogui
 * @since 2026-11-30 15:28:29
 */
import { ref, computed } from 'vue'

const props = defineProps({
  form: { type: Object, required: true },
  saving: { type: Boolean, default: false },
  error: { type: String, default: '' },
  message: { type: String, default: '' },
  running: { type: Boolean, default: false },
  target: { type: String, default: '' }
})
const emit = defineEmits(['save'])

const showKey = ref(false)
const valid = computed(() => props.form.host.trim().length > 0 && props.form.key.length > 0)
</script>

<template>
  <div class="card config-card">
    <div class="head">
      <h2>发送端配置</h2>
      <span class="hint">填入接收方提供的 IP、端口与密钥；端口留空默认 47831</span>
    </div>
    <div class="fields">
      <label class="field">
        <span class="label">接收端 IP</span>
        <input v-model="form.host" type="text" placeholder="例如 3.2.25.226" spellcheck="false" />
      </label>
      <label class="field">
        <span class="label">接收端端口（留空默认 47831）</span>
        <input v-model="form.port" type="text" inputmode="numeric" placeholder="47831" spellcheck="false" />
      </label>
      <label class="field">
        <span class="label">共享密钥（填入接收端密钥）</span>
        <span class="key-input">
          <input v-model="form.key" :type="showKey ? 'text' : 'password'" placeholder="从接收端面板复制后填入" spellcheck="false" />
          <button type="button" class="eye" @click="showKey = !showKey">{{ showKey ? '隐藏' : '显示' }}</button>
        </span>
      </label>
    </div>
    <div class="actions">
      <button class="save" :disabled="!valid || saving" @click="emit('save')">
        {{ saving ? '保存中…' : '保存配置' }}
      </button>
      <span v-if="running" class="note">发送端运行中，保存后自动重启以生效</span>
      <span v-else class="note saved-note">当前目标：{{ target }}</span>
    </div>
    <p class="hotkey-note">按 Ctrl+Shift+C 会先自动模拟 Ctrl+C 复制当前选中内容，再发送到接收端；无需先手动复制。</p>
    <p v-if="message" class="success" role="status">✓ {{ message }}</p>
    <p v-if="error" class="error">{{ error }}</p>
  </div>
</template>

<style scoped>
.config-card { margin-bottom: var(--space-lg); }
.head { display: flex; align-items: baseline; gap: 12px; flex-wrap: wrap; margin-bottom: var(--space-md); }
.head h2 { margin: 0; }
.hint { font-size: 12px; color: var(--color-muted); }
.fields { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: var(--space-md); }
.field { display: flex; flex-direction: column; gap: 6px; }
.label { font-size: 12px; color: var(--color-muted); text-transform: uppercase; letter-spacing: 1px; }
input { background: var(--color-background); border: 1px solid var(--color-border); border-radius: 8px; padding: 10px 12px; color: var(--color-foreground); font-family: var(--font-head); font-size: 13px; outline: none; transition: border-color 200ms ease; }
input:focus { border-color: var(--color-primary); }
.key-input { display: flex; gap: 8px; }
.key-input input { flex: 1; min-width: 0; }
.eye { background: transparent; border: 1px solid var(--color-border); border-radius: 8px; color: var(--color-muted); padding: 0 12px; font-size: 12px; }
.eye:hover { color: var(--color-foreground); border-color: var(--color-primary); }
.actions { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; margin-top: var(--space-md); }
.save { background: var(--color-primary); color: #000; border: 1px solid var(--color-primary); border-radius: 8px; padding: 8px 18px; font-size: 13px; }
.save:hover { background: var(--color-secondary); }
.save:disabled { opacity: .5; cursor: not-allowed; }
.note { font-size: 12px; color: var(--color-muted); }
.saved-note { font-family: var(--font-head); }
.hotkey-note { font-size: 11px; color: var(--color-muted); margin: 10px 0 0; line-height: 1.6; }
.success { color: #86EFAC; font-size: 12px; margin: 10px 0 0; }
.error { color: #F87171; font-size: 12px; margin: 10px 0 0; }
</style>
