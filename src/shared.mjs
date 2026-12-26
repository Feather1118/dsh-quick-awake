/** Pure helpers shared by the Host half, the browser half, and unit tests. */

export const RPC_CHANNEL = '/quick-awake'

export const RPC = Object.freeze({
  REPORT_ACTIVE: 'reportActive',
  GET_STATE: 'getState',
  APPLY: 'apply',
  SYNC: 'sync',
})

export const DEFAULT_SHORTCUT = 'Win+Shift+Z'
export const DEFAULT_ENABLED = true
/** Defaults applied to sessions created from the floating window. */
export const DEFAULT_AGENT_PRESET = 'chat'
export const DEFAULT_MODEL_KEY = ''
export const DEFAULT_REASONING_EFFORT = 'low'
export const MAX_PROMPT_CHARS = 50000
/** Appended to ordinary prompts so the answer fits the tiny reply card. */
export const BRIEF_ANSWER_NOTE = '（小窗速答：请尽量简短，不超过 60 字。）'
export const MAX_REPLY_CHARS = 600

/** DSH theme tokens copied into the standalone quick window. */
export const TOKEN_NAMES = Object.freeze([
  '--dsw-alias-bg-overlay',
  '--dsw-alias-bg-layer-1',
  '--dsw-alias-bg-base',
  '--dsw-alias-border-l1',
  '--dsw-alias-border-l2',
  '--dsw-alias-brand-primary',
  '--dsw-alias-label-primary',
  '--dsw-alias-label-secondary',
  '--dsw-alias-state-error-primary',
  '--dsw-alias-state-success-primary',
  '--dsw-alias-state-warn-primary',
  '--dsw-alias-state-idle-primary',
])

const MODIFIER_ORDER = ['Win', 'Ctrl', 'Alt', 'Shift']

const SPECIAL_KEYS = Object.freeze({
  SPACE: 'Space',
  ENTER: 'Enter',
  RETURN: 'Enter',
  TAB: 'Tab',
  BACKSPACE: 'Backspace',
  DELETE: 'Delete',
  INSERT: 'Insert',
  HOME: 'Home',
  END: 'End',
  PAGEUP: 'PageUp',
  PAGEDOWN: 'PageDown',
  UP: 'Up',
  DOWN: 'Down',
  LEFT: 'Left',
  RIGHT: 'Right',
  ESC: 'Esc',
  ESCAPE: 'Esc',
})

function fail(code) {
  return { ok: false, code }
}

/**
 * Validate and canonicalize a shortcut such as "win+shift+z" to "Win+Shift+Z".
 * A shortcut needs one main key and at least one non-Shift modifier, so a plain
 * letter or Shift+letter can never be registered as a system-wide hotkey.
 *
 * @param {unknown} input
 * @returns {{ ok: true, canonical: string, electron: string } | { ok: false, code: string }}
 */
export function validateShortcut(input) {
  if (typeof input !== 'string') return fail('invalid-shortcut')
  const raw = input.trim()
  if (raw === '' || raw.length > 64) return fail('invalid-shortcut')
  const parts = raw.split('+').map(part => part.trim()).filter(Boolean)
  if (parts.length < 2 || parts.length > 6) return fail('invalid-shortcut')

  const modifiers = new Set()
  let main = ''
  for (const part of parts) {
    const lower = part.toLowerCase()
    let modifier = null
    if (['win', 'super', 'meta', 'cmd', 'command'].includes(lower)) modifier = 'Win'
    else if (['ctrl', 'control'].includes(lower)) modifier = 'Ctrl'
    else if (['alt', 'option'].includes(lower)) modifier = 'Alt'
    else if (lower === 'shift') modifier = 'Shift'
    if (modifier !== null) {
      if (modifiers.has(modifier)) return fail('invalid-shortcut')
      modifiers.add(modifier)
      continue
    }
    if (main !== '') return fail('invalid-shortcut')
    const upper = part.toUpperCase()
    if (/^[A-Z]$/.test(upper)) main = upper
    else if (/^[0-9]$/.test(upper)) main = upper
    else if (/^F([1-9]|1[0-9]|2[0-4])$/.test(upper)) main = upper
    else if (SPECIAL_KEYS[upper] !== undefined) main = SPECIAL_KEYS[upper]
    else return fail('invalid-shortcut')
  }

  if (main === '' || modifiers.size === 0) return fail('invalid-shortcut')
  if (![...modifiers].some(modifier => modifier !== 'Shift')) return fail('invalid-shortcut')
  const canonical = [...MODIFIER_ORDER.filter(modifier => modifiers.has(modifier)), main].join('+')
  return { ok: true, canonical, electron: canonical.replace(/(^|\+)Win(?=\+|$)/, '$1Super') }
}

