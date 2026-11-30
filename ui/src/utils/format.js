/**
 * 通用格式化工具：供各页面展示字节大小与心跳时间，避免重复实现。
 */

/** 把字节数格式化为 B / KB / MB / GB，保留一位小数（B 为整数）。 */
export function formatBytes(value) {
  const n = Number(value) || 0
  if (n < 1024) return `${Math.round(n)} B`
  const units = ['KB', 'MB', 'GB']
  let size = n / 1024
  let unit = 0
  while (size >= 1024 && unit < units.length - 1) {
    size /= 1024
    unit += 1
  }
  return `${size.toFixed(1)} ${units[unit]}`
}

/** 把 UTC 时间字符串转为本地 24 小时制时间，无效值返回占位符。 */
export function formatTime(value) {
  if (!value) return '—'
  const date = new Date(value)
  return isNaN(date.getTime()) ? '—' : date.toLocaleTimeString('zh-CN', { hour12: false })
}
