<script setup>
/**
 * 轻量 Markdown 渲染组件：用于展示 Release 更新说明。
 * 先转义原始 HTML，再解析标题、列表、引用、代码块、粗体、行内代码与链接，避免直接注入外部 HTML。
 * @author xiaogui
 * @since 2026-11-30 23:48:00
 */
import { computed } from 'vue'

const props = defineProps({
  markdown: { type: String, default: '' },
  maxHeight: { type: String, default: '220px' }
})

/** HTML 转义，外部 Markdown 不允许直接携带标签。 */
function escapeHtml(value) {
  return String(value)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;')
}

/** 渲染行内 Markdown；链接仅允许 http/https。 */
function renderInline(value) {
  return escapeHtml(value)
    .replace(/`([^`]+)`/g, '<code>$1</code>')
    .replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>')
    .replace(/\*([^*]+)\*/g, '<em>$1</em>')
    .replace(/\[([^\]]+)\]\(([^)\s]+)\)/g, (match, text, url) => {
      const normalized = url.replace(/&amp;/g, '&')
      if (!/^https?:\/\//i.test(normalized)) return match
      return `<a href="${escapeHtml(normalized)}" target="_blank" rel="noopener noreferrer">${text}</a>`
    })
}

/** 渲染块级 Markdown。 */
function renderMarkdown(source) {
  const lines = String(source || '').replace(/\r\n?/g, '\n').split('\n')
  const output = []
  let index = 0
  while (index < lines.length) {
    const line = lines[index]
    if (!line.trim()) { index++; continue }

    if (line.trimStart().startsWith('```')) {
      const blocks = []
      index++
      while (index < lines.length && !lines[index].trimStart().startsWith('```')) {
        blocks.push(escapeHtml(lines[index]))
        index++
      }
      index++
      output.push(`<pre><code>${blocks.join('\n')}</code></pre>`)
      continue
    }

    const heading = line.match(/^\s{0,3}(#{1,6})\s+(.*)$/)
    if (heading) {
      const level = heading[1].length
      output.push(`<h${level}>${renderInline(heading[2])}</h${level}>`)
      index++
      continue
    }

    if (/^\s*(-{3,}|\*{3,}|_{3,})\s*$/.test(line)) {
      output.push('<hr />')
      index++
      continue
    }

    if (/^\s*>\s?/.test(line)) {
      const quote = []
      while (index < lines.length && /^\s*>\s?/.test(lines[index])) {
        quote.push(renderInline(lines[index].replace(/^\s*>\s?/, '')))
        index++
      }
      output.push(`<blockquote>${quote.join('<br />')}</blockquote>`)
      continue
    }

    if (/^\s*[-*+]\s+/.test(line)) {
      const items = []
      while (index < lines.length && /^\s*[-*+]\s+/.test(lines[index])) {
        items.push(`<li>${renderInline(lines[index].replace(/^\s*[-*+]\s+/, ''))}</li>`)
        index++
      }
      output.push(`<ul>${items.join('')}</ul>`)
      continue
    }

    if (/^\s*\d+\.\s+/.test(line)) {
      const items = []
      while (index < lines.length && /^\s*\d+\.\s+/.test(lines[index])) {
        items.push(`<li>${renderInline(lines[index].replace(/^\s*\d+\.\s+/, ''))}</li>`)
        index++
      }
      output.push(`<ol>${items.join('')}</ol>`)
      continue
    }

    const paragraph = []
    while (
      index < lines.length && lines[index].trim()
      && !/^\s*(#{1,6})\s+/.test(lines[index])
      && !/^\s*[-*+]\s+/.test(lines[index])
      && !/^\s*\d+\.\s+/.test(lines[index])
      && !/^\s*>\s?/.test(lines[index])
      && !lines[index].trimStart().startsWith('```')
    ) {
      paragraph.push(renderInline(lines[index]))
      index++
    }
    if (paragraph.length) output.push(`<p>${paragraph.join('<br />')}</p>`)
  }
  return output.join('')
}

const html = computed(() => renderMarkdown(props.markdown))
</script>

<template>
  <div class="markdown" :style="{ maxHeight }" v-html="html" />
</template>

<style scoped>
.markdown {
  overflow-y: auto;
  overflow-x: hidden;
  padding-right: 8px;
  font-size: 13px;
  line-height: 1.6;
  color: var(--color-muted-foreground);
}
.markdown::-webkit-scrollbar { width: 8px; }
.markdown::-webkit-scrollbar-thumb { background: var(--color-border); border-radius: 8px; }
.markdown :deep(h1),
.markdown :deep(h2),
.markdown :deep(h3),
.markdown :deep(h4),
.markdown :deep(h5),
.markdown :deep(h6) {
  margin: 12px 0 6px;
  font-family: var(--font-head);
  font-size: 14px;
  color: var(--color-foreground);
}
.markdown :deep(h1:first-child),
.markdown :deep(h2:first-child),
.markdown :deep(h3:first-child) { margin-top: 0; }
.markdown :deep(p) { margin: 0 0 10px; }
.markdown :deep(ul),
.markdown :deep(ol) { margin: 0 0 10px; padding-left: 20px; }
.markdown :deep(li) { margin: 2px 0; }
.markdown :deep(blockquote) {
  margin: 8px 0;
  padding: 6px 12px;
  border-left: 3px solid var(--color-primary);
  background: #16A34A12;
}
.markdown :deep(code) {
  font-family: var(--font-head);
  font-size: 12px;
  padding: 1px 5px;
  border-radius: 4px;
  background: var(--color-muted);
  color: var(--color-foreground);
}
.markdown :deep(pre) {
  margin: 8px 0;
  padding: 10px 12px;
  overflow-x: auto;
  border: 1px solid var(--color-border);
  border-radius: 8px;
  background: var(--color-background);
}
.markdown :deep(pre code) { padding: 0; background: transparent; }
.markdown :deep(a) { color: var(--color-secondary); text-decoration: underline; }
.markdown :deep(hr) { border: none; border-top: 1px solid var(--color-border); margin: 12px 0; }
.markdown :deep(strong) { color: var(--color-foreground); }
</style>
