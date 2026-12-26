# Quick Awake 0.6.1

[中文指南](README.zh.md) · [Changelog](CHANGELOG.md)

Press **Win+Shift+Z** to ask a question in DSH Desktop without leaving your current app. Pick a session, send a message, then return through a notification when the answer is ready.

![Quick Awake using the 0.5.2 layout](docs/assets/v052-light.png)

## Install

On Windows 10/11 x64, save any unsent drafts and fully exit DSH before replacing the plugin. Install the directory containing package.json, enable one copy and restart Desktop. Update the Host, browser bundle and helper together. The manifest targets DSH `^0.4.0-rc.1`. The branch includes a cross-compiled .NET helper. Rebuild on Windows with the commands below if preferred.

Settings → Quick Awake controls the shortcut and new-session preset, model and reasoning effort. Existing sessions and global model defaults are unchanged.

## Drafts and background replies

Right-click the footer or drag grip. Turn on **发送成功后收起** and **回复时通知** together to work in the background.

| Menu option | Default | Behavior |
| --- | --- | --- |
| 加密保存文字草稿 | On | Save text per session after 500 ms without typing. Acceptance clears only the submitted draft |
| 加密保存上次回复 | Off | Restore the last completed text reply per session |
| 发送成功后收起 | Off | Hide or fold into the side tab after DSH accepts a message |
| 回复时通知 | Off | Show a status-only Windows notification. Click to reopen that session. Up to four tray icons are retained |

With either background option enabled, changing targets keeps the original wait alive. Otherwise switching targets cancels the wait. Disabling the plugin or quitting DSH ends background waits. Windows may silence notifications.

## Controls

- Enter sends, Ctrl+Enter sends unchanged once, Shift+Enter inserts a newline. Click the mode beside New to cycle brief, normal and detailed. Slash commands remain unchanged.
- Search recent titles or create a session. Picking a different session pins it. Pick the current session to follow Desktop again. Search covers 20 recent top-level sessions plus the target.
- Paste an image-only clipboard or drop one PNG/JPEG. The converted PNG must fit 2 MiB and the model must support images. Dropping TXT, MD, JSON or CSV inserts text into the draft, up to 50,000 characters.
- Copy, expand or open the reply in DSH. Open requests navigation on the next page heartbeat. The card displays plain text up to about 64,000 characters.
- Drag within 28 logical pixels of either side and release to dock. Hover to preview, click to focus or drag away to undock. Blue means idle, pulsing purple means busy, mint means unread, orange needs attention and red indicates an error.
- Esc closes the picker first, then hides the window. The footer menu also controls position memory, mouse monitor, hide on blur and hotkey toggling. Mixed DPI can still blur the window.

## Storage and limits

Preferences live in `%LOCALAPPDATA%\DSH\QuickAwake\window.ini`. Drafts and optional replies in the adjacent sessions directory use Windows DPAPI for the current user. Other programs running as that user may decrypt them. Turning off a storage option removes its local copies. Images and unaddressed drafts stay in memory. Abrupt shutdown can lose the last unsaved edit. Sent content remains in DSH.

One pending quick request per session, up to 16 sessions. The Host matches the user message source.rpcId to the outbound request and follows that turn. When attribution is ambiguous, check DSH before resending. Text previews refresh at most once every 80 ms and are skipped for busy sessions.

## Build and test

Use Windows x64, Node 24, npm and the .NET Framework 4.x compiler. Close the running helper before building.

```powershell
npm ci
node --check index.js
npm run build:client
npm run build:helper
npm run test:unit
powershell -NoProfile -STA -ExecutionPolicy Bypass -File test/native.ps1
```
