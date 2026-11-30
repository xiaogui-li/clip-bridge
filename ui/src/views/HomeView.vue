<script setup>
/**
 * 首页：总览式运行面板，展示两端服务状态、收发链路指标、发送端接入情况与两端列表。
 * 数据在 App.vue 统一轮询后以 status 传入，本页不单独请求接口，列表随轮询自动刷新。
 * 服务启停开关已移至接收端/发送端配置页，本页只读展示状态。
 * @author xiaogui
 * @since 2026-11-30 15:37:15
 */
import StatusControls from '../components/StatusControls.vue'
import SenderTable from '../components/SenderTable.vue'
import ReceiverTable from '../components/ReceiverTable.vue'
import TrendChart from '../components/TrendChart.vue'
import { computed, ref } from 'vue'
import { formatBytes, formatTime } from '../utils/format.js'

const props = defineProps({ status: { type: Object, required: true } })

// 趋势图时间范围：后端提供最近 120 分钟的滚动分钟桶，前端按所选范围切片。
const trendRange = ref(60)

const interval = computed({
  get: () => props.status.intervalMs,
  set: value => { props.status.intervalMs = value }
})

/**
 * 根据两端服务与在线发送端推导整体健康度。
 * @author xiaogui
 * @since 2026-11-30 14:50:38
 */
const overall = computed(() => {
  if (!props.status.receiverRunning && !props.status.senderRunning) {
    return { tone: 'idle', text: '服务已停止' }
  }
  if (props.status.receiverRunning && props.status.senderRunning && !props.status.senderInfo?.connected) {
    return { tone: 'warn', text: '本机发送端断联' }
  }
  if (props.status.loaded && props.status.receiverRunning && !props.status.hasOnline) {
    return { tone: 'warn', text: '等待发送端接入' }
  }
  return { tone: 'ok', text: '链路正常' }
})

/**
 * 本次运行内的收发总字节，用于首页总览卡片。
 * @author xiaogui
 * @since 2026-11-30 14:50:40
 */
const totalBytes = computed(() =>
  formatBytes((props.status.stats?.receiveBytes || 0) + (props.status.stats?.sendBytes || 0))
)

/**
 * 在线发送端占比，用于接入进度条。
 * @author xiaogui
 * @since 2026-11-30 14:50:42
 */
const onlinePercent = computed(() => {
  const total = props.status.senders?.length || 0
  return total ? Math.round((props.status.onlineCount / total) * 100) : 0
})

/**
 * 发送端当前目标文本，优先取运行中的实时快照。
 * @author xiaogui
 * @since 2026-11-30 14:50:44
 */
const targetText = computed(() => {
  if (props.status.senderInfo?.target) return props.status.senderInfo.target
  const host = props.status.config?.senderHost
  if (!host) return '—'
  return `${host}:${props.status.config?.senderPort || 47831}`
})

// 接收端监听端口取自配置，留空时展示默认值。
const receiverPort = computed(() => props.status.config?.receiverPort || 47831)
</script>

