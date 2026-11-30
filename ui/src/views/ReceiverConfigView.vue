<script setup>
/**
 * 接收端配置页：管理接收端固定密钥、服务开关与接收统计。
 * 密钥为接收方提供、多个发送方共用；重新生成有二次告警。
 * 展示接入本机接收端的发送端列表，底部预览接收日志末尾若干行，支持自动刷新并可打开日志目录。
 * @author xiaogui
 * @since 2026-11-30 15:28:30
 */
import AppHeader from '../components/AppHeader.vue'
import ReceiverKeyPanel from '../components/ReceiverKeyPanel.vue'
import ReceiverPortPanel from '../components/ReceiverPortPanel.vue'
import ServiceToggle from '../components/ServiceToggle.vue'
import SenderTable from '../components/SenderTable.vue'
import StatusControls from '../components/StatusControls.vue'
import LogPreview from '../components/LogPreview.vue'
import { computed, onMounted } from 'vue'
import { formatBytes, formatTime } from '../utils/format.js'

const props = defineProps({ status: { type: Object, required: true } })

const interval = computed({
  get: () => props.status.intervalMs,
  set: value => { props.status.intervalMs = value }
})

onMounted(() => { props.status.fetchLogs('receiver') })

/**
 * 刷新接收日志：自动刷新走静默模式，不触发全局加载态。
 * @param {boolean} silent 是否静默刷新
 * @author xiaogui
 * @since 2026-11-30 15:29:39
 */
function refreshLogs(silent = false) {
  props.status.fetchLogs('receiver', 120, silent)
}
</script>

<template>
  <div class="page">
    <AppHeader
      title="接收端配置"
      sub="接收端提供固定密钥，供多个云桌面发送端共用"
      :api-ok="status.apiOk"
      :last-update="status.lastUpdate"
    />

    <section class="toggles" aria-label="接收端服务">
      <ServiceToggle
        label="接收端服务"
        :running="status.receiverRunning"
        :loading="status.loading"
        :detail="status.receiverRunning ? `监听 0.0.0.0:${status.config?.receiverPort || 47831}` : '启动后等待发送端连接'"
        @start="status.startReceiver"
        @stop="status.stopReceiver"
      />
    </section>

    <ReceiverPortPanel
      :form="status.receiverPortForm"
      :saving="status.savingReceiverPort"
      :error="status.receiverPortError"
      :message="status.receiverPortMessage"
      :running="status.receiverRunning"
      :current-port="status.config?.receiverPort || 47831"
      @save="status.saveReceiverPort"
    />

    <ReceiverKeyPanel
      :secret="status.config?.receiverKey || ''"
      :regenerating="status.regeneratingKey"
      :error="status.regenerateError"
      :config-file="status.config?.configFile || ''"
      @regenerate="status.regenerateReceiverKey"
    />

    <section class="card mini-stats" aria-label="接收统计">
      <div><span>接收次数</span><strong>{{ status.stats?.receiveCount || 0 }}</strong></div>
      <div><span>接收字节</span><strong>{{ formatBytes(status.stats?.receiveBytes) }}</strong></div>
      <div><span>最近接收</span><strong>{{ formatTime(status.stats?.lastReceiveUtc) }}</strong></div>
      <div><span>在线发送端</span><strong>{{ status.onlineCount }} / {{ status.senders.length }}</strong></div>
    </section>

    <section class="card">
      <div class="head-row">
        <h2>发送端列表</h2>
        <StatusControls v-model:interval-ms="interval" :loading="status.loading" @refresh="status.fetchStatus" />
      </div>
      <SenderTable :senders="status.senders" :loaded="status.loaded" />
    </section>

    <LogPreview
      title="接收日志（最近 120 行）"
      :log="status.logs?.receiver || {}"
      :loading="status.logsLoading"
      :error="status.logsError"
      :interval-ms="status.intervalMs"
      tone="receive"
      @refresh="refreshLogs"
      @open="status.openLogFolder('receiver')"
    />
  </div>
</template>

<style scoped>
.toggles { margin-bottom: var(--space-lg); }
.head-row { display: flex; justify-content: space-between; align-items: center; flex-wrap: wrap; gap: 12px; margin-bottom: 12px; }
.head-row h2 { margin: 0; }
.mini-stats { display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: var(--space-md); font-size: 13px; }
.mini-stats span { color: var(--color-muted-foreground); display: block; margin-bottom: 6px; }
.mini-stats strong { font-family: var(--font-head); font-size: 18px; color: var(--color-secondary); }
</style>
