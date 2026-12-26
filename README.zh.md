# 快捷唤醒 · dsh-quick-awake 0.5.2

Windows 上的 DSH Desktop 快捷输入窗。首次安装请在插件管理中选择包含 package.json 的目录，然后完整重启 DSH。升级前先退出 DSH，确保原生程序已释放。Host、客户端、EXE 需要一起更新。

## 0.5.2 小窗排版

![浅色小窗](docs/assets/v052-light.png)

输入区下方依次为会话选择、＋ 新建、回答模式。点击最右侧的「速答」可切换模式。底栏左侧显示快捷键，右侧显示上轮用量。空间不足时优先保留完整数字和发送提示。会话标题过长时只省略标题文字，点击可以在更宽的列表里查看。

[深色预览](docs/assets/v052-dark.png) · [长标题与图片草稿](docs/assets/v052-long.png)

## 0.5.1 左右贴边

拖动底部空白处或六点把手，窗口距离当前屏幕工作区左边或右边 28 个逻辑像素以内时会出现高亮线。松手后，窗口用约 180 毫秒收成侧边标签。标签沿用上箭头图标，回复完成时圆点变为薄荷绿。

- **预览**　鼠标悬停约 180 毫秒展开，不主动抢焦点。未点击时移开约半秒自动收回。刚收起时如果指针还在标签上，请先移开再移入。
- **输入**　单击标签或按快捷键展开并聚焦。切换到其他窗口后自动收回标签。Esc 或 × 会完全隐藏，再按快捷键唤醒。
- **解除**　展开后拖出吸附区松手。右击底部空白处可关闭「左右贴边自动收起」，或通过「重置位置」回到顶部。启用记住拖动位置后，下次启动会恢复贴边标签。
- **升级**　退出 DSH 后同步更新原生程序与源码。原有窗口偏好可继续使用。原生构建入口为 `scripts/build-helper.ps1`，同时编译 `QuickAwakeHelper.cs` 和 `EdgeDock.cs`。

## 0.5 使用指南

| 操作 | 效果 |
| --- | --- |
| Win+Shift+Z | 唤醒并聚焦。右击底部空白处可设置再次按键隐藏、失焦隐藏、记住位置、跟随鼠标所在屏幕或重置位置 |
| 点击会话行右侧模式 | 循环切换速答、普通、详细。默认速答会附加 60 字提示，详细会附加分析提示 |
| Enter / Ctrl+Enter / Shift+Enter | 按当前模式发送 / 原文发送一次 / 换行。斜杠命令保持原文 |
| 点击目标会话 | 输入标题片段筛选最近 20 个会话及当前目标，Esc 返回草稿 |
| 回复区的复制、展开、打开 | 复制可见正文、滚动阅读、唤起 DSH 并通过下一次页面心跳请求定位会话（通常需等 0–3 秒） |
| Ctrl+V / 拖入图片 | 纯图片剪贴板或单个 PNG、JPEG 文件。每条消息一张，重新编码为 PNG 后最多 2 MiB。点「图片 ×」移除，模型须支持图片 |
| 拖入 TXT、MD、JSON、CSV | 将文本插入草稿，发送前请核对内容。总计限 50,000 字符，不上传原文件 |

小窗只展示模型的文字内容，约每 80 毫秒刷新一次。会话忙碌、流中断或缺少事件时等待最终记录。队列中有多条消息时显示完成时的最新回答。复制和展开最多保留 64,000 个字符。结果未知时请先在 DSH 核对，避免重复发送。

切换目标会取消旧回复监听，保留未发送的草稿和图片。请核对目标后发送。新建会话优先采用主窗口当前会话的目录，无当前会话时使用固定目标的目录。已选会话的目录无法确认时停止创建。没有任何目标时由 DSH 决定默认目录。

窗口位置、开关和速答模式保存在 `%LOCALAPPDATA%\DSH\QuickAwake\window.ini`。草稿、图片和回复仅在内存中暂存。插件只在手动粘贴时访问剪贴板。发送内容由 DSH 按相应会话处理。

## 构建与检查

使用 Windows x64、Node 24 和 .NET Framework 4.x 编译器。

```powershell
npm ci
npm run build:client
npm run build:helper
npm run test:unit
powershell -NoProfile -STA -ExecutionPolicy Bypass -File test/native.ps1
```

