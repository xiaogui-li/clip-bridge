<script setup>
/**
 * 应用根组件：侧栏 + 页面路由 + 全局关闭确认弹窗。
 * 后端在用户点击窗口 ✕ 且关闭行为为「询问」时调用 window.__clipbridgeClosePrompt，
 * 由本组件弹出主题一致的确认框，用户可选退出或收起托盘并勾选不再提示。
 * @author xiaogui
 * @since 2026-11-30 17:02:34
 */
import { onBeforeUnmount, onMounted, reactive, ref } from 'vue'
import AppSidebar from './components/AppSidebar.vue'
import MarkdownContent from './components/MarkdownContent.vue'
import HomeView from './views/HomeView.vue'
import SenderConfigView from './views/SenderConfigView.vue'
import ReceiverConfigView from './views/ReceiverConfigView.vue'
import SettingsView from './views/SettingsView.vue'
import { useStatus } from './composables/useStatus.js'

// reactive 包裹后，模板里访问组合式函数返回的 ref 无需 .value
const status = reactive(useStatus())
const activePage = ref('home')
const dontAskAgain = ref(false)

/** 格式化下载字节数。 */
function formatBytes(bytes) {
  const value = Number(bytes) || 0
  if (value >= 1024 * 1024) return (value / 1024 / 1024).toFixed(1) + ' MB'
  if (value >= 1024) return (value / 1024).toFixed(1) + ' KB'
  return value + ' B'
}

/**
 * 供后端通过 WebView2 脚本调用的关闭确认入口。
 * @author xiaogui
 * @since 2026-11-30 17:02:38
 */
function handleClosePrompt() {
  dontAskAgain.value = false
  status.closeDialogVisible = true
}

/**
 * 确认退出应用；勾选不再提示时持久化当前选择。
 * @author xiaogui
 * @since 2026-11-30 17:02:42
 */
async function confirmExit() {
  if (dontAskAgain.value) await status.saveCloseBehavior(1)
  status.closeDialogVisible = false
  await status.exitApplication()
}

/**
 * 确认收起到系统托盘；勾选不再提示时持久化当前选择。
 * @author xiaogui
 * @since 2026-11-30 17:02:46
 */
async function confirmTray() {
  if (dontAskAgain.value) await status.saveCloseBehavior(2)
  await status.minimizeToTray()
}

/**
 * 取消关闭，保持程序运行。
 * @author xiaogui
 * @since 2026-11-30 17:02:50
 */
function cancelClose() {
  status.closeDialogVisible = false
}

/**
 * 供后端通过 WebView2 脚本调用的页面导航入口（托盘菜单"设置"）。
 * @author xiaogui
 * @since 2026-11-30 21:45:06
 */
function handleNavigate(page) {
  if (['home', 'sender', 'receiver', 'settings'].includes(page)) {
    activePage.value = page
  }
}

onMounted(() => {
  window.__clipbridgeClosePrompt = handleClosePrompt
  window.__clipbridgeNavigate = handleNavigate
})
onBeforeUnmount(() => {
  if (window.__clipbridgeClosePrompt === handleClosePrompt)
    delete window.__clipbridgeClosePrompt
  if (window.__clipbridgeNavigate === handleNavigate)
    delete window.__clipbridgeNavigate
})
</script>

