/** Host half of Quick Awake: session target, config, and the authenticated bridge to the tiny native companion. */
import { observeTurn, resultFor } from './src/turn.mjs'
import fs from 'node:fs'
import net from 'node:net'
import path from 'node:path'
import { spawn } from 'node:child_process'
import { createRequire } from 'node:module'
import { fileURLToPath, pathToFileURL } from 'node:url'
import { randomBytes, randomUUID } from 'node:crypto'
import {
  DEFAULT_AGENT_PRESET,
  DEFAULT_MODEL_KEY,
  DEFAULT_REASONING_EFFORT,
  DEFAULT_SHORTCUT,
  MAX_PROMPT_CHARS,
  RPC,
  RPC_CHANNEL,
  cleanLabel,
  composePromptText,
  extractLastTurnUsage,
  sanitizeTokens,
  settingsOf,
  validateShortcut,
} from './src/shared.mjs'

const root = path.dirname(fileURLToPath(import.meta.url))
const HELPER_PATH = path.join(root, 'bin', 'QuickAwakeHelper.exe')

// Share the running Harness' module instances (schemastery schema internals).
const hostAnchor = (() => {
  try {
    if (process.argv[1] !== undefined) return createRequire(process.argv[1])
  } catch {
    // Fall through to the installation anchor.
  }
  try {
    if (process.env.DSH_INSTALL_DIR !== undefined) {
      return createRequire(`${process.env.DSH_INSTALL_DIR}/package.json`)
    }
  } catch {
    // Fall through to normal Node resolution.
  }
  return undefined
})()

async function importRuntime(specifier) {
  if (hostAnchor !== undefined) {
    try {
      return await import(pathToFileURL(hostAnchor.resolve(specifier)).href)
    } catch {
      // Fall back to normal resolution below.
    }
  }
  return await import(specifier)
}

const { default: Schema } = await importRuntime('@deepseek-ai/schemastery')

export const name = 'quick-awake'
export const inject = ['sessionController', 'modelController', 'agentPresets', 'agentDefaultModel', 'agents']

/** Profile-owned controls for the global quick input window. */
export const Config = Schema.object({
  enabled: Schema.boolean()
    .default(true)
    .volatile()
    .description('Enable the global shortcut and the quick input window.'),
  shortcut: Schema.string()
    .default(DEFAULT_SHORTCUT)
    .volatile()
    .description('Global shortcut that summons the quick input window, e.g. Win+Shift+Z. Needs a main key and one non-Shift modifier.'),
  agentPreset: Schema.string()
    .default(DEFAULT_AGENT_PRESET)
    .volatile()
    .description('DSH agent preset for sessions created from the quick window (default: chat / 聊天模式).'),
  model: Schema.string()
    .default(DEFAULT_MODEL_KEY)
    .volatile()
    .description('Model key (provider::model) for sessions created from the quick window; empty follows the DSH default model.'),
  reasoningEffort: Schema.string()
    .default(DEFAULT_REASONING_EFFORT)
    .volatile()
    .description('Reasoning effort for sessions created from the quick window (default low; empty follows the model default).'),
})

const SUBMIT_TIMEOUT_MS = 20000
const HELPER_REQUEST_TIMEOUT_MS = 8000
const COMPANION_CONNECT_TIMEOUT_MS = 8000
const MAX_SOCKET_BUFFER = 4 * 1024 * 1024
const SESSION_LIST_LIMIT = 20
const REPLY_WAIT_SLICE_MS = 20000
const REPLY_MAX_SLICES = 60

function errorMessage(error) {
  return error instanceof Error ? error.message : String(error ?? 'unknown error')
}

function rpcFail(code, message) {
  return { ok: false, error: { code, message, details: {} } }
}

function workspacePath(value) {
  return typeof value === 'string' && value.trim() && !value.includes('\0') ? value : ''
}

function parseReport(payload) {
  if (payload === null || typeof payload !== 'object') return { ok: false, message: 'A report payload is required.' }
  const rawId = payload.sessionId
  if (rawId === null) return { ok: true, value: { sessionId: null, title: '', cwd: '', tokens: undefined } }
  if (typeof rawId !== 'string') return { ok: false, message: 'sessionId must be a string or null.' }
  const sessionId = rawId.trim()
  if (sessionId === '' || sessionId.length > 256) return { ok: false, message: 'sessionId is empty or too long.' }
  const title = cleanLabel(payload.title, 120)
  const cwd = workspacePath(payload.cwd)
  let tokens
  if (payload.tokens !== undefined) tokens = sanitizeTokens(payload.tokens)
  return { ok: true, value: { sessionId, title, cwd, tokens } }
}

function isAck(value) {
  return value !== null && typeof value === 'object'
}

/**
 * Owns the companion process, its loopback socket and the User-facing state.
 * The Host runs in DSH's Node process, not Electron, so the global hotkey and
 * the native window live in a separate tiny WinForms process. Everything that
 * needs DSH services (the active session, prompt admission, config, theme)
 * stays here.
 */
export class QuickAwakeHost {
  /** @param {any} ctx @param {any} config */
  constructor(ctx, config) {
    this.ctx = ctx
    this.config = config
    this.available = false
    this.startError = null
    this.ready = false
    this.helperPath = HELPER_PATH
    this.server = null
    this.serverPort = 0
    this.socket = null
    this.helper = null
    this.token = ''
    this.connectionWaiter = null
    this.pendingHelper = new Map()
    this.requestSeq = 0
    this.desired = null
    this.registered = false
    this.conflict = null
    this.viewing = null
    this.target = null
    this.sessions = []
    this.directories = new Map()
    this.listRevision = 0
    this.navigation = null
    this.jobs = new Map()
    this.results = new Map()
    this.preview = null
    this.tokens = null
    this.reply = null
    this.replyEpoch = 0
    this.replyAbort = null
    this.disposed = false
    this.queue = Promise.resolve()
    this.restartTimer = null
    this.options = { loaded: false, loading: false, presets: [], models: [], defaultModel: null, error: null }
    this.usage = null
    this.usageSeq = 0
    this.usageLastFetch = { id: '', at: 0 }
  }