---

## 0.4 版本记录

以下截图、测试结果、隐私说明和架构描述均为旧版记录。当前行为以上方 0.5 使用指南为准。

按 **Win+Shift+Z**，一个 460px 宽的小窗**常驻在屏幕顶部居中**：直接向当前正在查看的 DSH 会话发消息，也可以点目标胶囊切换会话、点「＋ 新建会话」。输入框右侧是 **↑ 发送**与 **× 关闭**；回复显示在输入区上方展开的「DSH 回复」卡片里，尽量简短。小窗可**按住空白处用鼠标拖动**到任意位置；底部提示行右侧会自动显示 **上次对话 · N tokens**。

![带回复与上次对话用量的常驻小窗](docs/assets/v4-reply-usage-light.png)

更多实拍：`docs/assets/v4-usage-light.png`（基础状态、上次对话 499 tokens 与六点拖动把手）、`v4-reply-usage-light.png`（回复后自动更新为 570 tokens）、`v4-picker-light.png`（选择器状态也显示用量）；`v3-*.png`（胶囊对齐、默认参数设置）、`v3-settings.webp`。

## 功能

- **常驻顶部**：小窗启动后自动显示，固定在主屏顶边居中（实测 1920 宽屏上位于 `(730, 0)`），始终置顶；**失焦不再自动隐藏**。需要它让开时点输入框右侧的 **×**（或按 `Esc`），之后按 `Win+Shift+Z` 可再次唤起并聚焦输入框。窗口不占任务栏。
- **鼠标拖动**：在小窗的任意非交互区域按住鼠标左键拖动即可移动窗口——底部提示行（右侧有六点把手）和回复卡片都可以拖，空白边距也可以；悬停时鼠标变为四向箭头。拖动被限制在主屏工作区内；拖动后的位置在本次运行内保留（按 ×/Esc 隐藏后再按热键仍在原位；回复/选择器出现也不会跳回顶部）。伴侣进程或 DSH 重启后会回到主屏顶部居中。输入框、↑/×、目标胶囊、新建按钮等交互控件仍正常点击，不会误触发拖动（选择器打开时点空白先关闭选择器）。
- **上次对话 Token**：底部提示行右侧自动显示目标会话的「上次对话 · N tokens」——N 为最近一个 turn 中所有已记录 `assistant/message` 的 provider 报告 usage 之和：未缓存输入 + 输出 + 缓存读 + 缓存写（实测一次问答：460 输入 + 39 输出 = 499 tokens）。切换/选择会话、打开小窗时刷新；通过小窗发送后，回复完成时自动刷新（实测 499 → 570，与 DSH 会话投影 `tokenUsage.last.buckets` 合计一致）。该会话没有可用 usage 时不显示此文字；运行中的会话显示当前 turn 已落盘的用量并会随步骤增长。数字较大时提示行左侧的按键说明会被省略号截短。
- **输入框右侧的按钮**：`↑` 发送、`×` 关闭（隐藏悬浮小窗，**不会删除 DSH 会话**）。文本为空时 `↑` 是暗灰底；有可发送文本时变成品牌色亮底、白色/深色对比箭头；发送中或不可用时同样为暗态。没有目标时点 `↑` 或按 Enter 会先打开会话列表。
- **会话选择器**：点左侧「发送到 · 会话名 ▾」胶囊，展开最近 20 个非 subagent 会话（同时 7 行，可用滚轮 / ↑ ↓ / PageUp PageDown 浏览，Enter 选择，Esc 只关列表）。**下拉框的左右边界与「发送到」胶囊完全对齐**（不是与整个窗口对齐）。当前页面正在查看的会话标「当前」，当前目标标「已选」，运行中的会话带圆点。
- **固定 / 跟随**：默认跟随页面正在查看的会话。选了**其他**会话后目标固定为它，主界面切到别的会话不会改掉小窗目标；选回「当前」会话即恢复跟随。
- **新建会话的默认参数**：在设置页可配置会话模式、模型、思考方式；从悬浮窗新建的会话默认 **聊天模式（agentPreset `chat`）**、**模型默认（跟随 DSH 当前默认模型）**、**思考方式 `low`**。点「＋ 新建会话」时 Host 用 `create({ cwd, agentPreset })` 在当前工作区新建会话，并对该会话调用 `agent.model.select({ provider, model, reasoningEffort })` 设置**会话级**模型/思考；不会修改已有会话，也不会改 DSH 的全局默认模型或默认思考强度。
- **回复卡片**：发送成功后窗口不隐藏，输入区上方出现「DSH 回复」卡片（宽 460、最多 4 行、超出省略）；先显示「正在思考…」，随后显示该轮最新的助手文字回复（纯文本）。窗口顶边始终钉在屏幕顶部，所以回复出现时窗口向下变高、输入区随之下移让位；卡片仍在输入区上方。按 × / Esc 隐藏后再次唤起仍保留上次回复；切换会话、新建会话或再次发送会清空旧回复并中止等待。
- **简短回复**：普通消息发送前自动在末尾附一行「（小窗速答：请尽量简短，不超过 60 字。）」；以 `/` 开头的 DSH 命令保持原文。回复显示侧还有 4 行上限与约 600 字的规整截断。
- **键位**：`Enter` 发送（选择器打开时选中当前行）；`Shift+Enter` 换行；`Esc` 先关列表、否则隐藏小窗并保留草稿与上次回复。中文输入法组合期间按 Enter 只确认候选、不会误发；发送中忽略再次发送。失败保留原文并显示可点击的「重试」。
- **设置页「设置 → 快捷唤醒」**：总开关、快捷键录制（`Win` / `Ctrl` / `Alt` 至少一个 + 主键，拒绝单键与纯 Shift、冲突提示、恢复默认值）、**悬浮窗新建会话的默认设置**（会话模式、模型、思考方式三个下拉）。模型列表来自 DSH 实时的 `modelController.catalog()`，思考档位随所选模型变化；保存时 Host 校验组合，非法组合会提示重选。改完保存立即生效，只影响之后从悬浮窗新建的会话。

