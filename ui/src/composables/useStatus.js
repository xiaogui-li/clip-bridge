import { ref, computed, onMounted, onUnmounted, watch } from 'vue'

/**
 * 服务状态轮询与控制逻辑：封装接收端/发送端状态、API 请求、定时器与加载态。
 * 展示组件只消费返回值，不关心请求细节。
 * @author xiaogui
 * @since 2026-11-30 16:05:45
 */
export function useStatus() {
  const senders = ref([])
  const receivers = ref([])
  const onlineCount = ref(0)
  const apiOk = ref(false)
  const loaded = ref(false)
  const loading = ref(false)
  const lastUpdate = ref('')
  const intervalMs = ref(5000)
  const receiverRunning = ref(false)
  const senderRunning = ref(false)
  const senderInfo = ref({ connected: false, target: '', hotkey: '', lastError: '' })
  const stats = ref({
    receiveCount: 0, receiveBytes: 0, lastReceiveUtc: null,
    sendCount: 0, sendBytes: 0, lastSendUtc: null
  })
  // 后端滚动分钟桶快照：最近 120 分钟，每次轮询整体替换。
  const trend = ref([])
  const config = ref({ receiverKey: '', senderHost: '', senderKey: '', receiverPort: 47831, senderPort: 47831, hotkey: '', screenshotHotkey: '' })
  const storage = ref({
    directory: '', filePath: '', defaultDirectory: '', custom: false,
    pointerPath: '', pointerExists: false, exists: false, writable: false
  })
  const storagePathInput = ref('')
  const browsingStorage = ref(false)
  const savingStorage = ref(false)
  const storageMessage = ref('')
  const storageError = ref('')
  const requiresRestart = ref(false)
  const configForm = ref({ host: '', key: '', port: '' })
  const savingConfig = ref(false)
  const configError = ref('')
  const configMessage = ref('')
  // 接收端监听端口单独配置：留空时按默认值 47831 处理。
  const receiverPortForm = ref({ port: '' })
  const savingReceiverPort = ref(false)
  const receiverPortError = ref('')
  const receiverPortMessage = ref('')
  const hotkeyForm = ref({ hotkey: '', screenshotHotkey: '' })
  const hotkeyCheck = ref({ ok: true, message: '', conflicts: [] })
  const checkingHotkeys = ref(false)
  const savingHotkeys = ref(false)
  const hotkeyMessage = ref('')
  const hotkeyError = ref('')
  const regeneratingKey = ref(false)
  const regenerateError = ref('')
  const logs = ref({ receiver: { lines: [], path: '', directory: '', exists: false }, sender: { lines: [], path: '', directory: '', exists: false } })
  const logsLoading = ref(false)
  const logsError = ref('')
  const uiState = ref({ sidebarWidth: 208, sidebarCollapsed: false, closeBehavior: 0 })
  const uiStateLoaded = ref(false)
  const closeBehaviorForm = ref(0)
  const closeBehaviorMessage = ref('')
  const closeBehaviorError = ref('')
  const closeDialogVisible = ref(false)
  let timer = null
  let formsInitialized = false

  const hasOnline = computed(() => onlineCount.value > 0)
  const newestHeartbeat = computed(() => {
    if (!senders.value.length) return '—'
    const times = senders.value.map(s => new Date(s.lastSeenUtc ?? s.LastSeenUtc).getTime()).filter(t => !isNaN(t))
    if (!times.length) return '—'
    return new Date(Math.max(...times)).toLocaleTimeString('zh-CN', { hour12: false })
  })
  const senderDetail = computed(() => {
    if (!senderRunning.value) return ''
    const info = senderInfo.value || {}
    const state = info.connected ? '已连接接收端' : '断联，请检查并启动接收端'
    return `${state} · ${info.target || ''} · 热键 ${info.hotkey || ''}`
  })

  /**
   * 读取存储目录中的界面状态；文件缺失或接口异常时使用默认值，不影响页面加载。
   * @returns {Promise<void>} 读取完成后标记 uiStateLoaded
   * @author xiaogui
   * @since 2026-11-30 16:05:41
   */
  async function fetchUiState() {
    try {
      const response = await fetch('/api/ui-state', { cache: 'no-store' })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      const savedWidth = Number(data.sidebarWidth)
      uiState.value = {
        sidebarWidth: savedWidth >= 168 && savedWidth <= 360 ? savedWidth : 208,
        sidebarCollapsed: !!data.sidebarCollapsed,
        closeBehavior: Number.isInteger(data.closeBehavior) ? data.closeBehavior : 0
      }
      closeBehaviorForm.value = uiState.value.closeBehavior
    } catch (error) {
      // 接口不可用时沿用默认值，侧栏仍可正常操作
    } finally {
      uiStateLoaded.value = true
    }
  }

  /**
   * 把界面状态写入存储目录的 ui-state.json；字段为 null 时不写入，避免互相覆盖。
   * @param {number|null} width 侧栏展开宽度
   * @param {boolean|null} collapsed 是否收起菜单
   * @param {number|null} closeBehavior 关闭行为：0 询问 / 1 退出 / 2 托盘
   * @returns {Promise<boolean>} 保存是否成功
   * @author xiaogui
   * @since 2026-11-30 17:02:04
   */
  async function saveUiState(width, collapsed, closeBehavior = null) {
    if (width !== null) uiState.value.sidebarWidth = width
    if (collapsed !== null) uiState.value.sidebarCollapsed = collapsed
    if (closeBehavior !== null) uiState.value.closeBehavior = closeBehavior
    const body = {}
    if (width !== null) body.sidebarWidth = width
    if (collapsed !== null) body.sidebarCollapsed = collapsed
    if (closeBehavior !== null) body.closeBehavior = closeBehavior
    try {
      const response = await fetch('/api/ui-state', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body)
      })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      return true
    } catch (error) {
      return false
    }
  }

  /**
   * 保存关闭窗口行为（询问 / 退出 / 收起托盘）。
   * @param {number} behavior 关闭行为取值
   * @returns {Promise<boolean>} 保存是否成功
   * @author xiaogui
   * @since 2026-11-30 17:02:08
   */
  async function saveCloseBehavior(behavior) {
    closeBehaviorError.value = ''
    closeBehaviorMessage.value = ''
    const ok = await saveUiState(null, null, behavior)
    if (!ok) {
      closeBehaviorError.value = '保存失败：无法写入界面状态文件'
      return false
    }
    closeBehaviorForm.value = behavior
    uiState.value.closeBehavior = behavior
    closeBehaviorMessage.value = '关闭行为已保存'
    return true
  }

  /**
   * 请求真正退出应用；后端先回响应再异步关闭，避免前端收不到应答。
   * @returns {Promise<boolean>} 请求是否成功
   * @author xiaogui
   * @since 2026-11-30 17:02:12
   */
  async function exitApplication() {
    try {
      const response = await fetch('/api/app/exit', { method: 'POST' })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      return true
    } catch (error) {
      closeBehaviorError.value = '退出请求失败：' + error.message
      return false
    }
  }

  /**
   * 把窗口收起到系统托盘，后台服务继续运行。
   * @returns {Promise<boolean>} 请求是否成功
   * @author xiaogui
   * @since 2026-11-30 17:02:16
   */
  async function minimizeToTray() {
    try {
      const response = await fetch('/api/app/tray', { method: 'POST' })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      closeDialogVisible.value = false
      return true
    } catch (error) {
      closeBehaviorError.value = '收起托盘失败：' + error.message
      return false
    }
  }

  async function fetchStatus() {
    loading.value = true
    try {
      const response = await fetch('/api/status', { cache: 'no-store' })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      senders.value = data.senders || []
      receivers.value = data.receivers || []
      onlineCount.value = data.onlineCount ?? 0
      receiverRunning.value = data.receiverRunning ?? false
      senderRunning.value = data.senderRunning ?? false
      senderInfo.value = data.senderInfo || senderInfo.value
      if (data.stats) stats.value = data.stats
      if (Array.isArray(data.trend)) trend.value = data.trend
      if (data.storage) storage.value = data.storage
      if (data.config) {
        config.value = data.config
        // 只在首次拿到配置时回填表单，避免 5 秒轮询覆盖用户正在输入的端口或密钥。
        if (!formsInitialized) {
          configForm.value = {
            host: data.config.senderHost || '',
            key: data.config.senderKey || '',
            port: data.config.senderPort ? String(data.config.senderPort) : ''
          }
          receiverPortForm.value = { port: data.config.receiverPort ? String(data.config.receiverPort) : '' }
          hotkeyForm.value = {
            hotkey: data.config.hotkey || '',
            screenshotHotkey: data.config.screenshotHotkey || ''
          }
          formsInitialized = true
        }
      }
      apiOk.value = true
      lastUpdate.value = new Date().toLocaleTimeString('zh-CN', { hour12: false })
    } catch (error) {
      apiOk.value = false
    } finally {
      loading.value = false
      loaded.value = true
    }
  }

  async function setService(service, action) {
    loading.value = true
    try {
      const response = await fetch(`/api/${service}/${action}`, { method: 'POST' })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      if (service === 'receiver') {
        receiverRunning.value = data.receiverRunning ?? receiverRunning.value
      } else {
        senderRunning.value = data.senderRunning ?? senderRunning.value
        if (data.senderInfo) senderInfo.value = data.senderInfo
      }
      await fetchStatus()
    } catch (error) {
      apiOk.value = false
    } finally {
      loading.value = false
    }
  }

  /**
   * 保存发送端目标与密钥，并在面板中给出明确的结果提示。
   * 配置值变化且发送端正在运行时，后端会自动重启发送端，此处同步提示已生效。
   * @author xiaogui
   * @since 2026-11-30 15:28:24
   */
  async function saveSenderConfig() {
    savingConfig.value = true
    configError.value = ''
    configMessage.value = ''
    try {
      const response = await fetch('/api/config/sender', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          host: configForm.value.host.trim(),
          key: configForm.value.key,
          port: configForm.value.port.trim()
        })
      })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      if (data.config) {
        config.value = data.config
        if (data.config.senderPort) configForm.value.port = String(data.config.senderPort)
      }
      await fetchStatus()
      const changed = data.changed || false
      if (!changed) configMessage.value = '配置与当前值相同，已确认保存'
      else if (senderRunning.value) configMessage.value = '配置已保存，发送端已自动重启并生效'
      else configMessage.value = '配置已保存'
      return changed
    } catch (error) {
      configError.value = '保存失败：' + error.message
      apiOk.value = false
      return false
    } finally {
      savingConfig.value = false
    }
  }

  /**
   * 保存接收端监听端口：留空回退默认 47831，端口变化且接收端运行时后端自动重启。
   * @returns {Promise<boolean>} 是否保存成功
   * @author xiaogui
   * @since 2026-11-30 22:56:02
   */
  async function saveReceiverPort() {
    savingReceiverPort.value = true
    receiverPortError.value = ''
    receiverPortMessage.value = ''
    try {
      const response = await fetch('/api/config/receiver-port', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ port: receiverPortForm.value.port.trim() })
      })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      if (!data.ok) throw new Error(data.message || '保存失败')
      if (data.config) config.value = data.config
      if (data.receiverPort) receiverPortForm.value.port = String(data.receiverPort)
      await fetchStatus()
      receiverPortMessage.value = data.changed
        ? (receiverRunning.value ? '端口已保存，接收端已重启并生效' : '端口已保存')
        : '端口与当前值相同，已确认保存'
      return true
    } catch (error) {
      receiverPortError.value = '保存失败：' + error.message
      apiOk.value = false
      return false
    } finally {
      savingReceiverPort.value = false
    }
  }

  /**
   * 检查当前输入的复制与截图热键是否合法、互冲或被系统占用。
   * 只调用后端校验接口，不落盘配置。
   * @returns {Promise<boolean>} 是否无冲突
   * @author xiaogui
   * @since 2026-11-30 16:36:22
   */
  async function checkHotkeys() {
    checkingHotkeys.value = true
    hotkeyError.value = ''
    try {
      const response = await fetch('/api/hotkeys/check', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          hotkey: hotkeyForm.value.hotkey.trim(),
          screenshotHotkey: hotkeyForm.value.screenshotHotkey.trim()
        })
      })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      hotkeyCheck.value = {
        ok: !!data.ok,
        message: data.message || '',
        conflicts: data.conflicts || []
      }
      return !!(data.ok)
    } catch (error) {
      hotkeyError.value = '检查失败：' + error.message
      apiOk.value = false
      return false
    } finally {
      checkingHotkeys.value = false
    }
  }

  /**
   * 保存复制与截图热键：后端会先做冲突校验，通过后才落盘；
   * 值变化且发送端运行时后端自动重启，发送端随即用新热键注册。
   * @returns {Promise<boolean>} 是否保存成功
   * @author xiaogui
   * @since 2026-11-30 16:36:24
   */
  async function saveHotkeys() {
    savingHotkeys.value = true
    hotkeyMessage.value = ''
    hotkeyError.value = ''
    try {
      const valid = await checkHotkeys()
      if (!valid) {
        hotkeyError.value = hotkeyCheck.value.message || '快捷键存在冲突，未保存'
        return false
      }
      const response = await fetch('/api/config/hotkeys', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          hotkey: hotkeyForm.value.hotkey.trim(),
          screenshotHotkey: hotkeyForm.value.screenshotHotkey.trim()
        })
      })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      if (!data.ok) throw new Error(data.message || '保存失败')
      if (data.config) config.value = data.config
      await fetchStatus()
      hotkeyMessage.value = data.changed
        ? (data.requiresRestart ? '热键已保存，重启发送端后生效' : '热键已保存并生效')
        : '热键与当前值相同，已确认保存'
      return true
    } catch (error) {
      hotkeyError.value = '保存失败：' + error.message
      apiOk.value = false
      return false
    } finally {
      savingHotkeys.value = false
    }
  }

  /**
   * 重新生成接收端密钥。生成前由界面完成二次告警确认。
   * 成功后立即刷新状态，让页面展示新密钥与各发送端断联情况。
   */
  async function regenerateReceiverKey() {
    regeneratingKey.value = true
    regenerateError.value = ''
    try {
      const response = await fetch('/api/config/receiver-key/regenerate', { method: 'POST' })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      if (!data.ok) throw new Error('后端未返回新密钥')
      if (data.config) config.value = data.config
      await fetchStatus()
      return true
    } catch (error) {
      regenerateError.value = '生成失败：' + error.message
      apiOk.value = false
      return false
    } finally {
      regeneratingKey.value = false
    }
  }

  /**
   * 切换配置存储目录：后端会迁移 clipbridge.settings.json 并写入用户目录指针文件。
   * 是否需要重启由后端结合配置值变化与服务运行状态判定。
   * @author xiaogui
   * @since 2026-11-30 14:40:20
   */
  async function changeStorageDirectory(path) {
    savingStorage.value = true
    storageError.value = ''
    storageMessage.value = ''
    requiresRestart.value = false
    try {
      const response = await fetch('/api/storage/change', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ path })
      })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      if (!data.ok) throw new Error(data.message || '迁移失败')
      if (data.storage) {
        storage.value = data.storage
        storagePathInput.value = data.storage.directory || ''
      }
      if (data.config) config.value = data.config
      storageMessage.value = data.message || '存储目录已切换'
      requiresRestart.value = !!data.requiresRestart
      await fetchStatus()
      return true
    } catch (error) {
      storageError.value = '迁移失败：' + error.message
      apiOk.value = false
      return false
    } finally {
      savingStorage.value = false
    }
  }

  /**
   * 在资源管理器中打开指定目录，方便核对迁移后的文件。
   * @author xiaogui
   * @since 2026-11-30 14:40:22
   */
  async function openStorageFolder(path) {
    try {
      const response = await fetch('/api/storage/open', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ path })
      })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      if (!data.ok) throw new Error(data.message || '打开失败')
      return true
    } catch (error) {
      storageError.value = '打开目录失败：' + error.message
      return false
    }
  }

  /**
   * 弹出 Windows 目录选择框，选中后回填输入框；用户取消时保持原值。
   * @author xiaogui
   * @since 2026-11-30 14:50:32
   */
  async function browseStorageDirectory() {
    browsingStorage.value = true
    storageError.value = ''
    try {
      const response = await fetch('/api/storage/browse', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ path: storagePathInput.value || storage.value.directory || '' })
      })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      if (!data.ok) {
        if (data.cancelled) return null
        throw new Error(data.message || '目录选择失败')
      }
      storagePathInput.value = data.path
      return data.path
    } catch (error) {
      storageError.value = '目录选择失败：' + error.message
      return null
    } finally {
      browsingStorage.value = false
    }
  }

  /**
   * 读取指定角色的日志末尾若干行，供配置页预览；不参与全局状态轮询。
   * 自动刷新时传入 silent=true，避免按钮闪烁与错误提示反复出现。
   * @param {string} kind 日志类型：receiver 或 sender
   * @param {number} lines 最多返回行数
   * @param {boolean} silent 是否静默刷新
   * @author xiaogui
   * @since 2026-11-30 15:28:25
   */
  async function fetchLogs(kind, lines = 120, silent = false) {
    if (!silent) {
      logsLoading.value = true
      logsError.value = ''
    }
    try {
      const response = await fetch(`/api/logs?kind=${kind}&lines=${lines}`, { cache: 'no-store' })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      logs.value[kind] = {
        lines: data.lines || [],
        path: data.path || '',
        directory: data.directory || '',
        exists: !!data.exists
      }
      return true
    } catch (error) {
      if (!silent) logsError.value = '日志读取失败：' + error.message
      return false
    } finally {
      if (!silent) logsLoading.value = false
    }
  }

  /**
   * 在资源管理器中打开指定日志所在目录。
   * @param {string} kind 日志类型：receiver 或 sender
   * @author xiaogui
   * @since 2026-11-30 15:04:14
   */
  async function openLogFolder(kind) {
    try {
      const response = await fetch('/api/logs/open', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ kind })
      })
      if (!response.ok) throw new Error('HTTP ' + response.status)
      const data = await response.json()
      if (!data.ok) throw new Error(data.message || '打开失败')
      return true
    } catch (error) {
      logsError.value = '打开日志目录失败：' + error.message
      return false
    }
  }

  function restartTimer() {
    if (timer) clearInterval(timer)
    timer = setInterval(fetchStatus, intervalMs.value)
  }

  watch(intervalMs, restartTimer)
  onMounted(() => { fetchUiState(); fetchStatus(); restartTimer() })
  onUnmounted(() => { if (timer) clearInterval(timer) })

  return {
    senders, receivers, onlineCount, apiOk, loaded, loading, lastUpdate, intervalMs,
    hasOnline, newestHeartbeat, receiverRunning, senderRunning, senderInfo, senderDetail, stats, trend,
    config, configForm, savingConfig, configError, configMessage,
    receiverPortForm, savingReceiverPort, receiverPortError, receiverPortMessage, saveReceiverPort,
    hotkeyForm, hotkeyCheck, checkingHotkeys, savingHotkeys, hotkeyMessage, hotkeyError, checkHotkeys, saveHotkeys,
    storage, storagePathInput, browsingStorage, savingStorage, storageMessage, storageError, requiresRestart,
    changeStorageDirectory, openStorageFolder, browseStorageDirectory,
    logs, logsLoading, logsError, fetchLogs, openLogFolder,
    uiState, uiStateLoaded, fetchUiState, saveUiState,
    closeBehaviorForm, closeBehaviorMessage, closeBehaviorError, saveCloseBehavior,
    closeDialogVisible, exitApplication, minimizeToTray,
    regeneratingKey, regenerateError, fetchStatus, saveSenderConfig, regenerateReceiverKey,
    startReceiver: () => setService('receiver', 'start'),
    stopReceiver: () => setService('receiver', 'stop'),
    startSender: () => setService('sender', 'start'),
    stopSender: () => setService('sender', 'stop')
  }
}
