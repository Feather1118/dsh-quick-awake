# Quick Awake · dsh-quick-awake 0.5.2

[中文使用指南](README.zh.md)

A floating input window for DSH Desktop on Windows. Exit DSH before replacing the plugin. Install the directory containing package.json and restart DSH to load the matching Host, browser bundle and native helper.

## Layout in 0.5.2

![Light window](docs/assets/v052-light.png)

Choose a session, create one or cycle answer modes on the row below the input. The footer reserves room for usage and hides secondary shortcuts as a whole when space is tight.

## Side docking in 0.5.1

Drag the footer within 28 logical pixels of either side of the monitor work area. Release on the highlighted edge to fold into a small arrow tab. Hover for a preview, or click the tab or use the hotkey to type. An unfocused preview retracts half a second after the pointer leaves. A focused window retracts when it loses focus. The dot turns mint when a reply completes.

Drag the expanded window away from the edge to undock. Right-click the footer to disable docking or reset the position. With position memory enabled, the tab returns on restart. Esc and × hide both the window and tab until the next hotkey press.

## Using 0.5

- Press Win+Shift+Z to focus the window. Right-click the footer for position memory, reset, mouse monitor, hide on blur and hotkey toggling.
- Click the mode to the right of the new session button to cycle through brief, normal and detailed replies. Ctrl+Enter sends verbatim once. Shift+Enter inserts a newline. Slash commands remain unchanged.
- Click the target to search recent titles. Switching targets cancels the previous reply monitor and preserves the draft, including images. Verify the target before sending. If delivery is uncertain, check DSH before retrying.
- Text previews refresh at most once every 80 ms. Busy sessions skip preview and show the latest reply after the queue drains. Copy or expand up to 64,000 characters. Open brings DSH forward and requests navigation on the next page heartbeat, typically within three seconds.
- Paste an image-only clipboard or drop one PNG/JPEG. The encoded PNG must fit 2 MiB. Click the image indicator to remove it. Image support depends on the model. Dropping TXT, MD, JSON or CSV inserts text into the draft for review.
- Window preferences and answer mode persist in `%LOCALAPPDATA%\DSH\QuickAwake\window.ini`. Drafts and images stay in memory until sent or discarded. Sent content is handled by DSH.
- On Windows x64 with Node 24 and .NET Framework, run `npm ci`, `npm run build:client`, `npm run build:helper`, `npm run test:unit` and `powershell -NoProfile -STA -ExecutionPolicy Bypass -File test/native.ps1`.

---

## 0.4 archive

The screenshots, behavior, privacy notes and development results below describe the earlier release.

English | [中文](README.zh.md)

Press **Win+Shift+Z** and a 460px window **stays resident at the top centre of the screen**. Send to the DSH session you are viewing, pick another from the target chip, or press **＋ 新建会话**. A **↑ send** and an **× close** button sit to the right of the input; replies appear in a short "DSH 回复" card above the composer. **Drag the window with the mouse** by any empty part, and read the **last-conversation token count** at the right of the hint row.

![Resident window with a reply and last-conversation token usage](docs/assets/v4-reply-usage-light.png)

More captures: `docs/assets/v4-usage-light.png` (base state, last conversation 499 tokens and the six-dot drag grip), `v4-reply-usage-light.png` (auto-refreshed to 570 tokens after the reply), `v4-picker-light.png` (usage visible with the picker open); `v3-*.png` and `v3-settings.webp` cover alignment and the new-session defaults.

## What it does

