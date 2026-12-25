import test from 'node:test'
import assert from 'node:assert/strict'
import {
  DEFAULT_SHORTCUT,
  DEFAULT_AGENT_PRESET,
  DEFAULT_REASONING_EFFORT,
  BRIEF_ANSWER_NOTE,
  RPC,
  RPC_CHANNEL,
  composePromptText,
  extractAssistantReply,
  extractLastTurnUsage,
  normalizeReplyText,
  sanitizeTokens,
  settingsOf,
  shortcutFromKeyEvent,
  validateShortcut,
} from '../src/shared.mjs'

test('composePromptText appends the short-answer hint but leaves slash commands intact', () => {
  const normal = composePromptText('今天天气怎么样？')
  assert.equal(normal, '今天天气怎么样？\n\n' + BRIEF_ANSWER_NOTE)
  assert.equal(composePromptText('  /compact  '), '  /compact  ')
  assert.equal(composePromptText(''), '')
  assert.equal(composePromptText('   '), '   ')
})

test('extractAssistantReply returns only visible text blocks from the newest assistant message', () => {
  const records = [
    { type: 'event', event: { type: 'assistant/message', data: { message: { content: [
      { type: 'reasoning', text: 'internal thought' },
      { type: 'tool-call', id: 't1', name: 'read', arguments: '{}' },
      { type: 'text', text: ' 好的，' },
      { type: 'text', text: '已完成。 ' },
    ] } } } },
    { type: 'event', event: { type: 'assistant/message', data: { message: { content: [
      { type: 'text', text: 'older message' },
    ] } } } },
  ]
  assert.equal(extractAssistantReply(records), '好的，已完成。')
  assert.equal(extractAssistantReply([{ type: 'event', event: { type: 'assistant/message', data: { message: { content: [{ type: 'tool-call' }] } } } }]), '')
  assert.equal(extractAssistantReply(null), '')
})

test('normalizeReplyText collapses CRLF and excessive blank lines and bounds the reply', () => {
  assert.equal(normalizeReplyText('a\r\n\r\n\r\n\r\nb  \r\n'), 'a\n\nb')
  assert.equal(normalizeReplyText('x'.repeat(700)).length, 601)
})

test('the RPC channel is absolute and every endpoint is one valid route segment', () => {
  // dsh-client-connection requires /^\/[A-Za-z0-9._~-]+$/ for channels and
  // [A-Za-z0-9_$.-]+ per endpoint; a missing slash used to fail client-side.
  assert.match(RPC_CHANNEL, /^\/[A-Za-z0-9._~-]+$/)
  for (const endpoint of Object.values(RPC)) {
    assert.match(endpoint, /^[A-Za-z0-9_$.-]+$/)
  }
})

test('the default shortcut is valid and keeps Win+Z-like typing intact', () => {
  const result = validateShortcut(DEFAULT_SHORTCUT)
  assert.equal(result.ok, true)
  assert.equal(result.canonical, 'Win+Shift+Z')
  assert.equal(result.electron, 'Super+Shift+Z')
})

test('validateShortcut canonicalizes aliases and modifier order', () => {
  assert.deepEqual(validateShortcut('shift+ctrl+alt+z'), {
    ok: true,
    canonical: 'Ctrl+Alt+Shift+Z',
    electron: 'Ctrl+Alt+Shift+Z',
  })
  const superKey = validateShortcut('Super+Z')
  assert.equal(superKey.ok, true)
  assert.equal(superKey.canonical, 'Win+Z')
})

test('validateShortcut refuses plain keys, shift-only chords, duplicates and junk', () => {
  for (const input of ['Z', 'Shift+Z', 'Ctrl+Ctrl+Z', 'Ctrl+Z+Q', 'not-a-key', '', null, 42]) {
    assert.equal(validateShortcut(input).ok, false, String(input))
  }
})

test('shortcutFromKeyEvent reads physical key codes and Win as metaKey', () => {
  assert.equal(
    shortcutFromKeyEvent({ key: 'Z', code: 'KeyZ', metaKey: true, shiftKey: true, ctrlKey: false, altKey: false }),
    'Win+Shift+Z',
  )
  assert.equal(
    shortcutFromKeyEvent({ key: 'F8', code: 'F8', metaKey: false, shiftKey: false, ctrlKey: true, altKey: true }),
    'Ctrl+Alt+F8',
  )
  assert.equal(
    shortcutFromKeyEvent({ key: ' ', code: 'Space', metaKey: true, shiftKey: false, ctrlKey: false, altKey: false }),
    'Win+Space',
  )
})

