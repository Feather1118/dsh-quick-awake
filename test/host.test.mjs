import test from 'node:test'
import assert from 'node:assert/strict'
import { setTimeout as delay } from 'node:timers/promises'
import { QuickAwakeHost } from '../index.js'
import { RPC, composePromptText } from '../src/shared.mjs'

const owner = { principal: { kind: 'owner' } }
function setup(overrides = {}) {
  const requests = []
  const api = {
    list: async () => ({ items: [] }),
    events: async () => ({ records: [] }),
    state: async () => ({ cursor: 5, running: false }),
    prompt: async request => { requests.push(request); return { accepted: true } },
    wait: () => new Promise(() => {}),
    ...overrides,
  }
  const host = new QuickAwakeHost({ sessionController: api }, {})
  host.options.loaded = true
  const view = (sessionId, cwd) => host.handleRpc(RPC.REPORT_ACTIVE, { sessionId, cwd }, null, owner)
  const frame = (id, data) => host.onStream({ agent: { session: { id } }, frame: { attemptId: 't', ...data } })
  const chunk = (index, text, type = 'text-delta') => frame('A', { type: 'chunk', index, chunk: { type, text } })
  return { host, requests, view, frame, chunk }
}

test('follow switches abort reply and suppress stale text', async () => {
  const { host, view, frame, chunk } = setup()
  await view('A')
  await host.submitText('test', 'A')
  const signal = host.replyAbort.signal
  frame('A', { type: 'start' })
  chunk(0, 'late')
  await view('B')
  assert.equal(signal.aborted, true)
  await delay(100)
  assert.equal(host.snapshot().reply, null)
  assert.equal(host.target.sessionId, 'B')
})

test('explicit pin survives page changes', async () => {
  const { host, view } = setup()
  await view('B')
  host.sessions = [{ sessionId: 'A', title: 'A' }]
  await host.selectSession('A')
  await host.submitText('test', 'A')
  await view('C')
  assert.equal(host.snapshot().reply.sessionId, 'A')
})

test('stale submit and change during state read do not enqueue', async () => {
  const gate = Promise.withResolvers()
  const { host, requests, view } = setup({ state: () => gate.promise })
  await view('A')
  assert.equal((await host.submitText('x', 'B')).ok, false)
  const sent = host.submitText('x', 'A')
  await view('B')
  gate.resolve({ cursor: 4 })
  assert.equal((await sent).ok, false)
  assert.equal(requests.length, 0)
})

test('late acceptance cannot resurrect an old reply even after A-B-A', async () => {
  const gate = Promise.withResolvers()
  const started = Promise.withResolvers()
  const { host, view } = setup({ prompt: () => { started.resolve(); return gate.promise } })
  await view('A')
  const result = host.submitText('test', 'A')
  await started.promise
  await view('B')
  await view('A')
  gate.resolve({ accepted: true })
  assert.equal((await result).value.detached, true)
  assert.equal(host.reply, null)
})

test('preview only includes visible text and final result supersedes it', async () => {
  const gate = Promise.withResolvers()
  const { host, view, frame, chunk } = setup({ wait: () => gate.promise })
  await view('A')
  await host.submitText('test', 'A')
  frame('A', { type: 'start' })
  chunk(0, 'hidden', 'reasoning-delta')
  chunk(1, 'tool', 'tool-call-delta')
  frame('B', { type: 'chunk', index: 2, chunk: { type: 'text-delta', text: 'B' } })
  chunk(2, 'hello')
  await delay(110)
  assert.equal(host.reply.text, 'hello')
  chunk(3, 'late')
  const text = 'abc'.repeat(500)
  const event = { type: 'assistant/message', data: { message: { content: [{ type: 'text', text }] } } }
  gate.resolve({ reason: 'idle', output: { records: [{ event }] } })
  await delay(110)
  assert.equal(host.reply.text, text)
  assert.equal(host.reply.status, 'done')
})

test('busy sessions skip preview, unknown cursor never replays history', async () => {
  for (const state of [{ running: true, cursor: 4 }, {}]) {
    const { host, view } = setup({ state: async () => state })
    await view('A')
    await host.submitText('x', 'A')
    assert.equal(host.preview, null)
    assert.equal(host.reply.status, state.running ? 'thinking' : 'notice')
  }
})

test('workspace lookup retains repeated spaces and older sessions outside picker', async () => {
  const cwd = 'D:/A  folder/' + 'long/'.repeat(75)
  const items = Array.from({ length: 22 }, (_, i) => ({ sessionId: String(i), updatedAt: i, cwd: i ? 'D:/B' : cwd }))
  let created
  const { host, view } = setup({ list: async () => ({ items }), create: async data => { created = data; return { sessionId: 'new' } } })
  await view('0')
  await host.newSession()
  assert.equal(created.cwd, cwd)
  assert.equal(host.sessions.length, 20)
  assert.equal(host.reply.status, 'notice')
})

test('unknown project never silently falls back to an unrelated directory', async () => {
  const { host, view } = setup({ list: async () => ({ items: [{ sessionId: 'B', cwd: 'D:/B' }] }) })
  await view('A')
  assert.equal((await host.newSession()).error.code, 'quick-awake/workspace')
  await view('A', 'D:/A  B')
  assert.equal(host.workspace(), 'D:/A  B')
})

test('normal mode is verbatim, slash commands untouched and image is a separate part', async () => {
  assert.equal(composePromptText('abc  ', 'normal'), 'abc  ')
  assert.equal(composePromptText('/foo', 'detail'), '/foo')
  assert.match(composePromptText('foo', 'detail'), /详细/)
  const { host, view, requests } = setup()
  await view('A')
  assert.equal((await host.submitText('x', 'A', 'normal', 'bad')).ok, false)
  const png = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII='
  await host.submitText('', 'A', 'normal', png)
  assert.equal(requests[0].content.length, 1)
  assert.equal(requests[0].content[0].data, png)
})

test('open request is only consumed once by an owner', async () => {
  const { host, view } = setup()
  await view('A')
  host.socket = { write() {} }
  await host.handleHelperMessage(host.socket, { type: 'request', method: 'openMain', params: { sessionId: 'A' } })
  assert.equal((await host.handleRpc(RPC.REPORT_ACTIVE, {}, null, {})).ok, false)
  assert.equal((await view('A')).value.openSession, 'A')
  assert.equal((await view('A')).value.openSession, null)
})