/** Electron spells the Windows modifier "Super"; the settings page shows "Win". */
export function toElectronAccelerator(canonical) {
  return canonical.replace(/(^|\+)Win(?=\+|$)/, '$1Super')
}

export function formatShortcutForDisplay(canonical) {
  return typeof canonical === 'string' ? canonical.split('+').join(' + ') : ''
}

function isPureModifier(event) {
  const key = typeof event.key === 'string' ? event.key : ''
  if (['Shift', 'Control', 'Alt', 'Meta', 'AltGraph', 'OS', 'CapsLock'].includes(key)) return true
  const code = typeof event.code === 'string' ? event.code : ''
  return /^(Shift|Control|Alt|Meta|OS)(Left|Right)$/.test(code)
}

/**
 * Turn a real keyboard event into a canonical shortcut while the recorder is
 * listening. Pure modifier presses return undefined (keep listening); a full
 * but invalid combination returns null (show the format hint).
 *
 * @param {{ key?: string, code?: string, metaKey?: boolean, ctrlKey?: boolean, altKey?: boolean, shiftKey?: boolean }} event
 * @returns {string | null | undefined}
 */
export function shortcutFromKeyEvent(event) {
  if (isPureModifier(event)) return undefined
  const modifiers = []
  if (event.metaKey) modifiers.push('Win')
  if (event.ctrlKey) modifiers.push('Ctrl')
  if (event.altKey) modifiers.push('Alt')
  if (event.shiftKey) modifiers.push('Shift')

  let main = ''
  const code = typeof event.code === 'string' ? event.code : ''
  const key = typeof event.key === 'string' ? event.key : ''
  if (/^Key[A-Z]$/.test(code)) main = code.slice(3)
  else if (/^Digit[0-9]$/.test(code)) main = code.slice(5)
  else if (/^F([1-9]|1[0-9]|2[0-4])$/.test(code)) main = code
  else {
    const alias = {
      ' ': 'Space',
      Enter: 'Enter',
      Tab: 'Tab',
      Backspace: 'Backspace',
      Delete: 'Delete',
      Insert: 'Insert',
      Home: 'Home',
      End: 'End',
      PageUp: 'PageUp',
      PageDown: 'PageDown',
      ArrowUp: 'Up',
      ArrowDown: 'Down',
      ArrowLeft: 'Left',
      ArrowRight: 'Right',
    }
    main = alias[key] ?? ''
  }
  if (main === '') return null
  const result = validateShortcut([...modifiers, main].join('+'))
  return result.ok ? result.canonical : null
}

/** Volatile Config fields can arrive as live Volatile<T> wrappers; read both shapes. */
function configValue(value) {
  return value !== null && typeof value === 'object' && typeof value.get === 'function' ? value.get() : value
}

/** Live settings view over the Host's loader config. */
export function settingsOf(config = {}) {
  const read = key => configValue(config?.[key])
  return {
    get enabled() {
      return read('enabled') !== false
    },
    get shortcut() {
      const value = read('shortcut')
      if (typeof value !== 'string' || value.trim() === '') return DEFAULT_SHORTCUT
      const result = validateShortcut(value)
      return result.ok ? result.canonical : value
    },
    get agentPreset() {
      const value = read('agentPreset')
      return typeof value === 'string' && value.trim() !== '' ? value.trim() : DEFAULT_AGENT_PRESET
    },
    get model() {
      const value = read('model')
      return typeof value === 'string' ? value.trim() : DEFAULT_MODEL_KEY
    },
    get reasoningEffort() {
      const value = read('reasoningEffort')
      return typeof value === 'string' ? value.trim() : DEFAULT_REASONING_EFFORT
    },
  }
}

