<script setup>
/**
 * 可折叠侧边菜单：首页 / 发送端配置 / 接收端配置 / 设置，底部提供 Gitee 项目入口。
 * 展开宽度与折叠状态由父组件从存储目录读入，变更时通过 persist 事件回写。
 * @author xiaogui
 * @since 2026-12-01 15:31:05
 */
import { computed, onUnmounted, ref } from 'vue'

const props = defineProps({
  active: { type: String, default: 'home' },
  initialWidth: { type: Number, default: 208 },
  initialCollapsed: { type: Boolean, default: false },
  senderRunning: { type: Boolean, default: false },
  receiverRunning: { type: Boolean, default: false }
})
const emit = defineEmits(['navigate', 'persist'])

const MIN_WIDTH = 168
const MAX_WIDTH = 360
const DEFAULT_WIDTH = 208

const collapsed = ref(props.initialCollapsed)
const dragging = ref(false)
const width = ref(clamp(props.initialWidth || DEFAULT_WIDTH))

const items = [
  { key: 'home', label: '首页', icon: 'M3 11l9-8 9 8v9a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z' },
  // 发送端向上箭头、接收端向下箭头；dot 为右下角状态圆点的服务键。
  { key: 'sender', label: '发送端配置', icon: 'M12 19V5m-6 6 6-6 6 6', dot: 'sender' },
  { key: 'receiver', label: '接收端配置', icon: 'M12 5v14m-6-6 6 6 6-6', dot: 'receiver' },
  { key: 'settings', label: '设置', icon: 'M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6zm8-3a8 8 0 0 0-.14-1.5l2-1.5-2-3.46-2.36.95a8 8 0 0 0-2.6-1.5L14.5 2h-4l-.4 2.09a8 8 0 0 0-2.6 1.5l-2.36-.95-2 3.46 2 1.5A8 8 0 0 0 5 12c0 .52.05 1.02.14 1.5l-2 1.5 2 3.46 2.36-.95a8 8 0 0 0 2.6 1.5l.4 2.09h4l.4-2.09a8 8 0 0 0 2.6-1.5l2.36.95 2-3.46-2-1.5c.09-.48.14-.98.14-1.5z' }
]

const sidebarWidth = computed(() => (collapsed.value ? '64px' : `${width.value}px`))

/**
 * 箭头右下角状态圆点：服务开启绿色、关闭红色。
 * @author xiaogui
 * @since 2026-11-30 22:26:00
 */
function dotColor(key) {
  const running = key === 'sender' ? props.senderRunning : props.receiverRunning
  return running ? '#4ADE80' : '#F87171'
}

/**
 * 把宽度限制在允许区间内。
 * @author xiaogui
 * @since 2026-11-30 14:40:36
 */
function clamp(value) {
  return Math.min(MAX_WIDTH, Math.max(MIN_WIDTH, Math.round(value)))
}

/**
 * 开始拖拽：临时关闭动画与文本选中，避免拖动时闪动。
 * @author xiaogui
 * @since 2026-11-30 14:40:38
 */
function startDrag(event) {
  if (collapsed.value) return
  dragging.value = true
  document.body.style.userSelect = 'none'
  window.addEventListener('mousemove', onDrag)
  window.addEventListener('mouseup', stopDrag)
  event.preventDefault()
}

/**
 * 拖拽过程中按鼠标横坐标更新宽度。
 * @author xiaogui
 * @since 2026-11-30 14:40:40
 */
function onDrag(event) {
  width.value = clamp(event.clientX)
}

/**
 * 结束拖拽并通知父组件持久化侧栏布局。
 * @author xiaogui
 * @since 2026-11-30 16:05:49
 */
function stopDrag() {
  dragging.value = false
  document.body.style.userSelect = ''
  window.removeEventListener('mousemove', onDrag)
  window.removeEventListener('mouseup', stopDrag)
  persist()
}

/**
 * 双击分隔条恢复默认宽度。
 * @author xiaogui
 * @since 2026-11-30 14:40:44
 */
function resetWidth() {
  width.value = DEFAULT_WIDTH
  stopDrag()
}

/**
 * 把当前侧栏布局回写到存储目录的界面状态文件。
 * @author xiaogui
 * @since 2026-11-30 16:05:51
 */
function persist() {
  emit('persist', { sidebarWidth: width.value, sidebarCollapsed: collapsed.value })
}

/**
 * 切换菜单展开与收起，并立即落盘。
 * @author xiaogui
 * @since 2026-11-30 16:05:53
 */
function toggleCollapsed() {
  collapsed.value = !collapsed.value
  persist()
}

onUnmounted(() => {
  window.removeEventListener('mousemove', onDrag)
  window.removeEventListener('mouseup', stopDrag)
  document.body.style.userSelect = ''
})

function go(key) {
  emit('navigate', key)
}

/**
 * 通过本地状态 API 调用系统默认浏览器打开 Gitee 项目；
 * 请求失败时退回新窗口打开，避免 WebView2 内跳转覆盖应用页面。
 * @author xiaogui
 * @since 2026-12-01 15:31:07
 */
async function openGitee() {
  try {
    const response = await fetch('/api/app/open-gitee')
    if (!response.ok) throw new Error(`HTTP ${response.status}`)
  } catch {
    window.open('https://gitee.com/li-zeye/clip-bridge', '_blank', 'noopener')
  }
}
</script>