test('shortcutFromKeyEvent ignores pure modifiers and rejects bare keys', () => {
  assert.equal(shortcutFromKeyEvent({ key: 'Shift', code: 'ShiftLeft', shiftKey: true }), undefined)
  assert.equal(shortcutFromKeyEvent({ key: 'Meta', code: 'MetaLeft', metaKey: true }), undefined)
  assert.equal(shortcutFromKeyEvent({ key: 'z', code: 'KeyZ' }), null)
  assert.equal(shortcutFromKeyEvent({ key: 'z', code: 'KeyZ', shiftKey: true }), null)
})

test('settingsOf unwraps volatile getters and reads a disabled flag', () => {
  const settings = settingsOf({
    enabled: { get: () => false },
    shortcut: { get: () => 'win+shift+z' },
  })
  assert.equal(settings.enabled, false)
  assert.equal(settings.shortcut, 'Win+Shift+Z')
  assert.equal(settingsOf({}).enabled, true)
  assert.equal(settingsOf({}).shortcut, DEFAULT_SHORTCUT)
})

test('sanitizeTokens keeps only known bounded tokens', () => {
  const tokens = sanitizeTokens({
    '--dsw-alias-bg-overlay': 'rgb(30, 30, 34)',
    '--dsw-alias-label-primary': '  #f4f4f5  ',
    '--evil': 'red',
    '--dsw-alias-brand-primary': 42,
  })
  assert.deepEqual(tokens, {
    '--dsw-alias-bg-overlay': 'rgb(30, 30, 34)',
    '--dsw-alias-label-primary': '#f4f4f5',
  })
  assert.equal(sanitizeTokens(null), null)
  assert.equal(sanitizeTokens({}), null)
})

test('settingsOf exposes the new-session defaults (chat / default model / low effort)', () => {
  const empty = settingsOf({})
  assert.equal(empty.agentPreset, DEFAULT_AGENT_PRESET)
  assert.equal(empty.agentPreset, 'chat')
  assert.equal(empty.model, '')
  assert.equal(empty.reasoningEffort, DEFAULT_REASONING_EFFORT)
  assert.equal(empty.reasoningEffort, 'low')
  const custom = settingsOf({ agentPreset: { get: () => 'standard' }, model: { get: () => ' deepseek-official::deepseek-flash ' }, reasoningEffort: { get: () => 'high' } })
  assert.equal(custom.agentPreset, 'standard')
  assert.equal(custom.model, 'deepseek-official::deepseek-flash')
  assert.equal(custom.reasoningEffort, 'high')
  // An explicitly empty effort means "follow the model default"; it must not fall back to low.
  assert.equal(settingsOf({ agentPreset: { get: () => '  ' }, reasoningEffort: { get: () => '' } }).reasoningEffort, '')
  assert.equal(settingsOf({ agentPreset: { get: () => '  ' } }).agentPreset, 'chat')
})

test('extractLastTurnUsage sums every assistant step of the newest turn (and ignores older turns)', () => {
  const event = (type, data) => ({ type: 'event', event: { type, data } })
  const records = [
    event('user/message', { turn: 1 }),
    event('assistant/message', { turn: 1, step: 1, usage: { inputTokens: 100, outputTokens: 10 } }),
    event('user/message', { turn: 2 }),
    event('assistant/message', { turn: 2, step: 1, message: { content: [] }, usage: { inputTokens: 460, outputTokens: 39, cacheReadTokens: 1000, cacheWriteTokens: 20, totalTokens: 1519 } }),
    event('assistant/message', { turn: 2, step: 2, message: { content: [] }, usage: { inputTokens: 500, outputTokens: 123, cacheReadTokens: 0, cacheWriteTokens: 0, totalTokens: 623 } }),
    event('assistant/message', { turn: 2, step: 3, message: { content: [] } }),
  ]
  const usage = extractLastTurnUsage(records)
  assert.equal(usage.turn, 2)
  assert.equal(usage.steps, 2)
  assert.equal(usage.input, 960)
  assert.equal(usage.output, 162)
  assert.equal(usage.cacheRead, 1000)
  assert.equal(usage.cacheWrite, 20)
  assert.equal(usage.tokens, 2142)
  assert.equal(extractLastTurnUsage([event('user/message', { turn: 1 })]), null)
  assert.equal(extractLastTurnUsage([]), null)
  assert.equal(extractLastTurnUsage(null), null)
  const only = extractLastTurnUsage([event('assistant/message', { turn: 4, step: 1, usage: { inputTokens: 460, outputTokens: 39 } })])
  assert.deepEqual(only, { turn: 4, steps: 1, tokens: 499, input: 460, output: 39, cacheRead: 0, cacheWrite: 0 })
})
