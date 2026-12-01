<script setup>
/**
 * 设置页：展示并修改固化配置的存储目录，统一配置复制与截图热键。
 * 目录指针保存在用户目录，解压覆盖安装目录不会影响这里的设置；
 * 热键保存前由后端校验格式、互冲与系统占用。
 * @author xiaogui
 * @since 2026-12-01 12:44:22
 */
import { computed, ref, watch } from 'vue'
import AppHeader from '../components/AppHeader.vue'
import HotkeyRecorder from '../components/HotkeyRecorder.vue'
import MarkdownContent from '../components/MarkdownContent.vue'

const props = defineProps({ status: { type: Object, required: true } })

// 自启动用本地表单承接勾选，失败时回滚，避免轮询前显示错误状态。
const autoStartForm = ref(false)

const isPeerUpdate = computed(() =>
  props.status.update?.origin === 'peer' || props.status.updateProgress?.origin === 'peer')

const updateButtonText = computed(() => {
  const phase = props.status.updateProgress?.phase
  if (phase === 'downloading') return `${props.status.updateProgress.percent}%`
  if (phase === 'installing') return '安装中…'
  if (phase === 'ready') return '已下载'
  if (props.status.update?.checking) return '检查中…'
  if (props.status.update?.hasUpdate) return isPeerUpdate.value ? '互联更新' : '下载更新'
  return '检查更新'
})

const updateButtonSolid = computed(() => {
  const phase = props.status.updateProgress?.phase
  return phase === 'downloading' || phase === 'installing'
})

const updateInlineMessage = computed(() => {
  const phase = props.status.updateProgress?.phase
  const peer = isPeerUpdate.value
  const name = props.status.updateProgress?.peerName || props.status.update?.peerName || ''
  if (phase === 'downloading') {
    return peer
      ? `正在从互联设备 ${name} 传输 ${props.status.updateProgress.fileName || '安装包'}`
      : `正在下载 ${props.status.updateProgress.fileName || '安装包'}`
  }
  if (phase === 'installing') return peer ? '互联包传输完成，正在安装并重启…' : '下载完成，正在安装并重启…'
  if (phase === 'ready') return '传输完成（验证模式，未安装）'
  return props.status.update?.statusMessage || ''
})

/** 有更新时下载，否则重新检查；下载中按钮只作进度展示。 */
function onUpdateClick() {
  const phase = props.status.updateProgress?.phase
  if (phase === 'downloading' || phase === 'installing' || phase === 'ready') return
  if (props.status.update?.hasUpdate) props.status.startUpdateDownload()
  else props.status.checkForUpdates()
}

watch(
  () => props.status.storage?.directory,
  value => {
    if (value && !props.status.storagePathInput) props.status.storagePathInput = value
  },
  { immediate: true }
)

watch(
  () => props.status.autoStartEnabled,
  value => { autoStartForm.value = !!value },
  { immediate: true }
)

/**
 * 提交目录切换请求；成功后清空旧提示，由后端结果决定重启提示。
 * @author xiaogui
 * @since 2026-11-30 14:40:26
 */
function apply() {
  const path = (props.status.storagePathInput || '').trim()
  if (!path) {
    props.status.storageError = '请输入目标目录的完整路径'
    return
  }
  props.status.changeStorageDirectory(path)
}

/**
 * 恢复为 exe 所在目录；若配置已迁移到别处，会再迁移回去。
 * @author xiaogui
 * @since 2026-11-30 14:40:28
 */
function restoreDefault() {
  const target = props.status.storage?.defaultDirectory
  if (target) {
    props.status.storagePathInput = target
    props.status.changeStorageDirectory(target)
  }
}

/**
 * 输入变化时清除上一次的检查结论，避免展示过期提示。
 * @author xiaogui
 * @since 2026-11-30 16:36:30
 */
function onHotkeyInput() {
  props.status.hotkeyCheck = { ok: true, message: '', conflicts: [] }
  props.status.hotkeyMessage = ''
}

/**
 * 保存关闭窗口行为：询问 / 退出应用 / 收起到托盘。
 * @author xiaogui
 * @since 2026-11-30 17:02:24
 */
function applyCloseBehavior() {
  props.status.saveCloseBehavior(Number(props.status.closeBehaviorForm))
}

/**
 * 提交开机自启动开关；后端写入失败时把勾选回滚到实际状态。
 * @author xiaogui
 * @since 2026-12-01 12:44:25
 */
