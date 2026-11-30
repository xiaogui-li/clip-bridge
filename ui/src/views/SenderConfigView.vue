<script setup>
/**
 * 发送端配置页：配置目标 IP / 密钥，并展示本机发送端所连接的接收端列表。
 * 列表由首页统一轮询的 status 数据驱动，不在本页单独轮询。
 * 底部预览发送日志末尾若干行，支持自动刷新，并可打开日志目录查看完整内容。
 * @author xiaogui
 * @since 2026-11-30 15:29:37
 */
import AppHeader from '../components/AppHeader.vue'
import SenderConfigPanel from '../components/SenderConfigPanel.vue'
import ReceiverTable from '../components/ReceiverTable.vue'
import StatusControls from '../components/StatusControls.vue'
import ServiceToggle from '../components/ServiceToggle.vue'
import LogPreview from '../components/LogPreview.vue'
import { computed, onMounted } from 'vue'
import { formatBytes, formatTime } from '../utils/format.js'

const props = defineProps({ status: { type: Object, required: true } })

onMounted(() => { props.status.fetchLogs('sender') })

const interval = computed({
  get: () => props.status.intervalMs,
  set: value => { props.status.intervalMs = value }
})

const target = computed(() =>
  props.status.senderInfo?.target || `${props.status.config?.senderHost || ''}:${props.status.config?.senderPort || 47831}`
)

/**
 * 刷新发送日志：自动刷新走静默模式，不触发全局加载态。
 * @param {boolean} silent 是否静默刷新
 * @author xiaogui
 * @since 2026-11-30 15:29:38
 */
function refreshLogs(silent = false) {
  props.status.fetchLogs('sender', 120, silent)
}
</script>

<template>
  <div class="page">
    <AppHeader
      title="发送端配置"
      sub="配置云桌面发送端指向的接收端 IP 与共享密钥"
      :api-ok="status.apiOk"
      :last-update="status.lastUpdate"
    />

    <section class="toggles" aria-label="发送端服务">
      <ServiceToggle
        label="发送端服务"
        tone="send"
        :running="status.senderRunning"
        :loading="status.loading"
        :connected="!!status.senderInfo?.connected"
        :detail="status.senderDetail"
        @start="status.startSender"
        @stop="status.stopSender"
      />
    </section>

    <SenderConfigPanel
      :form="status.configForm"
      :saving="status.savingConfig"
      :error="status.configError"
      :message="status.configMessage"
      :running="status.senderRunning"
      :target="target"
      @save="status.saveSenderConfig"
    />

    <section class="card">
      <div class="head-row">
        <h2>接收端列表</h2>
        <StatusControls v-model:interval-ms="interval" :loading="status.loading" @refresh="status.fetchStatus" />
      </div>
      <ReceiverTable :receivers="status.receivers" :loaded="status.loaded" />
    </section>

    <section class="card mini-stats" aria-label="发送统计">
      <div><span>发送次数</span><strong>{{ status.stats?.sendCount || 0 }}</strong></div>
      <div><span>发送字节</span><strong>{{ formatBytes(status.stats?.sendBytes) }}</strong></div>
      <div><span>最近发送</span><strong>{{ formatTime(status.stats?.lastSendUtc) }}</strong></div>
    </section>

    <LogPreview
      title="发送日志（最近 120 行）"
      :log="status.logs?.sender || {}"
      :loading="status.logsLoading"
      :error="status.logsError"
      :interval-ms="status.intervalMs"
      tone="send"
      @refresh="refreshLogs"
      @open="status.openLogFolder('sender')"
    />
  </div>
</template>

<style scoped>
.toggles { margin-bottom: var(--space-lg); }
.head-row { display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 12px; }
.head-row h2 { margin: 0; }
.mini-stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: var(--space-md); font-size: 13px; }
.mini-stats span { color: var(--color-muted-foreground); display: block; margin-bottom: 6px; }
.mini-stats strong { font-family: var(--font-head); font-size: 18px; color: var(--color-secondary); }
</style>