- **Resident at the top**: the window shows itself on start, docked top-centre of the primary screen (measured at `(730, 0)` on a 1920px display), always on top, and **no longer hides when it loses focus**. Dismiss it with **×** (or Esc), bring it back with `Win+Shift+Z`. It is absent from the taskbar.
- **Drag with the mouse**: hold the left button on any non-interactive part of the window — the hint row (with its six-dot grip), the reply card, or the empty padding — and drag; the pointer becomes a four-way move cursor there. The window stays inside the primary work area. A dragged position is kept for the rest of this run (hide with ×/Esc then use the hotkey: still there; reply/picker growth does not snap it back); a companion/DSH restart returns it to the top centre. Input, ↑/×, chip and new-session buttons still click normally (with the picker open, a click on empty space closes it first).
- **Last-conversation tokens**: the right side of the hint row shows `上次对话 · N tokens` for the target session, where N is the sum of provider-reported usage of every recorded `assistant/message` in the newest turn — uncached input + output + cache read + cache write. Measured: 460 input + 39 output = **499 tokens** for one Q&A; after a new reply the line refreshed automatically from 499 to **570**, matching the sum of `tokenUsage.last.buckets` in the DSH session projection. It is refreshed on target switch/selection and on window show, and forced when a reply completes. Nothing is shown when the session has no usage yet; a running session shows the current turn's settled usage, which grows with steps. With very large numbers the key hint on the left is ellipsized.
- **Buttons beside the input**: `↑` sends, `×` closes (hides the floating window; it never deletes a DSH session). `↑` is a dim grey circle while the text is empty; with sendable text it turns brand-coloured with a contrasting arrow. It is dim while sending or unavailable. With no target, `↑` (or Enter) opens the picker.
- **Session picker**: click the `发送到 · session ▾` chip to list the 20 most recent non-subagent sessions (7 visible rows; wheel, ↑ ↓, PageUp/PageDown, Enter, Esc closes just the list). The dropdown's **left and right edges match the target chip**, not the whole window. The viewed session is tagged `当前`, the target `已选`, running sessions carry a dot.
- **Pin or follow**: the target follows the viewed session until you pick another one; then it is pinned across main-window switches. Picking the `当前` row returns to following.
- **Defaults for new sessions**: Settings chooses session mode, model and reasoning effort. Sessions created from the floating window default to **Chat mode (`agentPreset: chat`)**, **Default model (follows the DSH default)** and **reasoning `low`**. `＋ 新建会话` calls `create({ cwd, agentPreset })` in the current workspace and then `agent.model.select({ provider, model, reasoningEffort })` on **that agent only**. Existing sessions and the DSH global default model/effort are untouched.
- **Reply card**: after a send the window stays open and a "DSH 回复" card appears above the composer (460 wide, plain text, max 4 lines with ellipsis): `正在思考…` first, then the newest visible assistant text of that turn. The window's top edge stays docked at the screen top, so the window grows downward and the composer moves down out of the way; the card remains above the input. Hiding with × / Esc keeps the last reply for the next summon; switching/creating a session or sending again clears it and aborts the old wait.
- **Short replies**: ordinary prompts get a final line appended — `（小窗速答：请尽量简短，不超过 60 字。）`; `/` commands are sent verbatim. Display-side 4-line clipping and a ~600-char normalisation cap are the second guard.
- **Keys**: `Enter` sends (or selects the highlighted row in the picker); `Shift+Enter` newline; `Esc` closes the picker first, otherwise hides the window keeping draft and last reply. Enter during IME composition confirms candidates; repeated Enter while sending is ignored. Failures keep the text with a clickable `重试`.
- **Settings → Quick Awake**: enable switch, shortcut recorder (main key plus at least one Ctrl/Alt/Win modifier; conflicts rejected, previous key kept), and the **new-session defaults** (mode, model, reasoning effort dropdowns), save and restore defaults. The model list comes from `modelController.catalog()`; reasoning options follow the chosen model; the Host rejects unsupported combinations on save. Saved defaults apply to later sessions created from the window immediately.

## Window size (96 DPI captures)

| State | Size |
| --- | --- |
| Base: composer + ↑/× + target chip + new button + hint | 460 × 105 |
| Base + reply card (two lines of Chinese) | 460 × 222; one line about ×197, at most 4 lines |
| Base + picker (7 visible rows) | 460 × 337 |
| Picker width | equal to the target chip (324px here, left 16); the new-session button stays to its right |

## Install

Installed and enabled in the local `desktop` profile. **After the very first install restart DSH Desktop fully** so the page Client half loads. Later Host/companion/Client changes arrived through plugin reload and page HMR during verification.

Manual: **Plugins → Add plugin**, pick this folder, enable and restart when asked.

## Using it