async function applyAutoStart() {
  const target = autoStartForm.value
  const ok = await props.status.setAutoStart(target)
  if (!ok) autoStartForm.value = !target
}
</script>

<template>
  <div class="page">
    <AppHeader
      title="设置"
      sub="修改固化配置的存储目录，避免解压升级覆盖后丢失密钥与 IP"
      :api-ok="status.apiOk"
      :last-update="status.lastUpdate"
    />

    <section class="card">
      <h2>关于</h2>
      <div class="rows">
        <div class="row">
          <span>当前版本</span>
          <code>{{ status.appVersion || '—' }}</code>
        </div>
        <div class="row">
          <span>安装包</span>
          <code>{{ status.installerFileName || '—' }}</code>
        </div>
      </div>
      <div class="actions update-actions">
        <button
          type="button"
          class="update-button"
          :class="{ solid: updateButtonSolid }"
          :disabled="status.update.checking || updateButtonSolid"
          @click="onUpdateClick"
        >{{ updateButtonText }}</button>
        <span class="update-inline" :class="{ error: !!status.update.checkError }">{{ updateInlineMessage }}</span>
      </div>
      <div v-if="status.update.hasUpdate" class="release-notes">
        <div class="release-title">
          <span class="origin-tag" :class="{ peer: status.update.origin === 'peer' }">
            {{ status.update.origin === 'peer' ? '互联升级' : '在线更新' }}
          </span>
          更新说明 · {{ status.update.latestVersion }}
        </div>
        <p v-if="status.update.origin === 'peer'" class="peer-hint">
          来源：互联设备 {{ status.update.peerName }}（{{ status.update.peerHost }}），无需外网
        </p>
        <MarkdownContent :markdown="status.update.releaseNotes || '暂无更新说明'" max-height="220px" />
      </div>
    </section>

    <section class="card">
      <h2>快捷键</h2>
      <p class="hint">复制快捷键模拟 Ctrl+C：把选中的文本回传本机并写入剪贴板（需启动发送端）。截图快捷键弹出微信式选区，确定后把图片放入本机剪贴板，下载则另存为文件。文件传输功能暂已停用。</p>
      <div class="hotkey-grid">
        <div class="field">
          <span>复制快捷键</span>
          <HotkeyRecorder
            v-model="status.hotkeyForm.hotkey"
            placeholder="点击后按下组合键"
            @change="onHotkeyInput"
          />
        </div>
        <div class="field">
          <span>截图快捷键</span>
          <HotkeyRecorder
            v-model="status.hotkeyForm.screenshotHotkey"
            placeholder="点击后按下组合键"
            @change="onHotkeyInput"
          />
        </div>
      </div>
      <div class="actions">
        <button type="button" :disabled="status.checkingHotkeys || status.savingHotkeys" @click="status.checkHotkeys">
          {{ status.checkingHotkeys ? '检查中…' : '检查冲突' }}
        </button>
        <button class="primary" type="button" :disabled="status.savingHotkeys || status.checkingHotkeys" @click="status.saveHotkeys">
          {{ status.savingHotkeys ? '保存中…' : '保存快捷键' }}
        </button>
      </div>
      <p v-if="status.hotkeyCheck.message" class="check" :class="status.hotkeyCheck.ok ? 'ok' : 'error'">
        {{ status.hotkeyCheck.ok ? '✓ ' : '✕ ' }}{{ status.hotkeyCheck.message }}
      </p>
      <p v-if="status.hotkeyMessage" class="ok">{{ status.hotkeyMessage }}</p>
      <p v-if="status.hotkeyError" class="error">{{ status.hotkeyError }}</p>
      <p class="warn-text">点击输入框后直接按下组合键即可录入，Esc 取消录制；支持 Ctrl / Alt / Shift 组合字母或数字键。保存时会自动检查两个快捷键是否重复、是否被系统或其他程序占用；修改后立即生效，无需重启应用。</p>
    </section>

    <section class="card">
      <h2>关闭窗口行为</h2>
      <p class="hint">点击窗口右上角的 ✕ 时如何响应。收起到托盘后程序在后台继续运行，双击托盘图标或右键菜单可恢复窗口。</p>
      <div class="close-options">
        <label><input v-model.number="status.closeBehaviorForm" type="radio" :value="0" /> <span>每次询问我</span></label>
        <label><input v-model.number="status.closeBehaviorForm" type="radio" :value="1" /> <span>直接退出应用</span></label>
        <label><input v-model.number="status.closeBehaviorForm" type="radio" :value="2" /> <span>收起到系统托盘（后台运行）</span></label>
      </div>
      <div class="actions">
        <button class="primary" type="button" @click="applyCloseBehavior">保存关闭行为</button>
      </div>
      <p v-if="status.closeBehaviorMessage" class="ok">{{ status.closeBehaviorMessage }}</p>
      <p v-if="status.closeBehaviorError" class="error">{{ status.closeBehaviorError }}</p>
    </section>

    <section class="card">
      <h2>开机自启动</h2>
      <p class="hint">登录 Windows 时自动启动 ClipBridge；收发服务按已保存的运行状态恢复。只修改当前用户的启动项，不影响其他账户。托盘右键菜单也可切换，点击后菜单保持打开。</p>
      <div class="close-options">
        <label>
          <input v-model="autoStartForm" type="checkbox" :disabled="status.autoStartSaving" @change="applyAutoStart" />
          <span>登录 Windows 时自动启动</span>
        </label>
      </div>
      <p v-if="status.autoStartMessage" class="ok">{{ status.autoStartMessage }}</p>
      <p v-if="status.autoStartError" class="error">{{ status.autoStartError }}</p>
    </section>

    <section class="card">
      <h2>当前存储位置</h2>
      <div class="rows">
        <div class="row">
          <span>生效目录</span>
          <code>{{ status.storage?.directory || '—' }}</code>
        </div>
        <div class="row">
          <span>配置文件</span>
          <code>{{ status.storage?.filePath || '—' }}</code>
        </div>
        <div class="row">
          <span>目录指针</span>
          <code>{{ status.storage?.pointerPath || '—' }}</code>
        </div>
      </div>
      <p class="hint">
        指针文件位于用户目录，不属于安装包；{{ status.storage?.custom ? '当前已使用自定义目录。' : '当前仍在使用安装目录，解压覆盖可能丢失配置。' }}
      </p>
      <div class="flags">
        <span class="pill" :class="status.storage?.custom ? 'good' : 'warn'">
          {{ status.storage?.custom ? '自定义目录' : '默认安装目录' }}
        </span>
        <span class="pill" :class="status.storage?.writable ? 'good' : 'bad'">
          {{ status.storage?.writable ? '目录可写' : '目录不可写' }}
        </span>
        <span class="pill">{{ status.storage?.exists ? '配置已落盘' : '配置尚未创建' }}</span>
      </div>
    </section>

    <section class="card">
      <h2>修改存储目录</h2>
      <div class="field">
        <span>新目录（完整路径）</span>
        <div class="path-input">
          <input
            v-model="status.storagePathInput"
            type="text"
            spellcheck="false"
            placeholder="点击“浏览…”选择，或粘贴完整路径"
            @keyup.enter="apply"
          />
          <button class="browse" type="button" :disabled="status.browsingStorage || status.savingStorage" @click="status.browseStorageDirectory">
            {{ status.browsingStorage ? '选择中…' : '浏览…' }}
          </button>
        </div>
      </div>
      <p class="hint">“浏览…”会打开 Windows 目录选择框；也可以直接在输入框粘贴路径。</p>
      <div class="actions">
        <button class="primary" type="button" :disabled="status.savingStorage" @click="apply">
          {{ status.savingStorage ? '迁移中…' : '应用并迁移' }}
        </button>
        <button type="button" :disabled="status.savingStorage" @click="status.openStorageFolder(status.storage?.directory)">
          打开当前目录
        </button>
        <button type="button" :disabled="status.savingStorage" @click="restoreDefault">恢复默认目录</button>
      </div>
      <p class="warn-text">
        迁移会把 clipbridge.settings.json 移到新目录；若目标目录已有同名配置，将采用该文件并在原目录留下 .bak 备份。
      </p>

      <p v-if="status.storageMessage" class="ok">{{ status.storageMessage }}</p>
      <p v-if="status.storageError" class="error">{{ status.storageError }}</p>
      <div v-if="status.requiresRestart" class="restart">
        <strong>需要重启程序</strong>
        <span>新配置已落盘，但正在运行的服务仍使用旧值。请关闭并重新打开 exe 后确认状态。</span>
      </div>
    </section>
  </div>