## 窗口尺寸（96 DPI 实拍）

| 状态 | 尺寸 |
| --- | --- |
| 基础：输入区 + ↑/× + 目标胶囊 + 新建按钮 + 提示行 | 460 × 105 |
| 基础 + 回复卡片（两行中文） | 460 × 222；1 行约 ×197，最多 4 行 |
| 基础 + 会话选择器（7 行可见） | 460 × 337 |
| 选择器宽度 | 与「发送到」胶囊相同（本窗口 324px，左 16）；「＋ 新建会话」在它外右侧 |

## 安装

本机已通过插件管理器安装到 `desktop` profile 并启用。**首次安装后请完全退出并重新打开 DSH Desktop**（页面端的 Client 半要在重启后才加载）。之后 Host / 伴侣 / Client 改动由插件管理器启停或页面热更新生效。

手工安装：**插件 → 添加插件**，选择本目录（含 `package.json` 与 `cordis.patch.yml`），启用并按提示重启。

## 使用

| 操作 | 行为 |
| --- | --- |
| `Win+Shift+Z` | 重新显示小窗并聚焦输入框（窗口常驻时已在屏幕上） |
| 点「发送到 · … ▾」/ 没有目标时按 Enter | 展开 / 收起会话选择器（与胶囊同宽） |
| 列表里 ↑ ↓ / PgUp PgDn / 滚轮 / Enter | 浏览并选择会话 |
| 点「＋ 新建会话」 | 在当前工作区新建 DSH 会话（聊天模式 + 已配置的模型/思考），设为目标 |
| 点 `↑` 或按 `Enter` | 发送到当前目标；文本为空 / 发送中时 `↑` 暗且不可点；没有目标时打开列表 |
| `Shift+Enter` | 输入框内换行（最多 6 行高度，之后光标自动滚动） |
| 点 `×` 或 `Esc` | 隐藏悬浮小窗（不删除会话；草稿与上次回复保留）；列表打开时 Esc 先关列表 |
| 在提示行 / 回复卡片 / 空白边距按住左键拖动 | 用鼠标移动小窗（悬停为四向箭头；本次运行内记住位置，重启伴侣回顶部） |
| 设置 → 快捷唤醒 | 开关、快捷键、会话模式 / 模型 / 思考方式默认值、保存 / 恢复默认值 |

「当前会话」指当前页面正在查看的会话（聊天输入框挂载中的那个）。在设置页等没有当前会话的页面打开小窗时，若之前没固定过目标，会显示「选择会话 ▾」，可从列表里选一个或新建。**失焦（点去别的窗口）不会隐藏小窗。**