<template>
  <aside
    class="sidebar"
    :class="{ collapsed, dragging }"
    :style="{ width: sidebarWidth, flexBasis: sidebarWidth }"
    aria-label="主菜单"
  >
    <button class="collapse" type="button" :title="collapsed ? '展开菜单' : '收起菜单'" @click="toggleCollapsed">
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
        <path v-if="collapsed" d="M9 6l6 6-6 6" />
        <path v-else d="M15 6l-6 6 6 6" />
      </svg>
      <span v-if="!collapsed" class="collapse-text">收起菜单</span>
    </button>

    <nav class="nav">
      <button
        v-for="item in items"
        :key="item.key"
        type="button"
        class="nav-item"
        :class="{ active: props.active === item.key }"
        :title="collapsed ? item.label : undefined"
        @click="go(item.key)"
      >
        <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
          <path :d="item.icon" />
          <circle
            v-if="item.dot"
            cx="18" cy="18" r="3"
            :fill="dotColor(item.dot)"
            stroke="#0B1220" stroke-width="1.5"
          />
        </svg>
        <span v-if="!collapsed" class="nav-label">{{ item.label }}</span>
      </button>
    </nav>

    <div class="footer">
      <a
        class="gitee-link"
        href="https://gitee.com/li-zeye/clip-bridge"
        target="_blank"
        rel="noopener noreferrer"
        :title="collapsed ? 'Gitee 项目' : '在 Gitee 上查看项目'"
        @click.prevent="openGitee"
      >
        <svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
          <path d="M11.984 0A12 12 0 0 0 0 12a12 12 0 0 0 12 12 12 12 0 0 0 12-12A12 12 0 0 0 12 0a12 12 0 0 0-.016 0zm6.09 5.333c.328 0 .593.266.592.593v1.482a.594.594 0 0 1-.593.592H9.777c-.982 0-1.778.796-1.778 1.778v5.63c0 .327.266.592.593.592h5.63c.982 0 1.778-.796 1.778-1.778v-.296a.593.593 0 0 0-.592-.593h-4.15a.592.592 0 0 1-.592-.592v-1.482a.593.593 0 0 1 .593-.592h6.815c.327 0 .593.265.593.592v3.408a4 4 0 0 1-4 4H5.926a.593.593 0 0 1-.593-.593V9.778a4.444 4.444 0 0 1 4.445-4.444h8.296Z" />
        </svg>
        <span v-if="!collapsed">Gitee</span>
      </a>
      <div v-if="!collapsed" class="foot">CLIPBRIDGE · v1</div>
    </div>
    <div
      v-if="!collapsed"
      class="resizer"
      title="拖拽调整宽度，双击恢复默认"
      @mousedown="startDrag"
      @dblclick="resetWidth"
    />
  </aside>
</template>

<style scoped>
.sidebar {
  width: 208px;
  flex: 0 0 208px;
  height: 100vh;
  position: sticky;
  top: 0;
  background: #0B1220;
  border-right: 1px solid var(--color-border);
  display: flex;
  flex-direction: column;
  /* 顶部留白与主内容区(--space-xl)对齐：自绘标题条与 WebView 视口紧贴，
     侧栏首项需下移，避免与标题条在视觉上重叠遮盖。@author xiaogui @since 2026-12-01 10:02:07 */
  padding: var(--space-xl) var(--space-sm) var(--space-md);
  transition: width 200ms ease, flex-basis 200ms ease;
}
.sidebar.collapsed { transition: width 200ms ease, flex-basis 200ms ease; }
.sidebar.dragging { transition: none; }
.collapse {
  display: flex; align-items: center; gap: 8px;
  background: transparent; border: 1px solid var(--color-border);
  color: var(--color-muted-foreground); border-radius: 8px;
  padding: 8px 10px; font-size: 12px; margin-bottom: var(--space-lg);
}
.collapse:hover { color: var(--color-foreground); border-color: var(--color-primary); }
.collapse svg { width: 18px; height: 18px; flex: 0 0 auto; }
.collapsed .collapse { justify-content: center; padding: 8px; }
.nav { display: flex; flex-direction: column; gap: 6px; }
.nav-item {
  display: flex; align-items: center; gap: 12px;
  width: 100%; background: transparent; color: var(--color-muted-foreground);
  border: 1px solid transparent; border-radius: 8px; padding: 10px 12px;
  font-size: 13px; text-align: left; transition: all 150ms ease;
}
.nav-item svg { width: 18px; height: 18px; flex: 0 0 auto; }
.nav-item:hover { color: var(--color-foreground); background: #16A34A18; }
.nav-item.active { color: var(--color-secondary); background: #16A34A22; border-color: #16A34A55; }
.collapsed .nav-item { justify-content: center; padding: 10px; }
.collapsed .nav-label, .collapsed .collapse-text, .collapsed .foot { display: none; }
.footer { margin-top: auto; display: flex; flex-direction: column; gap: 8px; }
.gitee-link {
  display: flex; align-items: center; gap: 12px;
  padding: 10px 12px; border-radius: 8px; text-decoration: none;
  color: var(--color-muted-foreground); font-family: var(--font-head); font-size: 13px;
  transition: background 150ms ease, color 150ms ease;
}
.gitee-link svg { width: 18px; height: 18px; flex: 0 0 auto; }
.gitee-link:hover { color: #F87171; background: #C71D231A; }
.collapsed .gitee-link { justify-content: center; padding: 10px; }
.foot { font-family: var(--font-head); font-size: 10px; color: #475569; text-align: center; letter-spacing: 1px; }
.resizer {
  position: absolute; right: -3px; top: 0; bottom: 0; width: 6px;
  cursor: col-resize; z-index: 3;
}
.resizer:hover, .dragging .resizer { background: #22C55E66; }
@media (max-width: 640px) { .nav-label, .collapse-text, .foot { display: none; } .collapse, .nav-item { justify-content: center; } }
</style>