  log(level, message) {
    try {
      const logger = this.ctx.logger
      if (typeof logger?.[level] === 'function') logger[level](message)
      else if (typeof logger === 'function') logger(message)
    } catch {
      // Logging must never break the feature.
    }
  }

  async start() {
    try {
      if (process.platform !== 'win32') throw new Error('Quick Awake currently supports Windows (DSH Desktop) only.')
      if (!fs.existsSync(this.helperPath)) throw new Error('The native companion is missing (bin/QuickAwakeHelper.exe).')
      this.available = true
    } catch (error) {
      this.available = false
      this.startError = errorMessage(error)
      this.log('warn', `quick-awake: ${this.startError}`)
    }
    if (this.available) {
      try {
        await this.syncFromSettings()
      } catch (error) {
        this.log('warn', `quick-awake: initial shortcut failed: ${errorMessage(error)}`)
      }
    } else {
      this.desired = this.fallbackDesired()
    }
    this.ready = true
    if (this.available) {
      void this.refreshSessions()
      void this.buildOptions()
    }
  }

  async buildOptions() {
    if (this.options.loading) return
    this.options.loading = true
    try {
      let presets = null
      let catalog = null
      try { presets = await this.ctx.agentPresets.list() } catch (error) { this.log('warn', `quick-awake: preset list failed: ${errorMessage(error)}`) }
      try { catalog = await this.ctx.modelController.catalog() } catch (error) { this.log('warn', `quick-awake: model catalog failed: ${errorMessage(error)}`) }
      if (Array.isArray(presets)) {
        this.options.presets = presets
          .filter(item => item && typeof item.id === 'string' && !item.broken)
          .map(item => ({
            id: item.id,
            name: typeof item.name === 'string' ? item.name : '',
            description: typeof item.description === 'string' ? item.description : '',
          }))
      }
      if (catalog && Array.isArray(catalog.groups)) {
        const models = []
        for (const group of catalog.groups) {
          if (!group || typeof group.id !== 'string') continue
          for (const item of Array.isArray(group.models) ? group.models : []) {
            if (!item || typeof item.id !== 'string') continue
            const efforts = Array.isArray(item.reasoning?.efforts)
              ? item.reasoning.efforts
                .filter(effort => effort && typeof effort.id === 'string')
                .map(effort => ({ id: effort.id, name: typeof effort.name === 'string' ? effort.name : effort.id }))
              : []
            models.push({
              key: `${group.id}::${item.id}`,
              provider: group.id,
              model: item.id,
              name: typeof item.name === 'string' ? item.name : item.id,
              providerName: typeof group.name === 'string' ? group.name : group.id,
              efforts,
              defaultEffort: typeof item.reasoning?.defaultEffort === 'string' ? item.reasoning.defaultEffort : '',
            })
          }
        }
        this.options.models = models
        const def = catalog.default
        this.options.defaultModel = def && typeof def.provider === 'string' && typeof def.model === 'string'
          ? { key: `${def.provider}::${def.model}`, provider: def.provider, model: def.model, reasoningEffort: typeof def.reasoningEffort === 'string' ? def.reasoningEffort : '' }
          : null
      }
      this.options.loaded = true
      this.options.error = null
    } catch (error) {
      this.options.loaded = true
      this.options.error = errorMessage(error)
      this.log('warn', `quick-awake: options failed: ${this.options.error}`)
    } finally {
      this.options.loading = false
    }
    this.pushState()
  }

  optionsView() {
    return { loaded: this.options.loaded, presets: this.options.presets, models: this.options.models, defaultModel: this.options.defaultModel }
  }

  /** Validate the per-session defaults carried by an `apply` RPC before any shortcut change is attempted. */
  validateSessionDefaults(payload) {
    const options = this.options
    let preset = null
    let model = null
    let effort = null
    if (payload.agentPreset !== undefined) {
      if (typeof payload.agentPreset !== 'string' || payload.agentPreset.trim() === '') return { ok: false, message: 'agentPreset must be a non-empty string.' }
      preset = payload.agentPreset.trim()
      if (options.presets.length > 0 && !options.presets.some(item => item.id === preset)) return { ok: false, message: 'Unknown agent preset: ' + preset }
    }
    if (payload.model !== undefined) {
      if (typeof payload.model !== 'string') return { ok: false, message: 'model must be a string.' }
      model = payload.model.trim()
      if (model !== '' && options.models.length > 0 && !options.models.some(item => item.key === model)) return { ok: false, message: 'Unknown model: ' + model }
    }
    if (payload.reasoningEffort !== undefined) {
      if (typeof payload.reasoningEffort !== 'string') return { ok: false, message: 'reasoningEffort must be a string.' }
      effort = payload.reasoningEffort.trim()
    }
    if (effort !== null && effort !== '' && options.models.length > 0) {
      let chosen = null
      if (model !== null && model !== '') chosen = options.models.find(item => item.key === model) || null
      else if (options.defaultModel) chosen = options.models.find(item => item.key === options.defaultModel.key) || null
      if (chosen && !chosen.efforts.some(item => item.id === effort)) {
        return { ok: false, message: 'Effort ' + effort + ' is not supported by ' + chosen.name }
      }
    }
    return { ok: true }
  }

  fallbackDesired() {
    const settings = settingsOf(this.config)
    return { enabled: settings.enabled, shortcut: settings.shortcut }
  }

  /** Serialize companion operations so config changes and crash recovery never interleave. */
  enqueue(task) {
    const next = this.queue.then(task, task)
    this.queue = next.then(() => undefined, () => undefined)
    return next
  }

  async syncFromSettings() {
    if (this.disposed) return
    const desired = this.fallbackDesired()
    if (!this.available) {
      this.desired = desired
      return
    }
    const result = await this.applyDesired(desired)
    if (!result.ok) this.log('warn', `quick-awake: shortcut is not active (${result.code})`)
  }