## 架构

```
DSH Desktop（Electron）
├─ 主进程：窗口、托盘、dsh-desktop:boot 注入（启动时缓存）
└─ Host 进程（Node）：dsh runtime、本插件的 Host 半
   ├─ index.js：viewing / target、配置与选项缓存、RPC、会话操作、回复追踪
   │    └─ 使用 sessionController + agentPresets + modelController + agentDefaultModel + agents
   ├─ 本地回环 127.0.0.1:<随机端口> + 一次性随机 token
   │    └─ bin/QuickAwakeHelper.exe（41,984 字节 WinForms 伴侣，随包）
   │         全局热键、顶部常驻小窗、胶囊、选择器、↑/×、回复卡片、IME/主题
   └─ Client 半（页面）：conversation.input.overlay 当前会话上报 + 主题令牌；
        settings.section 设置页（含三个新下拉）
```

- **viewing** 来自页面 Reporter（每 3 秒心跳，含主题令牌）；**target** 是发送目标，默认跟随 viewing，手动选择/新建后 `pinned`，直到选回当前会话或另选。
- **会话列表**：`sessionController.list({}, signal)`，保留最近 20 个非 subagent 会话，`updatedAt` 降序；`title` 取 `projections.values.title`，含 `running` / `cwd`。小窗显示、选择器打开、发送/回复/新建时刷新。
- **选项**：Host 启动时并行读 `agentPresets.list()`（内置 `standard/chat/ptc/minimal/cordis` 加自定义）与 `modelController.catalog()`（`default`、各 provider 的模型、每个模型的 `reasoning.efforts`），通过状态快照给设置页渲染下拉；设置页在 `options.loaded` 之前短暂轮询。保存经 `configForms` 写入 `~/.dsh/profiles/desktop/cordis.patch.yml` 的 `quick-awake.config`。
- **新建会话**：`sessionController.create({ cwd, agentPreset: 'chat' })`（cwd 优先当前查看会话，其次目标/列表）；随后 `ctx.agents.get(sessionId).model.select({ provider, model, reasoningEffort: 'low' })`。**不使用 `sessionController.selectModel`**，因为它会在后台 `agentDefaultModel.saveSelection`，把选择写回 DSH 全局默认。模型为默认时取 `agentDefaultModel.currentSelection()` 的 provider/model；思考档位若不被所选模型支持会退回模型默认并记警告。
- **回复追踪**：发送前记 `sessionController.state(...).cursor` 为 `afterSeq`；`prompt(..., { mode: 'queue' })` 被接受后循环 `sessionController.wait({ sessionId, afterSeq, maxMessages: 4, timeoutMs: 20000 }, signal)`。`idle` 时取最新 `assistant/message` 的 `text` 块（忽略 reasoning/tool-call）；`input-required` 提示去 DSH 确认；约 20 分钟上限。再次发送、切换/新建、宿主销毁都 Abort 旧等待。
- **拖动**：WinForms 窗体未被交互控件覆盖的区域（提示行、回复卡片、空白边距）在 `MouseDown` 落空时进入拖动：记录 `dragStartScreen = PointToScreen(e.Location)` 与 `dragStartLocation = Location`，`MouseMove` 用 `PointToScreen(e.Location) − dragStartScreen` 的位移更新 `Location` 并 `ClampToScreen()`，`Capture` 捕获鼠标直到 `MouseUp`；之后 `userPositioned = true`，`ShowQuick` 不再居中回顶部。六点把手画在提示行右端。
- **上次对话用量**：Host 在目标变更、列表刷新、以及回复完成（强制）时调用 `sessionController.events({ address: { kind: 'session', sessionId }, maxMessages: 200 }, AbortSignal.timeout(4000))`；`extractLastTurnUsage` 取含 usage 的最新 turn，对所有 `assistant/message.data.usage` 的 inputTokens/outputTokens/cacheReadTokens/cacheWriteTokens 求和（`inputTokens` 为未缓存输入），得到 `{ turn, steps, tokens, input, output, cacheRead, cacheWrite, sessionId }` 并放入快照 `usage`。有 1.2 秒节流与序号守卫防止旧结果覆盖新目标；读取失败只记警告、不显示。`tokenUsage` 的对外投影只有累计 totals，所以按 turn 汇总走的是事件记录。
- 主题令牌仍由 Reporter 上报；小窗控件（胶囊、新建、↑、×、回复卡）都用令牌配色，亮暗主题通用。
- 插件禁用/卸载：注销热键、结束伴侣、关闭监听。伴侣进程中的 `JavaScriptSerializer` 会把 JSON 数组反序列化为 `ArrayList`，解析 `sessions` 要按 `IEnumerable` 遍历（已修）。

