<script setup>
/**
 * 传输趋势图：用内联 SVG 绘制接收/发送两条折线与面积，不引入图表库。
 * 数据来自后端滚动分钟桶，缺失分钟的计数为零；鼠标悬停显示该分钟数值。
 * @author xiaogui
 * @since 2026-11-30 22:15:00
 */
import { computed, ref } from 'vue'
import { formatBytes } from '../utils/format.js'

const props = defineProps({
  points: { type: Array, default: () => [] },
  metric: { type: String, default: 'count' }, // count | bytes
  range: { type: Number, default: 60 }
})

const W = 600
const H = 140
const TOP = 8
const BOTTOM = 128
const hoverIndex = ref(null)

const visible = computed(() => props.points.slice(-props.range))
const receiveField = computed(() => (props.metric === 'bytes' ? 'receiveBytes' : 'receiveCount'))
const sendField = computed(() => (props.metric === 'bytes' ? 'sendBytes' : 'sendCount'))
const values = computed(() =>
  visible.value.flatMap(point => [Number(point[receiveField.value]) || 0, Number(point[sendField.value]) || 0])
)
const max = computed(() => Math.max(1, ...values.value))
const hasData = computed(() => values.value.some(value => value > 0))

function scaleX(index) {
  return visible.value.length <= 1 ? 0 : (index / (visible.value.length - 1)) * W
}
function scaleY(value) {
  return BOTTOM - (value / max.value) * (BOTTOM - TOP)
}
function linePath(field) {
  return visible.value
    .map((point, index) => {
      const prefix = index === 0 ? 'M' : 'L'
      return `${prefix}${scaleX(index).toFixed(1)},${scaleY(Number(point[field]) || 0).toFixed(1)}`
    })
    .join(' ')
}
function areaPath(field) {
  if (!visible.value.length) return ''
  return `${linePath(field)} L${scaleX(visible.value.length - 1).toFixed(1)},${BOTTOM} L${scaleX(0).toFixed(1)},${BOTTOM} Z`
}
function display(value) {
  return props.metric === 'bytes' ? formatBytes(value) : String(value)
}
function timeLabel(index) {
  const point = visible.value[index]
  if (!point) return '—'
  const date = new Date(point.minuteUtc)
  return isNaN(date.getTime())
    ? '—'
    : date.toLocaleTimeString('zh-CN', { hour: '2-digit', minute: '2-digit', hour12: false })
}
function onMouseMove(event) {
  if (!hasData.value || visible.value.length === 0) return
  const rect = event.currentTarget.getBoundingClientRect()
  const ratio = Math.min(1, Math.max(0, (event.clientX - rect.left) / rect.width))
  hoverIndex.value = Math.round(ratio * (visible.value.length - 1))
}
function onMouseLeave() {
  hoverIndex.value = null
}

const activeIndex = computed(() =>
  hoverIndex.value === null ? Math.max(0, visible.value.length - 1) : hoverIndex.value
)
const activePoint = computed(() => visible.value[activeIndex.value])
const tooltipLeft = computed(() => {
  const percent = visible.value.length <= 1 ? 0 : (activeIndex.value / (visible.value.length - 1)) * 100
  return Math.min(90, Math.max(10, percent))
})
const gridLines = [0, 1, 2, 3].map(index => TOP + (index * (BOTTOM - TOP)) / 3)
</script>

<template>
  <div class="trend-chart">
    <div v-if="hasData" class="chart-body" @mousemove="onMouseMove" @mouseleave="onMouseLeave">
      <svg :viewBox="`0 0 ${W} ${H}`" preserveAspectRatio="none" aria-hidden="true">
        <line v-for="(y, index) in gridLines" :key="index" class="grid" x1="0" :y1="y" :x2="W" :y2="y" />
        <path :d="areaPath(receiveField)" fill="#22C55E20" />
        <path :d="areaPath(sendField)" fill="#38BDF820" />
        <path :d="linePath(receiveField)" class="line receive" />
        <path :d="linePath(sendField)" class="line send" />
        <line class="cursor" :x1="scaleX(activeIndex)" :y1="TOP" :x2="scaleX(activeIndex)" :y2="BOTTOM" />
      </svg>
      <div class="tooltip" :style="{ left: tooltipLeft + '%' }">
        <span class="tip-time">{{ timeLabel(activeIndex) }}</span>
        <span class="tip-item"><i class="swatch receive"></i>接收 {{ display(Number(activePoint?.[receiveField]) || 0) }}</span>
        <span class="tip-item"><i class="swatch send"></i>发送 {{ display(Number(activePoint?.[sendField]) || 0) }}</span>
      </div>
    </div>
    <div v-else class="empty">本次运行暂无传输数据</div>
    <div class="chart-foot">
      <span>{{ timeLabel(0) }}</span>
      <span class="legend">
        <span><i class="swatch receive"></i>接收</span>
        <span><i class="swatch send"></i>发送</span>
      </span>
      <span>{{ timeLabel(visible.length - 1) }}</span>
    </div>
  </div>
</template>

<style scoped>
.trend-chart { min-width: 0; }
.chart-body { position: relative; height: 140px; }
svg { display: block; width: 100%; height: 140px; }
.grid { stroke: var(--color-border); stroke-width: 1; stroke-dasharray: 3 6; vector-effect: non-scaling-stroke; }
.line { fill: none; stroke-width: 1.8; vector-effect: non-scaling-stroke; stroke-linejoin: round; }
.line.receive { stroke: #22C55E; }
.line.send { stroke: #38BDF8; }
.cursor { stroke: #64748B; stroke-width: 1; vector-effect: non-scaling-stroke; }
.tooltip {
  position: absolute; top: 4px; transform: translateX(-50%); pointer-events: none;
  display: flex; align-items: center; gap: 10px; white-space: nowrap;
  padding: 5px 9px; border-radius: 6px; font-size: 11px;
  background: #0B1220EE; border: 1px solid var(--color-border); color: var(--color-foreground);
}
.tip-time { color: var(--color-muted-foreground); }
.tip-item { display: inline-flex; align-items: center; gap: 4px; }
.empty {
  height: 140px; display: grid; place-items: center;
  color: var(--color-muted-foreground); font-size: 12px;
}
.chart-foot {
  display: flex; align-items: center; justify-content: space-between; gap: 8px;
  margin-top: 6px; font-size: 11px; color: var(--color-muted-foreground);
}
.legend { display: inline-flex; gap: 12px; }
.legend span { display: inline-flex; align-items: center; gap: 4px; }
.swatch { display: inline-block; width: 8px; height: 8px; border-radius: 2px; }
.swatch.receive { background: #22C55E; }
.swatch.send { background: #38BDF8; }
</style>
