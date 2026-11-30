<script setup>
/**
 * 传输日志预览组件：只读展示日志末尾若干行，并提供打开完整日志所在目录的按钮。
 * 接收端配置页与发送端配置页共用，数据由 useStatus 的 logs/fetchLogs 提供。
 * 内置自动刷新开关，间隔跟随全局状态轮询间隔，组件卸载时清理定时器。
 * @author xiaogui
 * @since 2026-11-30 15:28:26
 */
import { computed, ref, watch, onMounted, onUnmounted } from 'vue'

const props = defineProps({
  title: { type: String, default: '传输日志' },
  log: { type: Object, default: () => ({ lines: [], path: '', directory: '', exists: false }) },
  loading: { type: Boolean, default: false },
  error: { type: String, default: '' },
  tone: { type: String, default: 'receive' },
  intervalMs: { type: Number, default: 5000 }
})

const emit = defineEmits(['refresh', 'open'])

const autoRefresh = ref(true)
let timer = null

const hasLines = computed(() => Array.isArray(props.log.lines) && props.log.lines.length > 0)

/**
 * 按当前间隔重启自动刷新定时器；关闭开关时仅清理旧定时器。
 * 刷新走静默模式，避免全局加载态闪烁。
 * @author xiaogui
 * @since 2026-11-30 15:28:27
 */
function restartTimer() {
  if (timer) {
    clearInterval(timer)
    timer = null
  }
  if (autoRefresh.value) timer = setInterval(() => emit('refresh', true), props.intervalMs)
}

watch([autoRefresh, () => props.intervalMs], restartTimer)
onMounted(restartTimer)
onUnmounted(() => { if (timer) clearInterval(timer) })
</script>

<template>
  <section class="card log-preview" :class="`tone-${tone}`" aria-label="传输日志预览">
    <div class="head">
      <div class="title">
        <span class="dot"></span>
        <h2>{{ title }}</h2>
      </div>
      <div class="actions">
        <label class="auto" :title="`每 ${Math.max(1, Math.round(intervalMs / 1000))} 秒自动读取日志末尾`">
          <input v-model="autoRefresh" type="checkbox" />
          <span>自动刷新</span>
          <em>{{ Math.max(1, Math.round(intervalMs / 1000)) }}s</em>
        </label>
        <button type="button" class="btn" :disabled="loading" @click="emit('refresh', false)">
          {{ loading ? '刷新中…' : '刷新日志' }}
        </button>
        <button type="button" class="btn primary" @click="emit('open')">打开日志目录</button>
      </div>
    </div>

    <p v-if="error" class="error">{{ error }}</p>

    <div class="path" :title="log.path || ''">
      <span>文件</span>
      <code>{{ log.path || '尚未生成（服务启动或首次收发后自动创建）' }}</code>
    </div>

    <div v-if="hasLines" class="lines" role="log">
      <div v-for="(line, index) in log.lines" :key="index" class="line">{{ line }}</div>
    </div>
    <div v-else class="empty">
      {{ log.exists ? '暂无日志记录' : '日志文件尚未生成，启动服务或执行一次收发后将自动创建' }}
    </div>
  </section>
</template>

<style scoped>
.log-preview { margin-top: var(--space-lg); }
.head { display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 12px; }
.title { display: flex; align-items: center; gap: 10px; }
.title h2 { margin: 0; font-size: 15px; }
.dot { width: 8px; height: 8px; border-radius: 50%; background: var(--color-secondary); }
.tone-send .dot { background: #60A5FA; }
.actions { display: flex; gap: 8px; align-items: center; }
.auto { display: inline-flex; align-items: center; gap: 5px; font-size: 12px; color: var(--color-muted-foreground); cursor: pointer; user-select: none; }
.auto input { accent-color: var(--color-primary); cursor: pointer; }
.auto em { font-style: normal; font-family: var(--font-head); font-size: 10px; opacity: .7; }
.btn {
  border: 1px solid var(--color-border); background: var(--color-background);
  color: var(--color-foreground); border-radius: 7px; padding: 6px 12px;
  font-size: 12px; cursor: pointer; transition: background 150ms ease, border-color 150ms ease;
}
.btn:hover:not(:disabled) { background: #1E293B; border-color: #475569; }
.btn:disabled { opacity: 0.55; cursor: not-allowed; }
.btn.primary { color: #86EFAC; border-color: #16A34A66; background: #16A34A1A; }
.tone-send .btn.primary { color: #93C5FD; border-color: #60A5FA66; background: #60A5FA1A; }
.error { color: #F87171; font-size: 12px; margin: 10px 0 0; }
.path { display: flex; gap: 10px; align-items: baseline; margin-top: 12px; font-size: 12px; }
.path span { color: var(--color-muted-foreground); flex: 0 0 auto; }
.path code {
  font-family: var(--font-head); color: var(--color-muted-foreground);
  word-break: break-all; font-size: 11px;
}
.lines {
  margin-top: 12px; max-height: 240px; overflow: auto; background: #0B1220;
  border: 1px solid var(--color-border); border-radius: 8px; padding: 10px 12px;
}
.line {
  font-family: var(--font-head); font-size: 11.5px; line-height: 1.7;
  color: var(--color-foreground); white-space: pre-wrap; word-break: break-all;
}
.line + .line { border-top: 1px dashed #1E293B; }
.empty {
  margin-top: 12px; padding: 18px; text-align: center; font-size: 12px;
  color: var(--color-muted-foreground); border: 1px dashed var(--color-border); border-radius: 8px;
}
</style>