| Action | Result |
| --- | --- |
| `Win+Shift+Z` | Shows the window again and focuses the input |
| Click target chip / Enter with no target | Toggles the picker aligned to the chip |
| ↑ ↓ / PgUp PgDn / wheel / Enter in the picker | Browse and choose a session |
| Click `＋ 新建会话` | Creates a DSH session in the current workspace with the configured mode/model/effort and targets it |
| Click `↑` or press Enter | Sends to the target; `↑` is dim and inert when text is empty or sending; no target opens the picker |
| `Shift+Enter` | Newline (up to 6 visible lines, then the caret scrolls) |
| Click `×` or Esc | Hides the floating window (session untouched; draft and last reply kept); Esc closes an open picker first |
| Hold the left button on the hint row / reply card / padding and drag | Moves the window (four-way cursor; position kept for this run, top centre after a companion restart) |
| Settings → Quick Awake | Switch, shortcut, mode/model/effort defaults, save / restore defaults |

"Currently viewed" is the session whose composer is mounted on the page. On a page without one (e.g. Settings), with no pinned target, the chip says `选择会话 ▾` and the list or new-session button can establish a target. **Losing focus does not hide the window.**

## Architecture

```
DSH Desktop (Electron)
├─ main: window, tray, dsh-desktop:boot injection (cached at startup)
└─ Host (Node): dsh runtime + this plugin's Host half
   ├─ index.js: viewing/target, config + options cache, RPC, session actions, reply watcher
   │    uses sessionController, agentPresets, modelController, agentDefaultModel, agents
   ├─ loopback 127.0.0.1:<random port> + one-off random token
   │    └─ bin/QuickAwakeHelper.exe (41,984 byte WinForms companion)
   │         global hotkey, top-resident card, chip, picker, ↑/×, reply card, IME/theme
   └─ Client (page): conversation.input.overlay reporter + theme tokens;
        settings.section (Switch + shortcut + three new selects)
```

- **viewing** comes from the Reporter heartbeat (3s, includes theme tokens); **target** follows it until a manual pick/new session pins it; selecting the `当前` row unpins.
- **Sessions**: `sessionController.list({}, signal)`, 20 most recent non-subagent sessions by `updatedAt`; title from `projections.values.title`, plus `running` / `cwd`. Refreshed on window show, picker open, send, reply completion and creation.
- **Options**: at start the Host calls `agentPresets.list()` (built-ins `standard/chat/ptc/minimal/cordis` plus custom) and `modelController.catalog()` (`default`, provider groups, per-model `reasoning.efforts`). Snapshot exposes them to Settings, which polls briefly until `options.loaded`. Saving goes through `configForms` into `~/.dsh/profiles/desktop/cordis.patch.yml` under `quick-awake.config`.
- **New session**: `sessionController.create({ cwd, agentPreset: 'chat' })` (cwd from the viewed session, then target/list); then `ctx.agents.get(sessionId).model.select({ provider, model, reasoningEffort: 'low' })`. **`sessionController.selectModel` is deliberately not used**: it also calls `agentDefaultModel.saveSelection` and would overwrite the DSH global default. With model "Default" the provider/model come from `agentDefaultModel.currentSelection()`; an effort unsupported by the chosen model falls back to the model default with a warning.
- **Reply tracking**: before sending, Host records `sessionController.state(...).cursor` as `afterSeq`; once `prompt(..., { mode: 'queue' })` is accepted it loops `sessionController.wait({ sessionId, afterSeq, maxMessages: 4, timeoutMs: 20000 }, signal)`. At `idle`, the newest `assistant/message` text blocks are joined (reasoning/tool-call blocks ignored); `input-required` shows a confirm-in-DSH notice; about 20 minutes is the cap. A new send, session switch/create or Host disposal aborts the old wait.
- **Dragging**: when a Form `MouseDown` falls through every interactive rect (hint row, reply card, padding) the form enters dragging: it records `dragStartScreen = PointToScreen(e.Location)` and `dragStartLocation`, then `MouseMove` applies the `PointToScreen(e.Location) − dragStartScreen` delta to `Location` and clamps to the work area; mouse capture stays until `MouseUp`. `userPositioned` then stops `ShowQuick` from re-centring. The six-dot grip is painted at the right of the hint row.
- **Last-turn usage**: on target change, list refresh and reply completion (forced), Host calls `sessionController.events({ address: { kind: 'session', sessionId }, maxMessages: 200 }, AbortSignal.timeout(4000))`. `extractLastTurnUsage` finds the newest turn carrying usage and sums `inputTokens/outputTokens/cacheReadTokens/cacheWriteTokens` (`inputTokens` is uncached input) over all its `assistant/message` events into `{ turn, steps, tokens, input, output, cacheRead, cacheWrite, sessionId }`, exposed as snapshot `usage`. A 1.2s throttle and sequence guard stop stale results from overwriting a newer target; read failures only log a warning and show nothing. The wire `tokenUsage` projection exposes totals only, so per-turn sums come from event records.
- The WinForms companion parses `sessions` from the JSON state as `IEnumerable` because `JavaScriptSerializer` inside the exe produces `ArrayList` for arrays.
- Disabling/removing the plugin unregisters the hotkey, stops the companion and closes the listener.