  /** Try to make `desired` the active hotkey. Failure keeps the previous shortcut. */
  applyDesired(desired) {
    return this.enqueue(() => this.applyDesiredSerial(desired))
  }

  async applyDesiredSerial(desired) {
    if (this.disposed) return { ok: false, code: 'disposed' }
    const validated = validateShortcut(desired.shortcut)
    if (!validated.ok) {
      this.conflict = 'invalid-shortcut'
      return { ok: false, code: 'invalid-shortcut' }
    }
    const shortcut = validated.canonical
    if (!this.available) {
      this.desired = { enabled: desired.enabled, shortcut }
      return { ok: true, registered: false, available: false }
    }

    if (!desired.enabled) {
      if (this.socket && !this.socket.destroyed) {
        try { await this.helperRequest('setShortcut', { enabled: false, shortcut }) } catch { /* the companion is going away */ }
      }
      this.registered = false
      this.desired = { enabled: false, shortcut }
      this.conflict = null
      this.stopCompanion()
      this.pushState()
      return { ok: true, registered: false }
    }

    try {
      await this.ensureCompanion()
      const response = await this.helperRequest('setShortcut', { enabled: true, shortcut })
      const value = isAck(response?.value) ? response.value : {}
      this.registered = value.registered === true
      if (response?.ok === true) {
        this.desired = { enabled: true, shortcut }
        this.conflict = null
        this.pushState()
        return { ok: true, registered: this.registered, shortcut }
      }
      const code = response?.error?.code === 'invalid-shortcut' ? 'invalid-shortcut' : 'shortcut-conflict'
      // The companion restores the previous hotkey when the new one is refused.
      this.conflict = this.registered ? null : code
      this.pushState()
      return { ok: false, code, restored: this.registered }
    } catch (error) {
      this.registered = false
      this.conflict = 'companion-unavailable'
      this.log('warn', `quick-awake: native companion unavailable: ${errorMessage(error)}`)
      this.pushState()
      return { ok: false, code: 'companion-unavailable', message: errorMessage(error) }
    }
  }

  snapshot() {
    const fallback = this.fallbackDesired()
    const desired = this.desired ?? fallback
    const settings = settingsOf(this.config)
    return {
      available: this.available,
      ready: this.ready,
      error: this.startError,
      enabled: desired?.enabled ?? fallback.enabled,
      shortcut: desired?.shortcut ?? fallback.shortcut,
      registered: this.registered,
      conflict: this.conflict,
      agentPreset: settings.agentPreset,
      model: settings.model,
      reasoningEffort: settings.reasoningEffort,
      options: this.optionsView(),
      usage: this.usage && this.target && this.usage.sessionId === this.target.sessionId ? this.usage : null,
      active: this.target ? { sessionId: this.target.sessionId, title: this.target.title } : null,
      viewingSessionId: this.viewing?.sessionId ?? null,
      pinned: this.target?.pinned === true,
      sessions: this.sessions.map(row => ({ sessionId: row.sessionId, title: row.title, running: row.running })),
      reply: this.reply && this.reply.sessionId === this.target?.sessionId
        ? { ...this.reply, title: this.reply.title ?? '' }
        : this.results.get(this.target?.sessionId) ?? null,
      tokens: this.tokens,
    }
  }

  sessionFromList(sessionId) {
    return this.sessions.find(row => row.sessionId === sessionId)
  }

  workspace() {
    const source = this.viewing ?? this.target
    return source?.cwd || this.directories.get(source?.sessionId) || ''
  }

  /** Keep titles/cwds fresh from the last session list without overwriting a newer page report. */
  refreshTitlesFromSessions() {
    const apply = (holder) => {
      if (!holder) return
      const row = this.sessionFromList(holder.sessionId)
      if (!row) return
      if (row.titled && row.title) holder.title = row.title
      if (row.cwd) holder.cwd = row.cwd
    }
    apply(this.viewing)
    apply(this.target)
  }

  /** Read visible sessions once; failures keep the last good list. */
  async refreshSessions() {
    const revision = ++this.listRevision
    try {
      const controller = new AbortController()
      const timer = setTimeout(() => controller.abort(), 5000)
      let value
      try {
        value = await this.ctx.sessionController.list({}, controller.signal)
      } finally {
        clearTimeout(timer)
      }
      const items = Array.isArray(value?.items) ? value.items : []
      const rows = []
      for (const item of items) {
        if (!item || typeof item.sessionId !== 'string') continue
        if (item.parentSessionId !== undefined) continue
        const title = cleanLabel(item.projections?.values?.title, 120)
        rows.push({
          sessionId: item.sessionId,
          title: title || (item.blank === true ? '新会话' : '未命名会话'),
          titled: title !== '',
          cwd: workspacePath(item.cwd),
          running: item.running === true,
          updatedAt: typeof item.updatedAt === 'number' ? item.updatedAt : 0,
        })
      }
      rows.sort((a, b) => b.updatedAt - a.updatedAt)
      if (revision !== this.listRevision || this.disposed) return this.sessions
      this.directories = new Map(rows.map(row => [row.sessionId, row.cwd]))
      this.sessions = rows.slice(0, SESSION_LIST_LIMIT)
      this.refreshTitlesFromSessions()
      this.pushState()
      void this.refreshUsage()
      return this.sessions
    } catch (error) {
      this.log('warn', `quick-awake: session list failed: ${errorMessage(error)}`)
      return this.sessions
    }
  }