<template>
  <div class="shell">
    <AppSidebar
      v-if="status.uiStateLoaded"
      :active="activePage"
      :initial-width="status.uiState.sidebarWidth"
      :initial-collapsed="status.uiState.sidebarCollapsed"
      :sender-running="status.senderRunning"
      :receiver-running="status.receiverRunning"
      @navigate="activePage = $event"
      @persist="state => status.saveUiState(state.sidebarWidth, state.sidebarCollapsed)"
    />
    <main class="main">
      <HomeView v-if="activePage === 'home'" :status="status" />
      <SenderConfigView v-else-if="activePage === 'sender'" :status="status" />
      <ReceiverConfigView v-else-if="activePage === 'receiver'" :status="status" />
      <SettingsView v-else :status="status" />
    </main>

    <div v-if="status.closeDialogVisible" class="dialog-mask" @click.self="cancelClose">
      <div class="dialog" role="dialog" aria-modal="true" aria-labelledby="close-dialog-title">
        <h3 id="close-dialog-title">关闭 ClipBridge</h3>
        <p>选择关闭窗口后的操作：</p>
        <div class="dialog-options">
          <button type="button" class="dialog-btn primary" @click="confirmExit">退出应用</button>
          <button type="button" class="dialog-btn" @click="confirmTray">收起到托盘（后台运行）</button>
        </div>
        <label class="dialog-check">
          <input v-model="dontAskAgain" type="checkbox" /> <span>不再提示，记住本次选择</span>
        </label>
        <button type="button" class="dialog-cancel" @click="cancelClose">取消</button>
      </div>
    </div>

    <div v-if="status.update.dialogVisible" class="dialog-mask update-mask" @click.self="status.hideUpdateDialog">
      <div class="dialog update-dialog" role="dialog" aria-modal="true" aria-labelledby="update-dialog-title">
        <div class="update-head">
          <h3 id="update-dialog-title">
            <span v-if="status.update.origin === 'peer'" class="origin-badge peer">互联升级</span>
            <span v-else class="origin-badge">在线更新</span>
            发现新版本 {{ status.update.latestVersion }}
          </h3>
          <span class="version-badge">当前版本 <code>{{ status.appVersion }}</code></span>
        </div>
        <p v-if="status.update.origin === 'peer'" class="peer-tip">
          来自互联设备 <strong>{{ status.update.peerName }}</strong>（{{ status.update.peerHost }}）· 无需外网，安装包经互联通道传输
        </p>
        <p class="update-tip">更新说明</p>
        <MarkdownContent
          class="update-notes"
          :markdown="status.update.releaseNotes || '暂无更新说明'"
          max-height="260px"
        />
        <div v-if="status.updateProgress.phase === 'downloading'" class="update-progress">
          <div class="progress-label">
            <span>正在下载 {{ status.updateProgress.fileName || '安装包' }}</span>
            <strong>{{ status.updateProgress.percent }}%</strong>
          </div>
          <div class="progress-track">
            <div class="progress-fill" :style="{ width: status.updateProgress.percent + '%' }" />
          </div>
          <span class="progress-bytes">
            {{ formatBytes(status.updateProgress.bytesReceived) }} / {{ formatBytes(status.updateProgress.totalBytes) }}
          </span>
        </div>
        <p v-else-if="status.updateProgress.phase === 'installing'" class="update-state">下载完成，正在安装并重启应用…</p>
        <p v-else-if="status.updateProgress.phase === 'ready'" class="update-state">下载完成（验证模式，未安装）</p>
        <p v-else-if="status.updateProgress.phase === 'error'" class="update-state error">下载失败：{{ status.updateProgress.error }}</p>
        <div class="update-actions">
          <button
            v-if="status.updateProgress.phase === 'downloading'"
            type="button"
            class="dialog-btn"
            @click="status.hideUpdateDialog"
          >后台下载</button>
          <button
            v-else-if="status.updateProgress.phase === 'error'"
            type="button"
            class="dialog-btn primary"
            @click="status.startUpdateDownload"
          >重试下载</button>
          <button
            v-else-if="status.updateProgress.phase === 'idle'"
            type="button"
            class="dialog-btn primary"
            @click="status.startUpdateDownload"
          >{{ status.update.origin === 'peer' ? '从互联设备更新' : '立即更新' }}</button>
          <button type="button" class="dialog-cancel" @click="status.hideUpdateDialog">
            {{ status.updateProgress.phase === 'downloading' ? '稍后查看' : '稍后再说' }}
          </button>
        </div>
      </div>
    </div>

    <div
      v-if="status.updateProgress.phase === 'downloading' && !status.update.dialogVisible"
      class="update-floating"
      @click="status.update.dialogVisible = true"
    >
      <div class="floating-head">
        <span>{{ status.updateProgress.origin === 'peer' ? '互联升级' : '在线更新' }} {{ status.updateProgress.percent }}%</span>
        <strong>{{ status.appVersion }} → {{ status.update.latestVersion }}</strong>
      </div>
      <div class="progress-track">
        <div class="progress-fill" :style="{ width: status.updateProgress.percent + '%' }" />
      </div>
    </div>
  </div>
</template>