<template>
  <div class="page home">
    <section class="hero" :class="`hero-${overall.tone}`">
      <div class="hero-body">
        <div class="hero-top">
          <span class="eyebrow">SYSTEM OVERVIEW · 跨机剪贴板桥</span>
          <span class="hero-status"><span class="pulse"></span>{{ overall.text }}</span>
        </div>
        <h1 class="hero-title">运行总览</h1>
        <p class="hero-sub">本机承担接收端，云桌面运行发送端；文本/图片回写本机剪贴板，文件/文件夹先标记、再在本机增强粘贴到当前目录。</p>
        <div class="hero-metrics">
          <div class="hero-metric">
            <span>在线发送端</span>
            <strong>{{ status.onlineCount }}<small> / {{ status.senders.length }}</small></strong>
          </div>
          <div class="hero-metric">
            <span>接收次数</span>
            <strong>{{ status.stats?.receiveCount || 0 }}</strong>
          </div>
          <div class="hero-metric">
            <span>发送次数</span>
            <strong>{{ status.stats?.sendCount || 0 }}</strong>
          </div>
          <div class="hero-metric">
            <span>累计传输</span>
            <strong>{{ totalBytes }}</strong>
          </div>
        </div>
      </div>
    </section>

    <section v-if="status.fileOffer || status.fileTransfer?.active || status.fileTransfer?.phase === 'done' || status.fileTransfer?.phase === 'error' || status.fileTransfer?.phase === 'cancelled'" class="section">
      <div class="section-head">
        <h2>文件标记与增强粘贴</h2>
        <button v-if="status.fileTransfer?.active" type="button" class="cancel-btn" @click="status.cancelFileTransfer">取消传输</button>
      </div>
      <article class="card file-card">
        <div class="file-head">
          <span class="file-tag">当前标记</span>
          <span v-if="status.fileOffer" class="file-offer">{{ status.fileOffer.machineName }} · {{ status.fileOffer.fileCount }} 个文件 · {{ formatBytes(status.fileOffer.totalBytes) }}</span>
          <span v-else class="file-offer muted">无文件标记（复制文本/图片会清除标记）</span>
        </div>
        <div v-if="status.fileTransfer?.active || status.fileTransfer?.phase === 'done' || status.fileTransfer?.phase === 'error' || status.fileTransfer?.phase === 'cancelled'" class="file-progress">
          <div class="progress-line"><div class="progress-fill" :style="{ width: (status.fileTransfer.percent || 0) + '%' }"></div></div>
          <div class="progress-meta">
            <span>{{ status.fileTransfer.message || status.fileTransfer.phase }} {{ status.fileTransfer.percent }}%</span>
            <span v-if="status.fileTransfer.fileName">{{ status.fileTransfer.fileName }}</span>
            <span v-if="status.fileTransfer.targetDirectory">{{ status.fileTransfer.targetDirectory }}</span>
          </div>
        </div>
        <p class="file-hint">在资源管理器或桌面按增强粘贴快捷键（设置页可改），文件直接拉到当前目录；其他位置或没有标记时按普通 Ctrl+V 粘贴。</p>
      </article>
    </section>

    <section class="section">
      <div class="section-head">
        <h2>传输趋势</h2>
        <div class="range-switch">
          <button
            v-for="minutes in [30, 60, 120]"
            :key="minutes"
            type="button"
            :class="{ active: trendRange === minutes }"
            @click="trendRange = minutes"
          >{{ minutes }} 分钟</button>
        </div>
      </div>
      <div class="trend-grid">
        <article class="card trend-card">
          <h3>传输次数 · 每分钟</h3>
          <TrendChart :points="status.trend || []" metric="count" :range="trendRange" />
        </article>
        <article class="card trend-card">
          <h3>传输字节 · 每分钟</h3>
          <TrendChart :points="status.trend || []" metric="bytes" :range="trendRange" />
        </article>
      </div>
    </section>

    <section class="section">
      <div class="section-head">
        <h2>链路状态</h2>
        <StatusControls v-model:interval-ms="interval" :loading="status.loading" @refresh="status.fetchStatus" />
      </div>
      <div class="links">
        <article class="link-card receive" :class="{ active: status.receiverRunning }">
          <div class="link-icon">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
              <path d="M20 12H4m6 6-6-6 6-6" />
            </svg>
          </div>
          <div class="link-body">
            <div class="link-title">
              接收链路
              <span class="badge" :class="status.receiverRunning ? 'on' : 'off'">
                {{ status.receiverRunning ? '运行中' : '已停止' }}
              </span>
            </div>
            <div class="link-detail">监听 0.0.0.0:{{ receiverPort }} · 写入本机剪贴板</div>
            <div class="link-metrics">
              <div><span>接收次数</span><strong>{{ status.stats?.receiveCount || 0 }}</strong></div>
              <div><span>接收字节</span><strong>{{ formatBytes(status.stats?.receiveBytes) }}</strong></div>
              <div><span>最近接收</span><strong>{{ formatTime(status.stats?.lastReceiveUtc) }}</strong></div>
            </div>
          </div>
        </article>

        <article class="link-card send" :class="{ active: status.senderRunning }">
          <div class="link-icon">
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
              <path d="M4 12h16m-6-6 6 6-6 6" />
            </svg>
          </div>
          <div class="link-body">
            <div class="link-title">
              发送链路
              <span class="badge" :class="!status.senderRunning ? 'off' : status.senderInfo?.connected ? 'on' : 'warn'">
                {{ !status.senderRunning ? '已停止' : status.senderInfo?.connected ? '已连接' : '断联' }}
              </span>
            </div>
            <div class="link-detail">目标 {{ targetText }} · 热键 {{ status.senderInfo?.hotkey || status.config?.hotkey || '—' }}</div>
            <div class="link-metrics">
              <div><span>发送次数</span><strong>{{ status.stats?.sendCount || 0 }}</strong></div>
              <div><span>发送字节</span><strong>{{ formatBytes(status.stats?.sendBytes) }}</strong></div>
              <div><span>最近发送</span><strong>{{ formatTime(status.stats?.lastSendUtc) }}</strong></div>
            </div>
          </div>
        </article>
      </div>
    </section>

    <section class="section">
      <div class="section-head">
        <h2>发送端接入</h2>
        <span class="section-note">{{ status.onlineCount }} / {{ status.senders.length }} 在线</span>
      </div>
      <div class="card presence">
        <div class="bar"><div class="fill" :style="{ width: onlinePercent + '%' }"></div></div>
        <div class="presence-grid">
          <div><span>在线发送端</span><strong>{{ status.onlineCount }}</strong></div>
          <div><span>已登记</span><strong>{{ status.senders.length }}</strong></div>
          <div><span>最近心跳</span><strong>{{ status.newestHeartbeat }}</strong></div>
        </div>
      </div>
    </section>

    <section class="section">
      <div class="section-head">
        <h2>发送端列表</h2>
        <span class="section-note">接入本机接收端的云桌面发送端 · 自动刷新</span>
      </div>
      <div class="card table-card">
        <SenderTable :senders="status.senders" :loaded="status.loaded" />
      </div>
    </section>

    <section class="section">
      <div class="section-head">
        <h2>接收端列表</h2>
        <span class="section-note">本机发送端所连接的接收端目标 · 自动刷新</span>
      </div>
      <div class="card table-card">
        <ReceiverTable :receivers="status.receivers" :loaded="status.loaded" />
      </div>
    </section>
  </div>
