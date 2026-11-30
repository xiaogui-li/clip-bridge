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
import HomeView from './views/HomeView.vue'
import SenderConfigView from './views/SenderConfigView.vue'
import ReceiverConfigView from './views/ReceiverConfigView.vue'
import SettingsView from './views/SettingsView.vue'
import { useStatus } from './composables/useStatus.js'

// reactive 包裹后，模板里访问组合式函数返回的 ref 无需 .value
const status = reactive(useStatus())
const activePage = ref('home')
const dontAskAgain = ref(false)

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
</style>