## Known limits

- Windows 10/11 DSH Desktop only; the Host now requires the installed DSH's `agentPresets`, `modelController`, `agentDefaultModel` and `agents` services (verified on this build).
- The window starts docked to the **primary** screen and can be dragged anywhere inside its work area; the dragged position lives in companion memory for this run and resets to top centre after a companion/DSH restart. Mixed-DPI/multi-monitor setups may blur or place it on the primary. Native WinForms rendering, no acrylic, no keyboard hook (exclusive fullscreen games may cover it).
- Picker lists only the 20 recent non-subagent sessions; no search/rename/archive. A deleted target fails the next send and is cleared.
- Reply card is plain text, at most 4 lines, no Markdown/code-block rendering; only the newest assistant text of that turn is shown. Sessions needing approval/question show the confirm-in-DSH notice. If the target was busy with another task, the newest assistant message after the queue drains is shown.
- Drafts and last reply live only in memory and vanish on plugin disable, companion exit or DSH quit. **When a reply card appears the composer moves down** because the top edge is pinned to the screen top and cannot grow upward past it.
- **The token number** sums only the newest turn's recorded assistant/message usage; other turns and other calls (e.g. subagents) are excluded. It grows while a turn runs, is omitted when the provider reported no usage or the read fails, includes cache reads, and is not a billing figure. In an extreme turn with more than 200 assistant messages the earliest steps may fall outside the fetched window.
- Slash-prefixed text is sent verbatim without the short-answer note. No attachments, drag-and-drop or voice.
- The Settings model dropdown lists all routable models, but automated acceptance only changed the reasoning effort and confirmed it applied; choosing a custom model and the invalid-combination notice were not exercised in the UI. Changing model resets an unsupported effort to "Default (unspecified)".

## Privacy

One global hotkey; only your typed text, the sent session's reply and your chosen defaults are processed. No screenshots, keyboard hook, other-app reading or send history. Drafts and last reply stay in the companion's memory; sent text goes into the DSH session log like composer input. The local bridge binds `127.0.0.1` with a fresh random token per launch. Settings are stored in the DSH profile config.

## Development

- Client: `node scripts/build-client.mjs` (`$env:ELECTRON_RUN_AS_NODE='1'; & $env:DSH_NODE_EXECUTABLE scripts/build-client.mjs` here). This round changed `src/client/SettingsSection.tsx` and `src/client/locales.ts`; the rebuilt bundle hot-updated the running GUI.
- Companion: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-helper.ps1` after disabling the plugin to release the exe. Source `native/QuickAwakeHelper.cs`, product 43,520 bytes.
- Unit tests: `node --test test/shared.test.mjs` — 13 tests (shortcuts, RPC channel, brevity wrapper, reply extraction/normalisation, settingsOf defaults, `extractLastTurnUsage` newest-turn sum).
- Host check: `node --check index.js`.
- Reload Host/companion with `plugin_manager set_plugin`; the companion re-shows itself at the top after restart. `scripts/dev-screenshot.ps1` captures only this plugin's own window.

Implementation decisions and acceptance records: [docs/specs/global-quick-awake.md](docs/specs/global-quick-awake.md).