## 已知限制

- 仅 Windows 10/11 的 DSH Desktop；新宿主依赖当前版本 DSH 的 `agentPresets` / `modelController` / `agentDefaultModel` / `agents` 服务（本机版本已验证）。
- 小窗默认固定在**主屏**工作区顶部居中；可拖动到主屏内任意位置，拖动位置只保存在伴侣内存（本次运行），重启伴侣/DSH 后回到顶部居中，窗口整体被夹在工作区内。多显示器/不同缩放比时可能有轻微模糊或只在主屏。原生 WinForms 渲染，无 Acrylic；无键盘钩子，全屏独占游戏里可能被盖住。
- 会话选择器只列最近 20 个非 subagent 会话，无搜索/重命名/归档；被删除的目标会在下次发送报错并清空。
- 回复卡片为纯文本、最多 4 行，不渲染 Markdown/代码块；只显示该轮最新的助手文字，工具调用与推理过程不显示。需要审批/提问时提示到 DSH 确认。目标若原本在跑别的任务，显示的是队列结束后的最新助手消息。
- 草稿与上次回复只在内存；停用插件、伴侣退出或 DSH 退出后丢失。**回复卡片出现时输入区会随窗口向下移动**（顶边钉在屏幕顶部，不能向上越出屏幕）。
- **Token 数字**只汇总最新 turn 的已记录 assistant/message usage，不含其它 turn 或其他调用；运行中会随步骤增长；provider 未上报或读取失败时不显示；缓存读也计入总量，不代表账单金额；极端情况下一个 turn 超过 200 条 assistant 消息时更早步骤可能未计入。
- `/` 命令原样发送不加速答提示。不支持附件、拖拽、语音。
- 设置页的模型下拉列出了全部可用模型，但自动化验收只实际改了「思考方式」并确认生效；自定义模型路径与非法组合提示未在 UI 中逐项实测。切换模型会自动把不支持的思考档位重置为「默认（不指定）」。

## 隐私

只注册一个热键；只处理你在小窗里输入的文字、所发会话的回复以及你选择的默认参数。不截屏、不装键盘钩子、不读其它应用、不保存发送历史。草稿与上次回复只在伴侣进程内存中；成功发送会进入 DSH 会话日志（与主输入框相同）。本地桥只监听 `127.0.0.1`，每次启动随机 token。设置值存于 DSH profile 配置。

## 开发

- Client 构建：`node scripts/build-client.mjs`（本机：`$env:ELECTRON_RUN_AS_NODE='1'; & $env:DSH_NODE_EXECUTABLE scripts/build-client.mjs`）。本次改了 `src/client/SettingsSection.tsx` 与 `src/client/locales.ts`，重建后由页面 HMR 生效（已在运行中的 GUI 验证）。
- 伴侣构建：`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-helper.ps1`（先停用插件释放 exe；.NET Framework 4 `csc.exe`）。源码 `native/QuickAwakeHelper.cs`（43,520 字节成品）。
- 单元测试：`node --test test/shared.test.mjs`（当前 13 项：快捷键、RPC 通道、速答包装、回复提取/规范化、settingsOf 新默认值、`extractLastTurnUsage` 最新 turn 用量汇总）。
- Host 语法：`node --check index.js`。
- Host/伴侣热重载用 `plugin_manager set_plugin` 启停；伴侣重启后自动在顶部显示。`scripts/dev-screenshot.ps1` 是开发期截取小窗的脚本（不发验证所需以外的事件）。

目录：`index.js`（Host）、`src/shared.mjs`（共享纯逻辑）、`src/client/`（页面半）、`native/` + `bin/`（伴侣源码与成品）、`docs/`（详情页、规格、截图）、`locale/`（插件列表文案）。

实现决策与验收记录见 [docs/specs/global-quick-awake.md](docs/specs/global-quick-awake.md)。