</template>

<style scoped>
.rows { display: flex; flex-direction: column; gap: 10px; }
.row { display: grid; grid-template-columns: 92px 1fr; gap: 12px; align-items: start; font-size: 13px; }
.row span { color: var(--color-muted-foreground); }
.row code { font-family: var(--font-head); font-size: 12px; color: var(--color-foreground); word-break: break-all; }
.hint { margin-top: 14px; font-size: 12px; color: var(--color-muted-foreground); }
.flags { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 12px; }
.pill { font-family: var(--font-head); font-size: 11px; padding: 3px 9px; border-radius: 999px; border: 1px solid var(--color-border); color: var(--color-muted-foreground); }
.pill.good { color: var(--color-secondary); border-color: #16A34A66; background: #16A34A18; }
.pill.warn { color: var(--amber); border-color: #F59E0B66; background: #F59E0B18; }
.pill.bad { color: #F87171; border-color: #F8717166; background: #F8717118; }
.hotkey-grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px; margin-top: 14px; }
.close-options { display: flex; flex-direction: column; gap: 10px; margin-top: 14px; }
.close-options label { display: flex; align-items: center; gap: 8px; font-size: 13px; color: var(--color-foreground); cursor: pointer; }
.close-options input[type="radio"], .close-options input[type="checkbox"] { accent-color: var(--color-secondary); width: 15px; height: 15px; }
.check { margin-top: 12px; font-size: 12px; }
.check.ok { color: var(--color-secondary); }
.check.error { color: #F87171; }
.field { display: flex; flex-direction: column; gap: 8px; font-size: 13px; color: var(--color-muted-foreground); }
.field input {
  background: var(--color-background); border: 1px solid var(--color-border); border-radius: 8px;
  color: var(--color-foreground); padding: 10px 12px; font-family: var(--font-head); font-size: 13px;
}
.path-input { display: flex; gap: 8px; }
.path-input input { flex: 1; min-width: 0; }
.path-input .browse {
  flex: 0 0 auto; background: var(--color-muted); color: var(--color-foreground);
  border: 1px solid var(--color-border); border-radius: 8px; padding: 0 16px; font-size: 13px;
}
.path-input .browse:hover:not(:disabled) { border-color: var(--color-primary); color: var(--color-secondary); }
.path-input .browse:disabled { opacity: .55; cursor: not-allowed; }
.actions { display: flex; flex-wrap: wrap; gap: 10px; margin-top: 14px; }
.actions button {
  background: transparent; border: 1px solid var(--color-border); color: var(--color-foreground);
  border-radius: 8px; padding: 9px 14px; font-size: 13px;
}
.actions button:hover:not(:disabled) { border-color: var(--color-primary); }
.actions button.primary { background: var(--color-primary); border-color: var(--color-primary); color: #04150A; font-weight: 600; }
.actions button:disabled { opacity: .55; cursor: not-allowed; }
.update-actions { align-items: center; }
.update-button { min-width: 86px; }
.update-button.solid { background: var(--color-primary); border-color: var(--color-primary); color: #04150A; font-weight: 600; opacity: 1; }
.update-inline { font-size: 12px; color: var(--color-muted-foreground); word-break: break-all; }
.update-inline.error { color: #F87171; }
.release-notes {
  margin-top: 14px; padding: 12px 14px; border: 1px solid var(--color-border);
  border-radius: 8px; background: var(--color-background);
}
.release-title {
  margin-bottom: 8px; font-family: var(--font-head); font-size: 12px;
  color: var(--color-secondary); letter-spacing: .5px;
  display: flex; align-items: center; gap: 8px; flex-wrap: wrap;
}
.origin-tag {
  display: inline-flex; align-items: center; padding: 2px 7px; border-radius: 999px;
  font-size: 11px; background: var(--color-muted); color: var(--color-muted-foreground);
  border: 1px solid var(--color-border);
}
.origin-tag.peer { background: #7C3AED22; color: #A78BFA; border-color: #7C3AED55; }
.peer-hint {
  margin: 0 0 8px !important; font-size: 11px !important; color: #C4B5FD !important;
}
.warn-text { margin-top: 14px; font-size: 12px; color: var(--amber); }
.ok { margin-top: 12px; font-size: 12px; color: var(--color-secondary); }
.error { margin-top: 12px; font-size: 12px; color: #F87171; }
.restart {
  margin-top: 14px; padding: 12px 14px; border: 1px solid #F59E0B66; border-radius: 8px;
  background: #F59E0B14; display: flex; flex-direction: column; gap: 4px; font-size: 12px;
}
.restart strong { color: var(--amber); font-family: var(--font-head); }
.restart span { color: var(--color-muted-foreground); }
</style>