  /** Read the newest turn's provider-reported usage for the current target (read-only, non-blocking). */
  async refreshUsage(force = false) {
    const id = this.target?.sessionId
    if (typeof id !== 'string' || id === '') {
      if (this.usage !== null) { this.usage = null; this.pushState() }
      return
    }
    const now = Date.now()
    if (!force && this.usageLastFetch.id === id && now - this.usageLastFetch.at < 1200) return
    this.usageLastFetch = { id, at: now }
    const seq = ++this.usageSeq
    try {
      const page = await this.ctx.sessionController.events({ address: { kind: 'session', sessionId: id }, maxMessages: 200 }, AbortSignal.timeout(4000))
      if (seq !== this.usageSeq || this.target?.sessionId !== id || this.disposed) return
      const summary = extractLastTurnUsage(page?.records)
      this.usage = summary === null ? null : { ...summary, sessionId: id }
      this.pushState()
    } catch (error) {
      if (seq === this.usageSeq) this.log('warn', `quick-awake: usage read failed: ${errorMessage(error)}`)
    }
  }

  stopPreview() {
    clearTimeout(this.preview?.timer)
    this.preview = null
  }

  onEvent(session, event) {
    const job = this.jobs.get(session?.id)
    if (!job) return
    observeTurn(job, event)
    if (job.closed && job.accepted) this.completeTurn(job)
  }

  completeTurn(job) {
    const result = resultFor(job)
    if (result) this.finishJob(job, result.status, result.text)
    else this.finishJob(job, 'notice', '无法确认独立的文字回复，请在 DSH 查看。')
  }

  onStream({ agent, frame }) {
    const view = this.preview
    if (!view || view.sessionId !== agent?.session?.id || !frame) return
    const job = this.jobs.get(view.sessionId)
    if (!job || job.turn == null || job.mixed) return
    if (frame.type === 'start') {
      if (job.turn !== frame.turn) { this.stopPreview(); return }
      clearTimeout(view.timer)
      Object.assign(view, { attempt: frame.attemptId, text: '', timer: null, next: 0 })
      return
    }
    if (frame.type !== 'chunk' || view.attempt == null || view.attempt !== frame.attemptId) return
    if (frame.index !== view.next++) { this.stopPreview(); return }
    if (frame.chunk?.type !== 'text-delta' || typeof frame.chunk.text !== 'string') return
    if (view.text.length >= 64000) return
    view.text = (view.text + frame.chunk.text).slice(0, 64000)
    if (view.timer) return
    view.timer = setTimeout(() => {
      view.timer = null
      if (this.preview !== view || view.epoch !== this.replyEpoch || view.sessionId !== this.target?.sessionId) return
      this.reply = { ...this.reply, status: 'streaming', text: view.text }
      this.pushState()
    }, 80)
  }

  clearReply() {
    this.stopPreview()
    this.replyEpoch++
    const previous = this.jobs.get(this.reply?.sessionId)
    if (previous?.background && !this.disposed) this.replyAbort = null
    if (this.replyAbort !== null) {
      if (previous?.controller === this.replyAbort) this.jobs.delete(previous.sessionId)
      try { this.replyAbort.abort() } catch { /* already aborted */ }
      this.replyAbort = null
    }
    this.reply = null
  }

  sendToHelper(message) {
    const socket = this.socket
    if (!socket || socket.destroyed) return false
    try {
      socket.write(`${JSON.stringify(message)}\n`)
      return true
    } catch {
      return false
    }
  }

  pushState() {
    this.sendToHelper({ type: 'state', ...this.snapshot() })
  }

  helperRequest(method, params) {
    return new Promise((resolve, reject) => {
      const socket = this.socket
      if (!socket || socket.destroyed) { reject(new Error('The native companion is not connected.')); return }
      const id = `h${++this.requestSeq}`
      const timer = setTimeout(() => {
        this.pendingHelper.delete(id)
        reject(new Error('The native companion did not answer in time.'))
      }, HELPER_REQUEST_TIMEOUT_MS)
      this.pendingHelper.set(id, { resolve, reject, timer })
      const sent = this.sendToHelper({ type: 'request', id, method, params: params ?? {} })
      if (!sent) {
        clearTimeout(timer)
        this.pendingHelper.delete(id)
        reject(new Error('The native companion is not connected.'))
      }
    })
  }

  failPendingRequests(message) {
    for (const pending of this.pendingHelper.values()) {
      clearTimeout(pending.timer)
      pending.reject(new Error(message))
    }
    this.pendingHelper.clear()
  }

  rejectConnectionWaiter(error) {
    const waiter = this.connectionWaiter
    if (!waiter) return
    clearTimeout(waiter.timer)
    this.connectionWaiter = null
    waiter.reject(error)
  }

  resolveConnectionWaiter() {
    const waiter = this.connectionWaiter
    if (!waiter) return
    clearTimeout(waiter.timer)
    this.connectionWaiter = null
    waiter.resolve()
  }