/** Copy only known theme tokens with bounded string values. */
export function sanitizeTokens(input) {
  if (input === null || typeof input !== 'object') return null
  const output = {}
  for (const name of TOKEN_NAMES) {
    const value = input[name]
    if (typeof value === 'string') {
      const trimmed = value.trim().slice(0, 240)
      if (trimmed !== '') output[name] = trimmed
    }
  }
  return Object.keys(output).length === 0 ? null : output
}

/** Strip control characters from a label reported by the page. */
export function cleanLabel(input, maxLength) {
  if (typeof input !== 'string') return ''
  return input.replace(/[\u0000-\u001f\u007f]/g, ' ').replace(/\s+/g, ' ').trim().slice(0, maxLength)
}

/**
 * Add the short-answer hint to an ordinary prompt. Slash commands stay byte-for-byte
 * intact (appending text would break command parsing); empty input stays empty.
 */
export function composePromptText(text, mode = 'brief') {
  if (typeof text !== 'string') return ''
  const trimmedStart = text.replace(/^\s+/, '')
  if (trimmedStart === '' || trimmedStart.startsWith('/')) return text
  if (mode === 'normal') return text
  const note = mode === 'detail' ? '（请详细分析，并说明关键步骤。）' : BRIEF_ANSWER_NOTE
  return text.replace(/\s+$/, '') + '\n\n' + note
}

/** Collapse whitespace in an assistant reply and bound the value sent to the companion. */
export function normalizeReplyText(text) {
  if (typeof text !== 'string') return ''
  let value = text.replace(/\r\n?/g, '\n').replace(/[ \t]+\n/g, '\n').replace(/\n{3,}/g, '\n\n').trim()
  if (value.length > MAX_REPLY_CHARS) value = value.slice(0, MAX_REPLY_CHARS) + '…'
  return value
}

/**
 * `wait` returns newest-first assistant/message frames. Join only their visible
 * text blocks (not reasoning or tool-call blocks); the newest non-empty one wins.
 */
export function extractAssistantReply(records, limit = MAX_REPLY_CHARS) {
  if (!Array.isArray(records)) return ''
  for (const record of records) {
    const event = record?.event ?? record
    if (event?.type !== 'assistant/message') continue
    const content = event?.data?.message?.content
    if (!Array.isArray(content)) continue
    const text = content
      .filter(block => block?.type === 'text' && typeof block.text === 'string')
      .map(block => block.text)
      .join('')
    const clean = limit === MAX_REPLY_CHARS
      ? normalizeReplyText(text)
      : text.length > limit ? text.slice(0, limit) + '…' : text.trim()
    if (clean !== '') return clean
  }
  return ''
}

function usageCount(value) {
  return typeof value === 'number' && Number.isFinite(value) && value > 0 ? Math.round(value) : 0
}

/**
 * Sum the provider-reported token usage of the newest turn.
 * `records` are session event entries ({ event: { type, data } }) from sessionController.events.
 * Only `assistant/message` events with a usage sample participate; every step of the same turn
 * is added, older turns and non-usage events are ignored.
 * @returns {{turn:number,tokens:number,input:number,output:number,cacheRead:number,cacheWrite:number}|null}
 */
export function extractLastTurnUsage(records) {
  if (!Array.isArray(records)) return null
  const entries = []
  for (const record of records) {
    const event = record?.event
    if (event?.type !== 'assistant/message') continue
    const data = event.data
    if (!data || typeof data.turn !== 'number' || !Number.isFinite(data.turn)) continue
    const usage = data.usage
    if (!usage || typeof usage !== 'object') continue
    entries.push({ turn: data.turn, usage })
  }
  if (entries.length === 0) return null
  let turn = entries[0].turn
  for (const entry of entries) if (entry.turn > turn) turn = entry.turn
  let input = 0
  let output = 0
  let cacheRead = 0
  let cacheWrite = 0
  let steps = 0
  for (const entry of entries) {
    if (entry.turn !== turn) continue
    steps += 1
    input += usageCount(entry.usage.inputTokens)
    output += usageCount(entry.usage.outputTokens)
    cacheRead += usageCount(entry.usage.cacheReadTokens)
    cacheWrite += usageCount(entry.usage.cacheWriteTokens)
  }
  if (steps === 0) return null
  return { turn, steps, tokens: input + output + cacheRead + cacheWrite, input, output, cacheRead, cacheWrite }
}