<style scoped>
.shell { display: flex; min-height: 100vh; }
.main { flex: 1; min-width: 0; padding: var(--space-xl) var(--space-lg); }
@media (max-width: 640px) { .main { padding: var(--space-lg) var(--space-md); } }
.dialog-mask {
  position: fixed; inset: 0; background: #020617cc; display: flex;
  align-items: center; justify-content: center; z-index: 100;
}
.dialog {
  width: min(420px, 92vw); padding: 24px; border-radius: 14px;
  background: var(--color-card, #111c30); border: 1px solid var(--color-border);
  box-shadow: 0 24px 60px #0008; display: flex; flex-direction: column; gap: 14px;
}
.dialog h3 { margin: 0; font-family: var(--font-head); font-size: 17px; color: var(--color-foreground); }
.dialog p { margin: 0; font-size: 13px; color: var(--color-muted-foreground); }
.dialog-options { display: flex; flex-direction: column; gap: 10px; margin-top: 4px; }
.dialog-btn {
  padding: 11px 14px; border-radius: 8px; border: 1px solid var(--color-border);
  background: var(--color-muted, #1e293b); color: var(--color-foreground); font-size: 13px;
}
.dialog-btn:hover { border-color: var(--color-primary); }
.dialog-btn.primary { background: var(--color-primary); border-color: var(--color-primary); color: #04150A; font-weight: 600; }
.dialog-check { display: flex; align-items: center; gap: 8px; font-size: 12px; color: var(--color-muted-foreground); cursor: pointer; }
.dialog-check input { accent-color: var(--color-secondary); width: 15px; height: 15px; }
.dialog-cancel {
  align-self: flex-end; background: transparent; border: none;
  color: var(--color-muted-foreground); font-size: 12px; cursor: pointer;
}
.dialog-cancel:hover { color: var(--color-foreground); }
.update-mask { z-index: 120; }
.update-dialog { width: min(620px, 94vw); gap: 12px; }
.update-head { display: flex; align-items: center; justify-content: space-between; gap: 12px; }
.update-head h3 { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
.origin-badge {
  display: inline-flex; align-items: center; white-space: nowrap;
  padding: 2px 8px; border-radius: 999px; font-size: 11px; font-weight: 600;
  background: var(--color-muted); color: var(--color-muted-foreground); border: 1px solid var(--color-border);
}
.origin-badge.peer { background: #7C3AED22; color: #A78BFA; border-color: #7C3AED55; }
.peer-tip {
  margin: 0 !important; padding: 8px 10px; border-radius: 8px; font-size: 12px !important;
  background: #7C3AED18; border: 1px solid #7C3AED44; color: #C4B5FD !important;
}
.peer-tip strong { color: #DDD6FE; }
.version-badge {
  display: inline-flex; align-items: center; gap: 6px; white-space: nowrap;
  padding: 4px 10px; border: 1px solid var(--color-border); border-radius: 999px;
  background: var(--color-muted); font-size: 12px; color: var(--color-muted-foreground);
}
.version-badge code {
  font-family: var(--font-head); font-size: 12px; color: var(--color-secondary);
  padding: 1px 6px; border-radius: 999px; background: #16A34A22;
}
.update-tip { margin: 0 !important; font-family: var(--font-head); font-size: 12px; color: var(--color-secondary); }
.update-notes {
  border: 1px solid var(--color-border); border-radius: 8px;
  padding: 10px 12px; background: var(--color-background);
}
.update-progress { display: flex; flex-direction: column; gap: 6px; }
.progress-label { display: flex; justify-content: space-between; gap: 10px; font-size: 12px; color: var(--color-muted-foreground); }
.progress-label strong { color: var(--color-secondary); font-family: var(--font-head); }
.progress-track { height: 8px; border-radius: 999px; background: var(--color-muted); overflow: hidden; }
.progress-fill { height: 100%; background: var(--color-primary); transition: width .2s ease; }
.progress-bytes { font-size: 11px; color: var(--color-muted-foreground); font-family: var(--font-head); }
.update-state { margin: 0 !important; color: var(--color-secondary); }
.update-state.error { color: #F87171; }
.update-actions { display: flex; justify-content: flex-end; align-items: center; gap: 12px; }
.update-actions .dialog-cancel { align-self: auto; }
.update-floating {
  position: fixed; right: 24px; bottom: 24px; z-index: 90;
  width: min(320px, calc(100vw - 48px)); padding: 12px 14px;
  border: 1px solid var(--color-border); border-radius: 10px;
  background: var(--color-card); box-shadow: 0 12px 36px #0008; cursor: pointer;
  display: flex; flex-direction: column; gap: 8px;
}
.floating-head { display: flex; justify-content: space-between; gap: 10px; font-size: 12px; color: var(--color-foreground); }
.floating-head strong { color: var(--color-secondary); font-family: var(--font-head); font-weight: 500; }
</style>