  waitForConnection(timeoutMs) {
    if (this.socket && !this.socket.destroyed) return Promise.resolve()
    this.rejectConnectionWaiter(new Error('A newer companion connection is pending.'))
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        if (this.connectionWaiter?.timer !== timer) return
        this.connectionWaiter = null
        reject(new Error('The native companion did not connect in time.'))
      }, timeoutMs)
      this.connectionWaiter = { resolve, reject, timer }
    })
  }

  startServer() {
    return new Promise((resolve, reject) => {
      const server = net.createServer(socket => this.onSocket(socket))
      server.once('error', (error) => {
        if (this.server === server) this.server = null
        reject(error)
      })
      server.listen(0, '127.0.0.1', () => {
        this.server = server
        const address = server.address()
        this.serverPort = address !== null && typeof address === 'object' ? address.port : 0
        resolve()
      })
    })
  }

  destroySocket() {
    const socket = this.socket
    this.socket = null
    if (socket) { try { socket.destroy() } catch { /* already gone */ } }
    this.failPendingRequests('The native companion connection was closed.')
  }

  async ensureCompanion() {
    if (this.socket && !this.socket.destroyed) return
    if (!this.server) await this.startServer()
    if (this.helper && !this.helper.killed) {
      await this.waitForConnection(COMPANION_CONNECT_TIMEOUT_MS)
      return
    }
    this.destroySocket()
    this.token = randomBytes(24).toString('hex')
    const child = spawn(this.helperPath, [
      '--port', String(this.serverPort),
      '--token', this.token,
      '--pid', String(process.ppid ?? 0),
    ], { windowsHide: true, stdio: 'ignore' })
    this.helper = child
    child.once('error', (error) => {
      this.log('warn', `quick-awake: helper spawn failed: ${errorMessage(error)}`)
      this.rejectConnectionWaiter(error instanceof Error ? error : new Error(errorMessage(error)))
    })
    child.once('exit', (code) => this.onHelperExit(child, code))
    try {
      await this.waitForConnection(COMPANION_CONNECT_TIMEOUT_MS)
    } catch (error) {
      try { child.kill() } catch { /* already exited */ }
      throw error
    }
  }

  onHelperExit(child) {
    if (this.helper !== child) return
    this.helper = null
    this.destroySocket()
    this.registered = false
    this.rejectConnectionWaiter(new Error('The native companion exited.'))
    if (this.disposed) return
    if (this.desired?.enabled !== false && this.desired !== null) {
      this.conflict = 'companion-unavailable'
      this.pushState()
      this.scheduleRestart()
    }
  }

  scheduleRestart() {
    if (this.restartTimer !== null || this.disposed) return
    this.restartTimer = setTimeout(() => {
      this.restartTimer = null
      void this.enqueue(async () => {
        if (this.disposed || !this.desired?.enabled) return
        try {
          await this.ensureCompanion()
          const response = await this.helperRequest('setShortcut', { enabled: true, shortcut: this.desired.shortcut })
          this.registered = isAck(response?.value) && response.value.registered === true
          this.conflict = response?.ok === true ? null : 'shortcut-conflict'
        } catch (error) {
          this.registered = false
          this.conflict = 'companion-unavailable'
          this.log('warn', `quick-awake: companion recovery failed: ${errorMessage(error)}`)
          this.scheduleRestart()
        }
        this.pushState()
      })
    }, 1500)
    this.restartTimer.unref?.()
  }

  onSocket(socket) {
    socket.setEncoding('utf8')
    socket.setNoDelay?.(true)
    let buffer = ''
    let authenticated = false
    const socketTimer = setTimeout(() => { if (!authenticated) socket.destroy() }, 4000)
    socket.on('data', (chunk) => {
      buffer += chunk
      if (buffer.length > MAX_SOCKET_BUFFER) { socket.destroy(); return }
      let newline
      while ((newline = buffer.indexOf('\n')) >= 0) {
        const line = buffer.slice(0, newline)
        buffer = buffer.slice(newline + 1)
        if (line.trim() === '') continue
        let message
        try {
          message = JSON.parse(line)
        } catch {
          socket.destroy()
          return
        }
        if (!authenticated) {
          if (message?.type !== 'hello' || message.token !== this.token) { socket.destroy(); return }
          authenticated = true
          clearTimeout(socketTimer)
          if (this.socket && this.socket !== socket) { try { this.socket.destroy() } catch { /* replaced */ } }
          this.socket = socket
          this.resolveConnectionWaiter()
          this.pushState()
          void this.refreshSessions()
          if (!this.options.loaded && !this.options.loading) void this.buildOptions()
          continue
        }
        void this.handleHelperMessage(socket, message)
      }
    })
    socket.on('close', () => {
      clearTimeout(socketTimer)
      if (this.socket !== socket) return
      this.socket = null
      this.failPendingRequests('The native companion disconnected.')
      this.registered = false
      if (!this.disposed && this.desired?.enabled === true) {
        this.conflict = 'companion-unavailable'
        this.scheduleRestart()
      }
    })
    socket.on('error', () => { /* close handles cleanup */ })
  }

  async handleHelperMessage(socket, message) {
    if (message === null || typeof message !== 'object' || socket !== this.socket) return
    if (message.type === 'request') {
      const id = typeof message.id === 'string' ? message.id : null
      let response
      try {
        if (message.method === 'submit') response = await this.submitText(message.params?.text, message.params?.sessionId, message.params?.mode, message.params?.png, message.params?.background === true)
        else if (message.method === 'getState') response = { ok: true, value: this.snapshot() }
        else if (message.method === 'recall') {
          const result = this.results.get(message.params?.sessionId)
          if (!result || result.requestId !== message.params?.requestId) {
            response = rpcFail('quick-awake/expired', '该通知已过期，请在 DSH 查看。')
          } else {
            this.clearReply()
            this.target = { sessionId: result.sessionId, title: result.title, pinned: true, cwd: this.directories.get(result.sessionId) || '' }
            this.reply = result
            this.pushState()
            void this.refreshUsage(true)
            response = { ok: true, value: this.snapshot() }
          }
        }
        else if (message.method === 'openMain') {
          const id = message.params?.sessionId
          if (!id || id !== this.target?.sessionId) response = rpcFail('quick-awake/changed', '目标会话已变更')
          else {
            this.navigation = { id, until: Date.now() + 6000 }
            response = { ok: true }
          }
        }
        else if (message.method === 'refreshSessions') {
          await this.refreshSessions()
          response = { ok: true, value: this.snapshot() }
        }
        else if (message.method === 'selectSession') response = await this.selectSession(message.params?.sessionId)
        else if (message.method === 'newSession') response = await this.newSession()
        else response = rpcFail('quick-awake/unsupported', 'Unsupported method.')
      } catch (error) {
        response = rpcFail('quick-awake/failed', errorMessage(error))
      }
      const reply = { type: 'response', id, ok: response.ok === true }
      if (response.ok === true) reply.value = response.value
      else reply.error = response.error
      if (this.socket === socket) this.sendToHelper(reply)
      return
    }
    if (message.type === 'response') {
      const pending = this.pendingHelper.get(String(message.id))
      if (!pending) return
      this.pendingHelper.delete(String(message.id))
      clearTimeout(pending.timer)
      pending.resolve(message)
    }
  }

  async submitText(text, sessionId, mode, png, background = false) {
    const target = this.target
    if (!target) return rpcFail('quick-awake/no-session', '请先选择一个会话。')
    const epochAtSend = this.replyEpoch
    const current = () => !this.disposed && this.target?.sessionId === sessionId && this.replyEpoch === epochAtSend
    const changed = () => rpcFail('quick-awake/changed', '目标已变更，请确认后重新发送。')
    if (!current()) return changed()
    if (png !== undefined && (typeof png !== 'string' || png.length > 2796204 ||
        !png.startsWith('iVBORw0KGgo') || !/^[A-Za-z0-9+/]+={0,2}$/.test(png) ||
        Buffer.from(png, 'base64').length > 2097152)) {
      return rpcFail('quick-awake/image', '图片格式错误或超出 2 MiB。')
    }
    if (typeof text !== 'string' || (!png && text.trim() === '')) return rpcFail('quick-awake/empty', 'Cannot send an empty message.')
    if (text.length > MAX_PROMPT_CHARS) return rpcFail('quick-awake/too-long', 'The message is too long.')
    const controller = new AbortController()
    const job = { id: randomUUID(), sessionId, title: target.title || '', background, controller: new AbortController() }
    const timer = setTimeout(() => controller.abort(), SUBMIT_TIMEOUT_MS)
    try {
      let afterSeq = null
      let busy = true
      try {
        const state = await this.ctx.sessionController.state({ sessionId: target.sessionId }, controller.signal)
        busy = Boolean(state?.running || state?.queue?.length)
        if (state !== null && typeof state === 'object' && typeof state.cursor === 'number') afterSeq = state.cursor
      } catch (error) {
        this.log('warn', `quick-awake: could not read reply cursor: ${errorMessage(error)}`)
      }
      if (!current()) return changed()
      if (controller.signal.aborted) return rpcFail('quick-awake/send-failed', '读取会话超时，未发送。')
      const outgoing = composePromptText(text, mode)
      // Start listening before prompt resolves. A fast turn can already have ended by then.
      const older = this.jobs.get(sessionId)
      if (older) return rpcFail('quick-awake/pending', '该会话的小窗请求尚未完成，请稍后再发送。')
      if (this.jobs.size >= 16) return rpcFail('quick-awake/pending', '等待中的小窗请求过多，请稍后再试。')
      this.jobs.set(sessionId, job)
      const value = await this.ctx.sessionController.prompt({
        requestId: job.id,
        sessionId: target.sessionId,
        mode: 'queue',
        content: [
          ...(outgoing.trim() ? [{ type: 'text', text: outgoing }] : []),
          ...(png ? [{ type: 'image', mediaType: 'image/png', data: png, name: 'quick-awake.png' }] : []),
        ],
        clientTimeZone: Intl.DateTimeFormat().resolvedOptions().timeZone,
      }, controller.signal)
      if (value && value.accepted === false) throw new Error('DSH did not accept the prompt.')
      const detached = !current()
      if (this.disposed || (detached && !background)) return { ok: true, value: { sessionId, detached: true } }
      if (!detached) this.clearReply()
      this.results.delete(sessionId)
      job.accepted = true
      if (!detached) {
        if (!busy) this.preview = { epoch: this.replyEpoch, sessionId, attempt: null, text: '', timer: null }
        this.reply = { requestId: job.id, status: 'thinking', text: '', sessionId, title: job.title }
        this.replyAbort = job.controller
        this.pushState()
      }
      if (job.closed) this.completeTurn(job)
      else if (afterSeq === null) this.finishJob(job, 'notice', '已发送，无法定位本次回复，请在 DSH 查看。')
      else void this.watchReply(job, afterSeq)
      void this.refreshSessions()
      return { ok: true, value: { sessionId, requestId: job.id, title: job.title, detached } }
    } catch (error) {
      const code = typeof error?.code === 'string' ? error.code : ''
      const message = errorMessage(error)
      this.log('warn', `quick-awake: prompt failed${code ? ` [${code}]` : ''}: ${message}`)
      if (controller.signal.aborted) return rpcFail('quick-awake/unknown', '发送结果未知，请先到 DSH 核对。')
      if (!current()) return rpcFail('quick-awake/unknown', '原会话发送失败，请核对目标。')
      if (code === 'session/not-found') {
        if (this.target?.sessionId === target.sessionId) {
          this.clearReply()
          this.target = null
          this.pushState()
        }
        return rpcFail('quick-awake/no-session', message || 'The session is no longer available.')
      }
      if (code === 'session/agent-busy' || code === 'session/writer-held') {
        return rpcFail('quick-awake/send-failed', message)
      }
      return rpcFail('quick-awake/send-failed', message || 'The prompt could not be sent.')
    } finally {
      if (!job.accepted && this.jobs.get(sessionId) === job) this.jobs.delete(sessionId)
      clearTimeout(timer)
    }
  }

  async watchReply(job, afterSeq) {
    const { sessionId, controller: { signal } } = job
    const active = () => !signal.aborted && !this.disposed && this.jobs.get(sessionId) === job
    let idle = 0
    try {
      for (let i = 0; i < REPLY_MAX_SLICES && active(); i++) {
        const value = await this.ctx.sessionController.wait(
          { sessionId, afterSeq, maxMessages: 32, timeoutMs: REPLY_WAIT_SLICE_MS }, signal)
        if (!active()) return
        if (value?.reason === 'timeout') continue
        if (job.turn == null || !job.text) {
          // Current DSH pages are chronological, unlike the newest-first wait output.
          try {
            const page = await this.ctx.sessionController.events(
              { address: { kind: 'session', sessionId }, maxMessages: 200 },
              AbortSignal.any([signal, AbortSignal.timeout(4000)]))
            if (!active()) return
            const history = { id: job.id }
            for (const record of page?.records ?? []) observeTurn(history, record.event ?? record)
            if (history.turn != null && (job.turn == null || job.turn === history.turn)) {
              Object.assign(job, history, { mixed: job.mixed || history.mixed })
            }
          } catch { /* A missed page cannot establish ownership. */ }
        }
        if (!active()) return
        if (value?.reason === 'input-required') {
          this.finishJob(job, 'notice', '会话需要在 DSH 中确认后才能继续。')
          return
        }
        const result = resultFor(job, value?.output?.records)
        if (result) { this.finishJob(job, result.status, result.text); return }
        if (++idle >= 4) {
          this.finishJob(job, 'notice', '无法确认回复归属或没有文字回复，请在 DSH 查看。')
          return
        }
        await new Promise(resolve => setTimeout(resolve, 450))
      }
      if (active()) this.finishJob(job, 'notice', '回复耗时较长，请到 DSH 查看。')
    } catch (error) {
      if (active()) this.finishJob(job, 'error', '获取回复失败：' + errorMessage(error))
    }
  }

  finishJob(job, status, text) {
    const { sessionId, title, id: requestId } = job
    if (this.disposed || this.jobs.get(sessionId) !== job) return
    this.jobs.delete(sessionId)
    job.controller.abort()
    const reply = { sessionId, title, requestId, status, text: text.slice(0, 64001) }
    if (this.target?.sessionId === sessionId) {
      this.stopPreview()
      this.replyAbort = null
      this.reply = reply
      this.pushState()
      void this.refreshUsage(true)
    }
    if (job.background) {
      this.results.set(sessionId, reply)
      if (this.results.size > 16) this.results.delete(this.results.keys().next().value)
      this.sendToHelper({ type: 'completion', reply })
    }
    void this.refreshSessions()
  }

  async selectSession(sessionId) {
    if (typeof sessionId !== 'string' || sessionId.trim() === '') {
      return rpcFail('quick-awake/bad-request', 'sessionId is required.')
    }
    const id = sessionId.trim()
    let row = this.sessionFromList(id)
    if (!row) {
      await this.refreshSessions()
      row = this.sessionFromList(id)
    }
    if (!row) return rpcFail('quick-awake/unknown-session', '该会话已不可用。')
    this.clearReply()
    this.target = { sessionId: id, title: row.title, cwd: row.cwd, pinned: this.viewing?.sessionId !== id }
    this.pushState()
    void this.refreshUsage(true)
    return { ok: true, value: this.snapshot() }
  }

  async newSession() {
    const source = this.viewing ?? this.target
    if (source && !this.workspace()) await this.refreshSessions()
    const cwd = this.workspace()
    if (source && (!cwd || source.sessionId !== (this.viewing ?? this.target)?.sessionId)) {
      return rpcFail('quick-awake/workspace', '无法确认当前工作目录，请重新选择会话。')
    }
    const settings = settingsOf(this.config)
    const options = this.options
    if (!options.loaded) {
      if (options.loading) {
        for (let i = 0; i < 25 && options.loading; i++) await new Promise(resolve => setTimeout(resolve, 100))
      } else {
        await this.buildOptions()
      }
    }
    if (source?.sessionId !== (this.viewing ?? this.target)?.sessionId || this.disposed) {
      return rpcFail('quick-awake/changed', '会话已切换，请重新新建。')
    }
    let presetId = settings.agentPreset || DEFAULT_AGENT_PRESET
    if (options.presets.length > 0 && !options.presets.some(item => item.id === presetId)) {
      this.log('warn', `quick-awake: preset ${presetId} is not available; falling back to chat.`)
      presetId = options.presets.some(item => item.id === 'chat') ? 'chat' : ''
    }
    const request = {}
    if (cwd !== '') request.cwd = cwd
    if (presetId !== '') request.agentPreset = presetId
    let created
    try {
      created = await this.ctx.sessionController.create(request)
    } catch (error) {
      this.log('warn', `quick-awake: create session failed: ${errorMessage(error)}`)
      return rpcFail('quick-awake/create-failed', errorMessage(error) || '新建会话失败。')
    }
    const sessionId = created?.sessionId
    if (typeof sessionId !== 'string' || sessionId === '') {
      return rpcFail('quick-awake/create-failed', 'DSH did not return a session id.')
    }
    let warning = ''
    // Session-local model / reasoning effort. Calling sessionController.selectModel
    // here would also overwrite the DSH global default, so use the Agent's own control.
    try {
      const agent = this.ctx.agents.get(sessionId)
      if (agent && agent.model && typeof agent.model.select === 'function') {
        let provider = ''
        let model = ''
        const chosen = settings.model !== '' ? options.models.find(item => item.key === settings.model) : null
        if (chosen) {
          provider = chosen.provider
          model = chosen.model
        } else {
          if (settings.model) warning = '指定模型不可用，已使用默认模型。'
          const def = this.ctx.agentDefaultModel.currentSelection()
          if (def && typeof def.provider === 'string' && typeof def.model === 'string') { provider = def.provider; model = def.model }
        }
        if (provider !== '' && model !== '') {
          let effort = settings.reasoningEffort
          if (effort !== '') {
            const meta = options.models.find(item => item.provider === provider && item.model === model)
            if (meta && meta.efforts.length === 0) {
              effort = ''
              warning ||= '当前模型不支持推理强度设置。'
            }
            else if (meta && !meta.efforts.some(item => item.id === effort)) {
              this.log('warn', `quick-awake: effort ${effort} is not supported by ${provider}/${model}; using the model default.`)
              effort = meta.defaultEffort || ''
              warning ||= '所选推理强度不可用，已使用模型默认值。'
            }
          }
          const selection = { provider, model }
          if (effort !== '') selection.reasoningEffort = effort
          await agent.model.select(selection)
        } else {
          warning = '未找到可用模型，请在 DSH 确认。'
        }
      } else {
        warning = '无法设置模型，请在 DSH 确认。'
        this.log('warn', 'quick-awake: the new session agent has no model control; keeping the model default.')
      }
    } catch (error) {
      warning = '设置模型失败，请在 DSH 确认。'
      this.log('warn', `quick-awake: could not set the new session model: ${errorMessage(error)}`)
    }
    if (this.disposed || source?.sessionId !== (this.viewing ?? this.target)?.sessionId) {
      return rpcFail('quick-awake/changed', '会话已创建，当前目标已变化，请在列表中查看。')
    }
    this.clearReply()
    this.target = { sessionId, title: '新会话', cwd, pinned: true }
    if (warning) this.reply = { status: 'notice', text: warning, sessionId }
    this.pushState()
    void this.refreshSessions()
    void this.refreshUsage(true)
    return { ok: true, value: this.snapshot() }
  }

  async handleRpc(method, payload, _signal, peer) {
    if (peer?.principal?.kind !== 'owner') return rpcFail('quick-awake/forbidden', 'Quick Awake requires owner access.')
    try {
      if (method === RPC.GET_STATE) {
        if (!this.options.loaded && !this.options.loading) void this.buildOptions()
        return { ok: true, value: this.snapshot() }
      }

      if (method === RPC.REPORT_ACTIVE) {
        const parsed = parseReport(payload)
        if (!parsed.ok) return rpcFail('quick-awake/bad-request', parsed.message)
        const incoming = parsed.value
        const previousTargetId = this.target?.sessionId ?? ''
        if (incoming.tokens !== undefined && incoming.tokens !== null) this.tokens = incoming.tokens
        if (incoming.sessionId === null) {
          this.viewing = null
          if (this.target && !this.target.pinned) this.target = null
        } else {
          const listed = this.sessionFromList(incoming.sessionId)
          const title = incoming.title || (listed ? listed.title : '')
          const cwd = incoming.cwd || this.directories.get(incoming.sessionId) || (this.viewing?.sessionId === incoming.sessionId ? this.viewing.cwd : '')
          this.viewing = { sessionId: incoming.sessionId, title, cwd }
          if (!this.target || !this.target.pinned) {
            const same = this.target?.sessionId === incoming.sessionId
            this.target = {
              sessionId: incoming.sessionId,
              title: title || (same ? this.target.title : ''),
              cwd: cwd || (same ? this.target.cwd : ''),
              pinned: false,
            }
          } else if (this.target.sessionId === incoming.sessionId) {
            if (title !== '') this.target.title = title
            if (cwd !== '') this.target.cwd = cwd
          }
        }
        if ((this.target?.sessionId ?? '') !== previousTargetId) {
          this.clearReply()
          void this.refreshUsage(true)
        }
        this.pushState()
        const nav = this.navigation
        this.navigation = null
        const openSession = nav && nav.until > Date.now() ? nav.id : null
        return { ok: true, value: { active: Boolean(this.target), openSession } }
      }

      if (method === RPC.APPLY) {
        if (payload === null || typeof payload !== 'object' || typeof payload.enabled !== 'boolean' || typeof payload.shortcut !== 'string') {
          return rpcFail('quick-awake/bad-request', 'enabled and shortcut are required.')
        }
        const defaults = this.validateSessionDefaults(payload)
        if (!defaults.ok) return rpcFail('quick-awake/invalid-option', defaults.message)
        const result = await this.applyDesired({ enabled: payload.enabled, shortcut: payload.shortcut })
        if (!result.ok) {
          const code = result.code === 'invalid-shortcut'
            ? 'quick-awake/invalid-shortcut'
            : result.code === 'companion-unavailable'
              ? 'quick-awake/companion-unavailable'
              : 'quick-awake/shortcut-conflict'
          return rpcFail(code, result.message || 'The shortcut could not be activated.')
        }
        return { ok: true, value: this.snapshot() }
      }

      if (method === RPC.SYNC) {
        await this.syncFromSettings()
        return { ok: true, value: this.snapshot() }
      }

      return rpcFail('quick-awake/unsupported', 'Unsupported method.')
    } catch (error) {
      this.log('warn', `quick-awake: RPC failed: ${errorMessage(error)}`)
      return rpcFail('quick-awake/failed', errorMessage(error))
    }
  }

  stopCompanion() {
    this.destroySocket()
    const child = this.helper
    this.helper = null
    // Closing the bridge lets WinForms flush a pending 500 ms draft on exit.
    if (child) {
      const force = setTimeout(() => { if (child.exitCode == null) child.kill() }, 2000)
      force.unref()
      child.once('exit', () => clearTimeout(force))
    }
    if (this.server) { try { this.server.close() } catch { /* already closed */ } }
    this.server = null
    this.serverPort = 0
    this.rejectConnectionWaiter(new Error('The native companion was stopped.'))
    this.registered = false
  }

  dispose() {
    this.disposed = true
    for (const job of this.jobs.values()) job.controller.abort()
    this.jobs.clear()
    this.results.clear()
    this.clearReply()
    if (this.restartTimer !== null) { clearTimeout(this.restartTimer); this.restartTimer = null }
    this.stopCompanion()
    this.viewing = null
    this.target = null
    this.reply = null
  }
}

/**
 * Install the Host half. The native executable is optional infrastructure: when
 * it cannot run, the plugin still loads and the Settings page explains why.
 *
 * @param {any} ctx
 * @param {Partial<Config>} [config]
 */
export function apply(ctx, config = {}) {
  const host = new QuickAwakeHost(ctx, config)
  ctx.on('session/event', (session, event) => host.onEvent(session, event), { global: true })
  ctx.on('agent/assistant-stream', event => host.onStream(event), { global: true })
  ctx.effect(() => {
    void host.start()
    return () => host.dispose()
  }, 'quick-awake: companion, hotkey and bridge lifetime')

  ctx.inject(['connection'], (scope) => {
    scope.effect(() => {
      const dispose = scope.connection.rpc.handle(
        RPC_CHANNEL,
        (method, payload, signal, peer) => host.handleRpc(method, payload, signal, peer),
      )
      return () => { void dispose() }
    }, 'quick-awake: Host RPC')
  })
}