</template>

<style scoped>
.home { padding-bottom: var(--space-xl); }
.hero {
  position: relative; overflow: hidden; margin-bottom: var(--space-lg);
  border: 1px solid #1E4D3A; border-radius: 18px;
  background: linear-gradient(135deg, #0B2E1F 0%, #111827 52%, #0B1220 100%);
}
.hero::before {
  content: ''; position: absolute; right: -120px; top: -180px; width: 420px; height: 420px;
  background: radial-gradient(circle, #22C55E33 0%, transparent 68%); pointer-events: none;
}
.hero-body { position: relative; padding: var(--space-xl); }
.hero-top { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 12px; }
.eyebrow { font-family: var(--font-head); font-size: 11px; letter-spacing: 2px; color: #4ADE80; text-transform: uppercase; }
.hero-status {
  display: inline-flex; align-items: center; gap: 8px; font-family: var(--font-head); font-size: 12px;
  padding: 5px 12px; border-radius: 999px; border: 1px solid #22C55E55; background: #16A34A1A; color: #86EFAC;
}
.hero-status .pulse { width: 7px; height: 7px; border-radius: 50%; background: #4ADE80; animation: pulse 2s infinite; }
.hero-warn .hero-status { border-color: #F59E0B66; background: #F59E0B1A; color: #FCD34D; }
.hero-warn .hero-status .pulse { background: #FBBF24; }
.hero-idle .hero-status { border-color: #475569; background: #1E293B; color: var(--color-muted-foreground); }
.hero-idle .hero-status .pulse { background: #64748B; animation: none; }
@keyframes pulse { 0%, 100% { box-shadow: 0 0 0 0 #4ADE8055; } 50% { box-shadow: 0 0 0 6px #4ADE8000; } }
.hero-title { font-family: var(--font-head); font-size: 32px; font-weight: 500; margin-top: 14px; letter-spacing: 1px; }
.hero-sub { color: var(--color-muted-foreground); font-size: 13px; margin-top: 6px; max-width: 680px; }
.hero-metrics {
  display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 12px;
  margin-top: var(--space-xl); padding-top: var(--space-lg); border-top: 1px solid #33415588;
}
.hero-metric { display: flex; flex-direction: column; gap: 6px; padding-left: 12px; border-left: 2px solid #22C55E55; }
.hero-metric span { font-size: 12px; color: var(--color-muted-foreground); }
.hero-metric strong { font-family: var(--font-head); font-size: 24px; font-weight: 500; color: var(--color-foreground); }
.hero-metric small { font-size: 13px; color: var(--color-muted-foreground); font-weight: 400; }
.section { margin-bottom: var(--space-lg); }
.cancel-btn { background: transparent; border: 1px solid #F8717166; color: #F87171; border-radius: 8px; padding: 6px 12px; font-size: 12px; }
.cancel-btn:hover { border-color: #F87171; }
.file-card { padding: var(--space-lg); }
.file-head { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; }
.file-tag { font-family: var(--font-head); font-size: 11px; padding: 2px 8px; border-radius: 999px; background: #7C3AED22; color: #C4B5FD; border: 1px solid #7C3AED55; }
.file-offer { font-family: var(--font-head); font-size: 12px; color: var(--color-foreground); }
.file-offer.muted { color: var(--color-muted-foreground); }
.file-progress { margin-top: 14px; }
.progress-line { height: 7px; border-radius: 999px; background: #1E293B; overflow: hidden; }
.progress-fill { height: 100%; border-radius: 999px; background: linear-gradient(90deg, #7C3AED, #A78BFA); transition: width 300ms ease; }
.progress-meta { display: flex; gap: 12px; flex-wrap: wrap; margin-top: 8px; font-size: 11px; color: var(--color-muted-foreground); }
.file-hint { margin-top: 12px; font-size: 12px; color: var(--color-muted-foreground); }
.section-head { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; margin-bottom: 12px; }
.section-head h2 { margin: 0; }
.section-note { font-size: 12px; color: var(--color-muted-foreground); font-family: var(--font-head); }
.range-switch { display: inline-flex; gap: 2px; padding: 3px; border-radius: 8px; background: var(--color-muted); }
.range-switch button {
  border: 0; border-radius: 6px; padding: 5px 11px; font-size: 11px;
  background: transparent; color: var(--color-muted-foreground);
}
.range-switch button:hover { color: var(--color-foreground); }
.range-switch button.active { background: var(--color-primary); color: #04150A; font-weight: 600; }
.trend-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: var(--space-lg); }
.trend-card h3 { font-size: 13px; font-weight: 500; margin-bottom: 10px; color: var(--color-foreground); font-family: var(--font-head); }
.links { display: grid; grid-template-columns: repeat(auto-fit, minmax(320px, 1fr)); gap: var(--space-md); }
.link-card {
  display: flex; gap: var(--space-md); background: var(--color-card); border: 1px solid var(--color-border);
  border-left: 3px solid #334155; border-radius: 12px; padding: var(--space-lg); transition: transform 180ms ease, border-color 180ms ease, box-shadow 180ms ease;
}
.link-card:hover { transform: translateY(-2px); }
.link-card.receive.active { border-left-color: var(--color-secondary); box-shadow: 0 6px 24px #16A34A18; }
.link-card.send.active { border-left-color: #60A5FA; box-shadow: 0 6px 24px #60A5FA18; }
.link-icon {
  flex: 0 0 42px; width: 42px; height: 42px; border-radius: 10px; display: grid; place-items: center;
  background: #1E293B; color: var(--color-muted-foreground);
}
.receive.active .link-icon { background: #16A34A26; color: var(--color-secondary); }
.send.active .link-icon { background: #60A5FA22; color: #93C5FD; }
.link-icon svg { width: 22px; height: 22px; }
.link-body { flex: 1; min-width: 0; }
.link-title { display: flex; align-items: center; gap: 10px; font-family: var(--font-head); font-size: 14px; }
.badge { font-family: var(--font-body); font-size: 11px; padding: 2px 8px; border-radius: 999px; border: 1px solid var(--color-border); color: var(--color-muted-foreground); }
.badge.on { color: var(--color-secondary); border-color: #16A34A66; background: #16A34A18; }
.badge.warn { color: #FBBF24; border-color: #F59E0B66; background: #F59E0B18; }
.badge.off { color: #94A3B8; }
.link-detail { font-family: var(--font-head); font-size: 11px; color: var(--color-muted-foreground); margin-top: 6px; word-break: break-all; }
.link-metrics { display: grid; grid-template-columns: repeat(3, 1fr); gap: 8px; margin-top: var(--space-md); padding-top: 12px; border-top: 1px solid #33415588; }
.link-metrics span { display: block; font-size: 11px; color: var(--color-muted-foreground); }
.link-metrics strong { display: block; font-family: var(--font-head); font-size: 14px; font-weight: 500; margin-top: 3px; }
.presence { margin-bottom: 0; }
.table-card { padding: 0; overflow: hidden; }
.bar { height: 7px; border-radius: 999px; background: #1E293B; overflow: hidden; }
.fill { height: 100%; border-radius: 999px; background: linear-gradient(90deg, #16A34A, #4ADE80); transition: width 300ms ease; }
.presence-grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(140px, 1fr)); gap: var(--space-md); margin-top: var(--space-md); }
.presence-grid span { display: block; font-size: 12px; color: var(--color-muted-foreground); }
.presence-grid strong { display: block; font-family: var(--font-head); font-size: 18px; font-weight: 500; margin-top: 4px; }
@media (max-width: 640px) {
  .hero-body { padding: var(--space-lg); }
  .hero-title { font-size: 26px; }
  .links { grid-template-columns: 1fr; }
  .link-metrics { grid-template-columns: 1fr; }
  .trend-grid { grid-template-columns: 1fr; }
}
</style>
