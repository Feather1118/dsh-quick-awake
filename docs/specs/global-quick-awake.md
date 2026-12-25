# DSH 全局快捷唤醒 · 设计方案

- 状态：已按反馈修订（2026-12-25），待确认替代热键
- 暂定包名：`dsh-quick-awake`（产品名「快捷唤醒」）
- 基线：本机 DeepSeek Harness Desktop `0.3.0-rc.5`（Electron 壳）

## 1. 一句话定位

任何应用在前台时按一下快捷键，在鼠标所在屏幕的上方弹出一个小输入框；输入一句话，按 Enter 就送进正在用的 DSH 会话。它是 DSH 聊天输入框的「随手入口」，不是启动器、搜索器或第二个聊天应用。

**默认假设**（未特别说明均按此设计）：

| 项 | 默认 |
| --- | --- |
| 平台 | Windows 10/11 的 DSH Desktop；浏览器版不做系统全局热键 |
| 默认快捷键 | `Win+Shift+Z`（本机实测可用；首选的 `Win+Z` 被系统占用，见 §7）；可在设置页录制修改 |
| 主键 | `Enter` 发送（运行中的会话按 DSH 原生 follow-up 排队）；`Shift+Enter` 换行 |
| 目标 | 只发给当前活跃会话；没有会话时提示用户自己去 DSH 新建，不自动新建 |
| 取消 | `Esc` 隐藏小窗并保留未发送文本；再次唤起恢复 |
| 权限 | 只注册一个热键、只处理输入的文本；不装键盘钩子、不截屏、不模拟按键 |

## 2. 体验设计

### 2.1 主流程

1. 用户在看浏览器、文档、终端或任何应用，按下快捷键。
2. 小窗在当前鼠标所在显示器上方约 1/5 高度、水平居中弹出，输入框立即聚焦。DSH 主窗口**不**被唤起，也不占任务栏。
3. 底部一行显示投递目标：「发送到 · 会话名」；当前没有会话时显示「没有可发送的会话 · 去 DSH 新建」。
4. 输入后按 Enter：文本交给目标会话；小窗变成一行确认「已发送 · 会话名」，约 1.2 秒后消失，不再抢焦点。若当前没有会话，Enter 不发送也不新建，草稿保留并提示先去新建。
5. 按 Esc 或点击别处：小窗隐藏，未发送文本留在内存；再次唤起时还在。发送成功才清空。

没有活跃会话时，点击「去 DSH 新建」只把 DSH 主窗口带到前台并停在新建会话入口，**不替用户创建会话**；用户自己完成新建后，再次唤起小窗，草稿仍在，Enter 即可发到新会话。

### 2.2 状态与反馈

| 状态 | 界面表现 | 退出方式 |
| --- | --- | --- |
| 空闲/未打开 | 不存在窗口 | 快捷键弹出 |
| 输入中 | 单行，自动长高到最多 6 行，超出内部滚动 | Enter 发送；Esc 隐藏 |
| 发送中 | 底部目标行变为「正在发送…」，忽略重复 Enter | 成功或失败 |
| 成功 | 一行确认「已发送 · 会话名」，约 1.2 秒后隐藏 | 自动 |
| 失败 | 保留原文，目标行下方一行错误 + 「重试」；不自动清空 | Enter 重试；Esc 隐藏保留 |
| 无会话 | 底部目标显示「没有可发送的会话 · 去 DSH 新建」；Enter 不发送、不新建，草稿保留 | 用户自己到 DSH 新建会话后再次热键 |

要点：

- **不猜目标、不自动新建**：页面主动查看的会话才算「当前会话」，后台刚有新回复的会话不算。没有活跃会话时明说「没有可发送的会话」，由用户自己到 DSH 新建；插件不会替用户创建会话或切换会话。
- **不越权**：文本只作为用户消息进入会话。会话正忙就按 DSH 原有排队规则处理；会话在等审批时不会替用户点同意。MVP 里以 `/` 开头的内容按普通文本发送，不解析成 DSH 命令。
- **不丢字**：中文输入法组合期间（composition）按 Enter 交给输入法，不发送。快速连按 Enter 不会发两遍。
- **不惊吓**：界面没有标题栏、没有多余按钮、没有确认弹窗。一次热键只出一个窗口（单例）。

## 3. 视觉设计

### 3.1 总原则

沿用 DSH 原版的视觉语气：安静的深/浅中性色背景、细描边、克制的品牌色、系统 UI 字体。小窗是「一个没有标题栏的聊天输入框」，不是通用对话框。亮暗自动跟随 DSH；不单独引入字体、图标库或主题体系。

本方案只引用 DSH 实测存在的主题令牌（`Theme.listTokens`），实现时取它们的当前值，不写死色值：

| 用途 | 令牌 |
| --- | --- |
| 小窗表面 | `--dsw-alias-bg-overlay`（必要时叠 `--dsw-alias-bg-layer-1`） |
| 细描边 / 聚焦描边 | `--dsw-alias-border-l1` → `--dsw-alias-brand-primary` |
| 主文字 / 占位与辅助行 | `--dsw-alias-label-primary` / `--dsw-alias-label-secondary` |
| 错误与重试 | `--dsw-alias-state-error-primary` |

### 3.1.1 审美参考（来自桌面上的设计 Skills 清单）

已读一份设计 Skills 清单（本地文本文件）：它列的是 10 个设计 Skills，不是 UI 组件库。本插件不安装、不依赖它们，只吸收其中适合这个系统级小窗的原则：

- **Hallmark**：反「AI 味」和模板化。小窗不堆叠渐变、发光、玻璃拟态、巨大圆角或装饰性标题。
- **UI/UX Pro Max**：配色、字体、间距与交互状态成套决定；亮暗、聚焦、错误、禁用都要有明确规范。
- **Taste Skill**：先定艺术方向再写界面——这里是「安静、精确、像系统自带」的键盘工具。
- **Jakub's Skills**：打磨字体、间距、阴影与微交互；动效短、轻、可关闭。
- **Scroll World / Frontend Slides / Diagram Design / Archify / AI Website Cloner / Google Stitch Skills**：面向长页面、演示、图表、复刻和设计系统提取，与本小窗无直接关系，不纳入 MVP。

落到本插件的视觉纪律：只用 DSH 主题令牌；一屏只做「输入 + 目标/键盘提示」两件事；所有颜色、圆角、阴影有理由；状态变化靠描边、文案和短动效，不靠装饰。参考的是原则，不引入外部依赖或额外字体。

### 3.2 尺寸与线框

- 窗口宽固定 **460 px**；单行时总高约 **66 px**，随输入最多长到约 **220 px**。
- 圆角 **16 px**，1 px 细边，无边框、透明窗口底层；柔和投影（类似 `0 12px 40px rgb(0 0 0 / .18)`，亮色可减轻）。
- 内边距：左右 16 px，上 14 px，下 10 px。
- 正文 **16 px / 24 px** 行高；占位文字「问 DSH 任何事…」用次级文字色。
- 底部辅助行 **12 px / 18 px**，与正文间距 6 px：左侧目标，右侧键帽提示。键帽是 1 px 细边的小圆角块（`Enter`、`Esc`），11 px，不抢眼。
- 左侧一个小尺寸 DSH/鲸鱼标识（可选，16 px）；不加大标题、不加按钮栏、不加头像。

```
┌────────────────────────────────────────────────┐
│  [标识]  问 DSH 任何事…                          │  ← 16px 正文，输入框自动聚焦
│                                                │
│  发送到 · 设计 DSH 快捷唤醒         Enter 发送  Esc │  ← 12px 辅助行
└────────────────────────────────────────────────┘
```

聚焦时描边转 `brand-primary` 的轻量提示；其余状态描边保持 `border-l1`。

没有活跃会话时，底部左侧变为引导「没有可发送的会话 · 去 DSH 新建」，右侧只保留 `Esc`；按 Enter 不发送、不新建，只把焦点移到这个入口并保持草稿。

### 3.3 位置、动效与无障碍

- 位置：鼠标所在显示器的工作区，水平居中，垂直位于工作区上方约 20% 处（固定在屏幕上，不随手拖动）。多显示器、不同 DPI 按 `screen.getCursorScreenPoint()` + `getDisplayNearestPoint()` 计算。
- 窗口：无边框、置顶、不占任务栏；显示时抢一次键盘焦点，隐藏后不再保留任何置顶痕迹。
- 动效：出现 90–120 ms 的淡入 + 4 px 上移；隐藏立即。系统「减少动态效果」开启时不做位移动画。不出现缩放弹簧、模糊转场。
- 无障碍：小窗内输入框有可读标签（`aria-label="问 DSH"`）；结果行用 `aria-live="polite"` 播报「已发送」或错误；Esc 可关闭；辅助行对比度满足正文/提示层级。
- 失焦：点击别处即隐藏并保留草稿，不弹二次确认。

## 4. 技术设计

### 4.1 现状核查（本机安装，只读）

- DSH Desktop 是 Electron 壳；`resources/app.asar/lib/main.js` 的同一入口同时引入 Electron 的 `BrowserWindow`、`Tray`、`before-input-event` 等和 Cordis/DSH Host 运行时（`Context`、`Service`、`@deepseek-ai/dsh-*`）。主进程里**没有**现成的 `globalShortcut` 调用。
- 主进程没有 `utilityProcess` / `fork` 之类的 Host 子进程线索，因此 Host 插件很可能直接跑在 Electron 主进程里，有机会直接 `import('electron')`。**这只是从打包产物推断，必须在 M0 用最小插件实测**。
- 原版有 `shell.overlay` 全页面浮层槽位和完整 `--dsw-alias-*` 主题令牌，但它们属于**主页面**；不能覆盖在其他应用之上。
- 工作区里的 `next-prompt` 是现成的 Host + Client 插件范例（设置页、Remote RPC、`settings.section`），可作为结构参照，但本插件不复用它输入框的 DOM 技巧。

### 4.2 为什么是独立的原生小窗，而不是页面覆盖层

浏览器页面里的按键监听只在 DSH 页面拥有焦点时有效，`shell.overlay` 也只在 DSH 窗口内可见。要满足「任意界面」，必须同时有**系统级热键**和**能在别的应用前显示的顶层窗口**。因此：用 Electron `BrowserWindow` 做置顶无边框小窗，由插件的 Host 部分管理；页面里的 Client 部分只做设置页和上报（活跃会话/主题），不渲染主唤醒界面。

若 M0 证明 Host 拿不到 Electron 能力，则本插件改为「Host 插件 + 随包极薄的原生伴侣进程」（负责热键和小窗），或者向 DSH Desktop 请求主进程扩展点；不会退化成只在 DSH 页内有效的假全局热键。

### 4.3 组件

```
DSH Desktop（Electron 主进程）
└─ dsh-quick-awake · Host（index.js）
   ├─ HotkeyRegistry      globalShortcut 注册 / 冲突提示 / 改键即时生效 / 卸载注销
   ├─ QuickWindow         BrowserWindow 单例、屏幕定位、显隐与失焦、nativeTheme
   │    └─ quick-input.html + css + js
   │         preload.cjs 用 contextBridge 暴露最小 IPC：submit / close / resize / 状态回传
   ├─ TargetResolver      最近活跃会话；无会话时进入「请先去新建」状态，不自动创建
   ├─ MessageSender       以普通用户消息进会话；与主输入框同语义（排队/失败）
   └─ Remote RPC          Client 插件上报当前会话与主题；设置页读写配置
└─ dsh-quick-awake · Client（lib/client.js）
   ├─ settings.section   开关、快捷键录制、行为选项
   └─ 活跃会话/主题上报  订阅 DSH 自身的会话状态，不读别的插件 DOM
```

- 浮窗页面**不加载 DSH 主页面、不是 iframe**；它有自己的最小 HTML/CSS/JS，不引入 React 运行时。`contextIsolation` 开、`nodeIntegration` 关、`sandbox` 保持开启（若 preload 需要例外，M0 评估后降到最小）。
- 主题值由 Client 从 DSH 页面所用的同一套令牌/主题状态上报给 Host，再注入浮窗 CSS 变量；`nativeTheme` 用于没有页面连接时的兜底。不硬编码亮暗色值。
- 热键、窗口、监听、定时器都挂在插件 `ctx.effect` 上：禁用、卸载、改键、DSH 退出都清理；不留下孤儿窗口或全局热键。
- 配置通过插件 `Config`（DSH profile 层）保存，热键/开关即时生效，不手改用户的 `cordis.patch.yml`。

### 4.4 发送与数据

- 提交走 Host 的 DSH 会话服务（实现时核对其「送入用户消息」入口与忙碌时排队行为是否和主输入框一致；M0 要读源码确认，不靠猜测的 API）。不通过模拟键盘、不操作主页面输入框。
- 消息进入会话日志是必然的（这就是 DSH 的记录方式）；浮窗草稿只驻留内存，不写日志、不写历史文件、不上传。插件不保存「发送历史」。
- 一次只允许一次在途发送：提交中禁用 Enter；成功后清空草稿。失败保留原文可重试。
- 没有活跃会话时**不自动新建**、不自动切换会话：小窗保留草稿并引导用户自己到 DSH 新建。「去 DSH 新建」只把主窗口带到前台并停在新建会话入口，由用户自己完成创建；回到小窗再次发送。目标行始终让人看见到底发给谁。

### 4.5 设置页（`settings.section`）

- 「快捷唤醒」开关。
- 快捷键录制：按下组合键即显示；必须是「至少一个修饰键 + 一个主键」，拒绝单键和纯修饰键；保存时先尝试注册，成功才落盘；被别的应用占用时给出明确提示并保留原键。
- 发送后行为：默认「发送后收起」；MVP 不提供「只写入主窗口草稿」的选项，留作后续。
- 订阅状态：Host 未连上（Web 版/插件只装了一半）时说明不可用，不显示死开关。

## 5. 范围与分期

### M0 · 可行性验证（实现第一步）

1. 最小 Host 插件里 `import('electron')` 能拿到 `globalShortcut`、`BrowserWindow`、`screen`、`nativeTheme`。
2. 注册热键 → 弹出无边框置顶小窗 → 聚焦输入 → 中文输入法按 Enter 不误发 → Esc 关闭后焦点回到原应用。
3. 向指定会话/Created 新会话发送一条测试消息，忙碌时排队正确、只出现一次。
4. Client 上报活跃会话与主题的通路可用；卸载后热键和窗口立即消失。

任一项不成立时，先修正架构再铺 UI；M0 结果写回本规格的「决定」段。

### M1 · MVP（Windows）

- 默认热键（`Win+Shift+Z`）与设置页录制/开关；单实例小窗；只向当前活跃会话发送，没有会话时引导用户自行新建；成功/失败/发送中状态；草稿保留；明暗主题；清理与卸载。
- 明确不做：会话切换器、历史记录、附件/拖拽、语音、斜杠命令解析、跨应用搜索、Web 全局热键、macOS/Linux。

### M2 · 之后（另行确认）

- 小窗内切换目标会话（`Ctrl+K` 搜索）；写入主窗口草稿而不发送；页面内降级模式（`shell.overlay`）；跨平台；快捷短语。

## 6. 验收清单（M1）

- [ ] DSH 在前台、最小化、托盘，或浏览器/记事本/终端前台时，按 `Win+Shift+Z` 都在鼠标所在屏幕上方弹出并获得输入焦点，约 ≤150 ms 可见；改键后旧热键立即失效。
- [ ] 小窗不占任务栏、不唤起 DSH 主窗口；Esc 隐藏后焦点回到之前应用，草稿再次唤起仍在。
- [ ] 中文输入法组合中 Enter 只确认候选不发送；组合结束后 Enter 发送；`Shift+Enter` 换行；粘贴多行长文可滚动。
- [ ] 发送的文本出现在小窗底部标明的目标会话，触发正常回复；运行中的会话按原生方式排队；连续按 Enter 不重复发送。
- [ ] 没有活跃会话时显示「没有可发送的会话 · 去 DSH 新建」；按 Enter 不发送、不新建，草稿保留；用户自己在 DSH 新建会话后，再次热键发送成功。
- [ ] 设置页能开关、改键；键被占用时提示并保留旧键；禁用/卸载插件后热键、窗口、监听全部消失。
- [ ] 亮暗主题切换后小窗跟着变；失败时保留文本并能重试；不写草稿到磁盘、不留发送历史。

## 7. 风险与未决问题

| 风险/问题 | 现状与应对 |
| --- | --- |
| Host 是否能直接用 Electron 模块 | 仅为打包产物推断；M0 第一项验证。不成立则用随包原生伴侣或请求 Desktop 扩展点 |
| 向会话送入消息的正确入口与排队语义 | 需在 M0 读 DSH 会话服务源码并用真实会话验证；禁止模拟键盘或绕过审批 |
| 全局热键冲突 | 默认三键组合；保存前试注册，失败可见提示、旧键保留、可改键 |
| `Win+Z` 不可用 | 2026-12-25 用 `RegisterHotKey` 实测：`Win+Z` 失败（Win32 error 1409，已被注册）；`Win+Shift+Z`、`Win+Alt+Z`、`Win+Ctrl+Z` 可注册。默认改为 `Win+Shift+Z`；不用低级键盘钩子硬抢系统键 |
| 焦点归还 | Electron 只保证自己窗口；Windows 通常关闭后回到原窗口，但需实机验证。不保证时在 M0 评估原生 API 或明示限制 |
| 多显示器/DPI、全屏应用 | 鼠标所在屏 + 工作区定位；全屏独占应用下可能不可见，记入已知限制，不为此加钩子 |
| 多 DSH 实例 | 以 Desktop 单实例的注册为准；后启动者注册失败时提示，不共享热键、不双发 |
| 主题精确同步 | 由 Client 上报 DSH 当前令牌值；拿不到时 `nativeTheme` 兜底 |

**本轮已按反馈确定**：① Enter 直接发送并在运行中排队（不是只写主窗口草稿）；② 只发送到当前活跃会话，没有会话时由用户自己去新建（不自动新建）；③ Windows 优先；④ 审美参考为桌面清单中的设计 Skills（§3.1.1），不引入组件库或外部依赖。

**唯一待确认**：默认热键改用 `Win+Shift+Z`。`Win+Z` 在本机实测被系统占用，无法注册为全局热键；若坚持必须是 `Win+Z`，只能借助低级键盘钩子抢在系统之前拦截，会与 Windows 11 的窗口布局快捷键冲突、可能被安全软件拦截，不建议。备选：`Win+Alt+Z`、`Win+Ctrl+Z`。

## 8. 决定记录

- 2026-12-25：按反馈，目标策略从「无会话则新建」改为「由用户自己新建」；快捷键首选 `Win+Z`，实测不可注册后改为最接近的可用替代 `Win+Shift+Z`（待用户确认）；审美基准补充桌面设计 Skills 清单中的原则。

## 9. 实现决定与验证记录（2026-12-25）

**M0 实测推翻了「纯插件直接弹 Electron 窗口」的假设。** 在 Desktop `0.3.0-rc.5` 上安装最小 Host 探测，读到的 `process.type` 为 `null`、`import('electron')` 返回 npm 包路径而不是原生 API，Host 实际运行在独立的 Node 进程（`dsh-desktop-host`，不是 Electron 主进程）。因此按 §4.2 的备选路线实现为 **Host 插件 + 随包极薄的 WinForms 原生伴侣**：

- `index.js` 仍是全部业务：配置、热键期望状态、活跃会话、主题令牌、`sessionController.prompt` 提交与清理。它启动 `bin/QuickAwakeHelper.exe`（约 33 KB，由 Windows 自带的 .NET Framework `csc.exe` 编译 `native/QuickAwakeHelper.cs` 得到）。两者通过 `127.0.0.1` 随机端口 + 每次启动随机 token 的一条连接通信；伴侣不访问会话、不保存用户文字。
- 伴侣负责 `RegisterHotKey`、置顶无边框小窗、Enter/Shift+Enter/Esc/IME 保护、已发送/失败重试界面、打开 DSH 主窗口（按 Host 的父进程 PID 找主窗口并前置）。无会话时显示「没有可发送的会话 · 去 DSH 新建」，按 Enter 高亮入口、再按一次（或点击）才唤出 DSH 主窗口；不自动新建。
- Client 半不渲染主唤醒界面：在 `conversation.input.overlay` 里放一个无视觉 Reporter，用插槽的 `sessionId`（当前页面正在查看的会话）与 `useSessions` 的标题/目录名上报；主题令牌通过组件自带的隐藏 `<span>` 解析为 `rgb()/rgba()`（WinForms 可直接解析）后上报。`settings.section` 提供开关、快捷键录制、保存前注册校验（失败恢复旧键）、恢复默认值。
- 发送走 `sessionController.prompt({ requestId, sessionId, mode: 'queue', content: [{ type: 'text', text }] })`，不模拟键盘、不操作主页面输入框；`/` 开头按普通文本发送。

**DSH Desktop 启动图缓存**：主进程 `dsh-desktop:boot` 返回启动时算好并缓存的一份 `injections`，运行期间不刷新。因此**首次安装含 Client 半的插件后必须重启 DSH**，页面端 Reporter 与设置页才会加载（Host 与伴侣立即生效）。这是当前 DSH 壳的行为；已在规格与 README 中写明。

**已验证**（在本机真实运行）：

- 伴侣被 Host 启动并连上，`Win+Shift+Z` 注册成功（`RegisterHotKey` 之前独立实测 `Win+Z` 失败 1409，其他候选可用）。
- 小窗 460×79（激活模式）真实绘制，含占位「问 DSH 任何事…」、目标「发送到 · 快捷唤醒测试」、Enter 发送与 Esc 键帽；无会话时显示「没有可发送的会话 · 去 DSH 新建」。截图见 `quick-awake/docs/assets/`。
- 用测试会话（`session-37bc0cf7-04e3-4423-a7de-1edf6d38d8f9`）经窗口输入 + Enter 提交，窗口变为 460×45 的「✓ 已发送 · 快捷唤醒测试」，并在该会话的投影缓存/日志里找到了测试文字，确认消息确实被 DSH 接收并落盘。
- 共享纯逻辑单元测试 7/7 通过（快捷键规范化/拒绝、键盘事件解析、volatile 设置读取、主题令牌白名单）。
- **未验证（需 DSH 重启后）**：页面端 Client 插件加载（本次运行期间主进程启动图缓存导致 116 项不含插件，重启后应为 117 项）、设置页的实际交互、真实物理按键触发全局热键（CUA 的 `systemInput` 在本会话为 false，本机通过向自建伴侣窗口投递 `WM_HOTKEY` 验证了热键处理链路；物理按键与 `RegisterHotKey` 成功结果预期等价但未经手动敲键确认）。
- 开发期的临时代码（诊断写文件、按文件注入测试会话、辅助脚本）已在上述验证后从生产 Host 中移除；测试会话是本次验证留下的数据。

### 重启后的验收补记（2026-12-25）

用户完全退出并重新打开 DSH Desktop 后完成页面端验收。启动图 117 项、包含 `dsh-quick-awake`，设置列表出现「快捷唤醒」。验收中发现并修复三处问题：

1. **RPC 通道必须是绝对通道**。`dsh-client-connection` 的 `assertTarget` 要求通道匹配 `/^\/[A-Za-z0-9._~-]+$/`；原值 `'quick-awake'` 缺前导斜杠，调用在客户端同步抛错，Client 半把 `getState` 失败误显示为「当前运行方式不支持全局快捷键」。改为 `'/quick-awake'` 后 `getState`、`reportActive` 全部到达 Host；新增单测锁定通道/端点格式。
2. **主题令牌不在 `:root` 上**，而在应用容器里。Reporter 改为在挂载点真实元素上以 `var(--token, rgb(1,2,3))` 继承解析，未命中不收录。浅色 DSH 下实测取到 `rgb(233,236,242)` 等并正确画出浅色小窗（`docs/assets/active-light.png`）。
3. **`title` 投影的 Client 视图是 `string | null`**，不是 `{ title }` 对象；修正后上报真实标题「DSH 全局快捷唤醒插件实现」。没有标题的会话不再拿目录名冒充，上报空串，由伴侣显示「发送到 · 当前会话」。

实际验证：设置页显示开关为开、状态「当前生效：Win + Shift + Z」、按钮可用；用「新会话」创建空白会话（`session-af0ed2d7-4e83-422d-927e-87d25c98b5eb`），真实 Reporter 上报其为 active 后，小窗显示「发送到 · 当前会话」；经窗口输入并 Enter 发送 ASCII 测试消息，空白会话立即收到并回复 `OK`，DSH 自动生成标题「OK End-to-End Awake Test」，Reporter 跟随标题更新并继续上报；小窗尺寸由 460×79 变为 460×45 显示「✓ 已发送」。文本在该会话 `projcache` 中查到。最终合并单元测试 8/8 通过。

健壮性补充：Host 重载（禁用再启用）会清空 active，而 Reporter 对相同 payload 不重发，导致重载后小窗显示无会话直到切换会话。为此 Tracker 增加 3 秒心跳：有已挂载会话时重发当前上报（无会话时不发）。实测重载后无需切换会话，小窗自动恢复显示「发送到 · DSH 全局快捷唤醒插件实现」。

仍未由人手在物理键盘上实际敲击验证（本会话 CUA `systemInput=false`）：物理按键到 `WM_HOTKEY` 的链路由「RegisterHotKey 成功 + 外部再注册返回 1409 + 向窗口投递 WM_HOTKEY 可唤起」间接验证。IME 组合 Enter 不误发、Shift+Enter 换行、Esc 保留草稿为代码审查级验证，未逐项自动化。

验证留下两个测试会话供用户归档：`session-37bc0cf7-04e3-4423-a7de-1edf6d38d8f9`（「快捷唤醒测试」，首个受测会话）与 `session-af0ed2d7-4e83-422d-927e-87d25c98b5eb`（「OK End-to-End Awake Test」，重启后验收会话）。生产 Host 中所有临时日志与开发钩子均已移除，最终单测 8/8、Host 语法检查通过。

## 10. 迭代 v2：会话选择、新建会话与简短回复（2026-12-25）

用户反馈「现在这个选不了会话」，要求：小窗增加选择会话的选项与新建会话按钮；发送之后回复也在这个小窗显示，在小窗**向上**拓展出一块回复框（尺寸由实现决定），回复尽可能简短。

**交互决定**

- 小窗基础高度从 79 改为 105px（仍 460 宽）：输入区下面一行是目标胶囊「发送到 · 会话名 ▾」（无目标时「选择会话 ▾」/不可用时提示不可用）与右侧的「＋ 新建会话」按钮，下一行是 `Shift+Enter 换行` 与 `Enter 发送 Esc`。目标胶囊点击（或没有目标时按 Enter）向下展开会话选择器：最近 20 个会话、同时显示 7 行，滚轮/↑↓/PageUp/PageDown 移动、Enter 选择、Esc 只关列表；当前查看的会话标「当前」，目标标「已选」，运行中的会话带品牌色圆点。选别的会话 → 目标固定（`pinned`），主界面切会话不覆盖；点回当前查看的会话 → 恢复跟随。
- 发送后不再进入“已发送后 1.2s 自动隐藏”。窗口在输入区上方**向上**长出一块圆角「DSH 回复」卡片（回复最多显示 4 行、超出省略；输入区屏幕位置保持不动），先「正在思考…」，之后显示该轮最新的助手文字回复；窗口保持可见直到 Esc/失焦。隐藏时回复仍由 Host 保存，下次唤起仍在；切换/新建会话或再次发送会清空并取消旧等待。实测高度：基础 460×105，两行中文回复 460×222，选择器打开 460×337。
- 「＋ 新建会话」由 Host 调 `sessionController.create({ cwd })`：cwd 取当前查看会话所在目录（再退回目标/列表），实测新会话落在 `--D-ProgramFiles-DSH-plugin--` 工作区，成为固定目标并显示「发送到 · 新会话 ▾」；发送后 DSH 自动生成标题，Reporter/刷新会更新小窗目标名（例如新会话被自动命名为「简短自我介绍请求」）。
- 目标会话与页面查看会话拆成两个状态：`viewing`（Reporter 心跳，含主题 tokens）与 `target`（发送目标，默认跟随 viewing；手动选择/新建后 `pinned`）。心跳只更新 viewing/标题/tokens，不覆盖手动目标。

**回复与简短**

- Host 发送前读 `sessionController.state({sessionId}, signal).cursor` 记作 `afterSeq`；`prompt({...,mode:'queue', content:[{type:'text', text: outgoing}]})` 接受后清除旧回复并启动 `watchReply`：循环 `sessionController.wait({ sessionId, afterSeq, maxMessages: 4, timeoutMs: 20000 }, signal)`（最多 60 片，约 20 分钟）。`timeout` 继续等；`idle` 时取 `output.records`（最新优先的 `assistant/message`）中第一个有可见文字的记录，用 `extractAssistantReply` 把 `data.message.content` 中 `type:'text'` 的块拼接（忽略 reasoning/tool-call）；`input-required` 显示需到 DSH 确认；空闲但暂无新文字时短暂重试 3 次（450ms）再显示“没有收到文字回复”。空等、切换、新建、再次发送、宿主销毁都通过 AbortController/epoch 终止旧等待。
- 简短策略：`composePromptText` 在普通用户文本末尾附加 `（小窗速答：请尽量简短，不超过 60 字。）`；以 `/` 开头的命令原样发送。`normalizeReplyText` 规整换行并封顶 600 字，伴侣回复框再限制 4 行。实测两问 `What is 2+2?`→`4`、`17 * 23`→`391`，以及中文新会话回复为两行自称介绍；测试会话投影缓存中确认有「小窗速答」提示与两条提问文字。

**实现中发现并修复**

- 伴侣进程（.NET Framework winexe 宿主）里 `JavaScriptSerializer` 把嵌套 JSON 数组反序列化为 **`System.Collections.ArrayList`**，不是 `object[]`（PowerShell 宿主里才是 object[]）。最初 `rawSessions is object[]` 恒为假，选择器只显示本地合成的当前会话一行；改为遍历 `IEnumerable`（排除 string）后，7 行可见、共 20 个会话正确显示。已写入 README 开发提示。
- 回复卡片高度会改变窗口大小；`Relayout(keepBottom)` 在回复卡片出现/消失时保持窗口底边位置不变（输入区屏幕位置不动），选择器展开时保持顶边并在必要时按工作区夹取。`ShowQuick` 以基础区锚点定位，使带回复时窗口顶部向上让出空间且不出屏。
- `setReplyFor` 在回复结束后异步 `refreshSessions()`，以取回 DSH 自动生成的会话标题。

**验证**

- 基础 460×105，点击目标胶囊 → 460×337 展开选择器（7 行可见、当前项带圆点并标「已选 · 当前」）。点选 `OK End-to-End Awake Test` 后目标条显示该会话，而主界面页面仍停留在当前会话（证实固定目标独立于 viewing）。
- 经小窗发 `What is 2+2? Reply with the number only.` 到选中的固定目标：约 0.9s 后截图为 460×198，回复卡片显示「DSH 回复」`4`；第二问 `17 * 23` 的回复 `391`，目标标题随 DSH 自动改名更新。两问答案均正确且简短。
- 点「＋ 新建会话」→ 窗口从 198 收回到 105，目标显示「发送到 · 新会话 ▾」，`~/.dsh/sessions/--D-ProgramFiles-DSH-plugin--/session-1c1c7eeb-fa72-434a-a5a6-a2eed306b305` 出现；中文提问收到两行简短回复，窗口 460×222。选择器后来显示它已被 DSH 命名为「简短自我介绍请求」。
- UI 内部交互通过 Win32 窗口消息点击/设文本/Enter/方向键与 Esc 验证（CUA 对伴侣 app 的授权早前超时，继续不重试）；Escape 已实测从选择器/窗口隐藏（`visible=False`）；物理键盘仍未由人手敲击验证；`Shift+Enter`、滚轮、IME、超时/审批路径属代码审查级未逐条实测。
- 最终清理：删除临时驱动/探测脚本与 Host/伴侣中的临时日志（日志曾用于定位 ArrayList 问题）；`scripts/` 只保留 `build-client.mjs`、`build-helper.ps1`、`dev-screenshot.ps1`。最终单测 11/11 通过（新增 prompt 速答包装、回复提取、规范化 3 项），Host `--check` 通过，伴侣 csc 编译通过（40960 字节）。本次未改 Client bundle（仍用之前的 lib/client.js），无需重启 DSH。
- 验证新建的测试会话供用户归档：`session-1c1c7eeb-fa72-434a-a5a6-a2eed306b305`（「简短自我介绍请求」），以及被追加问答的 `session-af0ed2d7-…`（当时名「Awake End-to-End Test and Quick Math」）；更早的测试会话同上。验证结束时已在小窗选回当前查看的会话并 Esc 隐藏，目标恢复默认跟随。

## 11. 迭代 v3：胶囊对齐、顶部常驻、↑/× 与默认参数设置（2026-12-25）

用户新增要求（附截图）：下拉框要与「发送到」选项对齐而不是与整个窗口对齐；悬浮窗新建的会话默认「聊天模式」、模型默认、思考方式 low，且这些设置项与快捷键设置全部放到设置页；窗口默认常驻在页面最上方；输入框右边加发送键（↑）和关闭按钮（×），文本为空时发送键呈暗色。

**设计决定与实现**

- **选择器对齐**：把目标胶囊 / 新建按钮的矩形改由 `Relayout` 统一计算（新建按钮固定宽 `Px(96)`；`newRect` 靠右，`targetRect` 为剩余宽度），`pickerRect = (targetRect.Left, cursorY+6, targetRect.Width, listH)`。实测选择器左右边界与胶囊一致：左 16px、宽 324px（此前为左 12、宽 436），「＋ 新建会话」在外部右侧；选择器仍 460×337、7 行可见。
- **顶部常驻**：Program 在 `bridge.Connect()` 后 `form.BeginInvoke(ShowInitial)`，`ShowInitial → ShowQuick(false)` 自动 `Show()`、`TopMost=true` 但不抢焦点；主屏工作区 `Screen.PrimaryScreen.WorkingArea` 顶部居中 `x=(Width-460)/2, y=area.Top`（1920 宽屏实测 `(730,0)`）。删除了 `Deactivate` 自动隐藏。`ShowQuick(true)`（热键）才 `Activate()/BringToFront()/input.Focus()`。`×` 与 `Esc` 都是 `HideQuick()`（隐藏悬浮窗，不删除 DSH 会话），热键可再唤起并保留回复；`Esc` 打开选择器时仍先只关列表。
- **↑ / × 按钮**：输入框宽度改为 `460-32-(27*2+6+8)=358px`，右侧两个 27px 圆钮：`sendRect`（左）与 `closeRect`（右），底部对齐输入区。`DrawInputButtons` 自绘：`SendButtonActive()` 为 `mode==Input && available && input.Text.Trim()!=""`；激活时品牌色填充 + 对比色箭头（按品牌亮度选白/深色），空文本、发送中或不可用时为暗灰淡底 + 灰色箭头（实测空文本为淡灰圆、输入中文后变深色圆白箭头，发送后又回暗）；`×` 为淡色圆 + 灰叉。点击：`FormMouseDown` 命中 `sendRect → OnSendButton()`（无目标先开选择器，否则 `Submit()`），命中 `closeRect → HideQuick()`；鼠标悬停手形只在 ↑ 激活或 × 上出现。底部提示行去掉旧 Enter/Esc keycap，改为 `Enter 发送 · Shift+Enter 换行` / `Enter 打开会话列表`。
- **回复展开方向（因顶边固定而调整）**：窗口顶边钉在屏幕顶部后不能再向上越出屏幕。`Relayout` 移除 `keepBottom` 顶边回退逻辑，只保留 `ClampToScreen()`；回复出现时窗口从顶边向下长高，输入区随之下移让位，卡片仍在输入区上方（「DSH 回复」在窗口最上）。实测点 ↑ 后由 460×105 变 460×222、仍在 `(730,0)`；正文「我是 DeepSeek，由深度求索打造的 AI 助手，随时为你解答问题。」（两行），目标标题随后自动更新。
- **默认参数与设置页**：
  - `Config` 新增 volatile 字段 `agentPreset`（默认 `'chat'`）、`model`（默认 `''` = 跟随 DSH 默认模型）、`reasoningEffort`（默认 `'low'`）；`settingsOf` 加同名 getter（`agentPreset` 空白回退 chat；`reasoningEffort` 显式空串保留为「不指定」）。新增 `DEFAULT_AGENT_PRESET='chat'`、`DEFAULT_MODEL_KEY=''`、`DEFAULT_REASONING_EFFORT='low'` 并加单测。
  - Host `inject` 增补 `modelController`、`agentPresets`、`agentDefaultModel`、`agents`（Cordis 未声明 inject 时访问 `ctx.<service>` 会报 `cannot get property … without inject`，已实测并修正）。
  - `buildOptions()` 并行读 `agentPresets.list()` 与 `modelController.catalog()`：预设列表（标准/聊天/PTC/极简/创造 + 自定义 programming/redteam），模型选项（key `provider::model`、provider 名、各模型 `reasoning.efforts`、默认 effort），默认模型 `catalog.default`。快照 `options` 带 loaded/presets/models/defaultModel；Host 在 start、hello、GET_STATE 未加载时触发，设置页在 `options.loaded` 前每 500ms 轮询。保存通过 `APPLY`：先校验 `agentPreset/model/reasoningEffort`（`quick-awake/invalid-option`），再像原来一样注册快捷键；客户端 `applyOps` 写 5 个字段，reset 同样 apply 默认并 unset 5 个字段。
  - `newSession()`：等待 options（最多 2.5s）；可用预设不含所配预设时回退 `chat`；请求 `sessionController.create({ cwd?, agentPreset })`。随后取 `ctx.agents.get(sessionId)`，若 `agent.model.select` 存在则构造 `{ provider, model }`（配置了模型用选项里的 provider/model，否则取 `agentDefaultModel.currentSelection()` 的 provider/model；`model` 配置为 `''` = 默认）并加 `reasoningEffort`（配置为空则省略）。若所选模型不支持所配 effort，退回该模型 `defaultEffort` 并记警告；模型无 reasoning 档位则省略 effort。**明确不调用 `sessionController.selectModel`**：其实现 `void agentDefaultModel.saveSelection(selected)` 会把选择写回全局默认；`agent.model.select()` 只向该会话追加 `model/selection` 事件，保持全局默认与已有会话不变。
  - 设置页（`SettingsSection.tsx` + `locales.ts`）：启用开关、快捷键录制保留；其后新增「悬浮窗新建会话的默认设置」区块与三个原生 `<select>`：会话模式（内置名按语言本地化）、模型（首项「默认 · DeepSeek-V4.1-Flash」+ 按 provider 列出的全部可选模型）、思考方式（首项「默认（不指定）」+ 当前有效模型支持的档位，默认 Low）。模型/预设 choices 在 options 未加载时用兜底列表/当前值，加载后自动更新。切换模型时若当前 effort 不被支持则重置为空串；保存失败映射 invalid-option 文案。`lib/client.js` 重建为 28,395 字节，当前运行页面经 HMR 即显示新控件。
- **配置落盘/恢复**：UI 实测把思考方式 Low→High，保存（按钮短暂变「正在保存…」，约 4 秒后绿色「设置已保存并立即生效。」）；`~/.dsh/profiles/desktop/cordis.patch.yml` 的 `quick-awake.config` 写入 `enabled: true, shortcut: Win+Shift+Z, agentPreset: chat, model: "", reasoningEffort: low`（最终值；中间曾为 high）。随后把该下拉改回 Low 并保存，配置回到 `reasoningEffort: low`。相同文件上方的 DSH 默认模型仍为 `provider: deepseek-official / model: deepseek-flash / reasoningEffort: low`，未被本插件改动。

**实测证据**

- 启用新版本后未按 hotkey 直接截图：`visible=True, size=460x105, at=730,0`（自动常驻）。空文本截图中 ↑ 为淡灰圆；向输入框写入「你好，请用一句话介绍你自己。」后截图中 ↑ 变深色亮底白箭头、× 仍淡灰。
- 打开选择器（460×337）截图：下拉框左右边界与「发送到 · DSH 全局快捷唤醒插件开发 ▾」胶囊一致；WScript `AppActivate(8128)` 把 DSH 主窗口带到前台 0.9s 后仍 `visible=True, 460x337, at=730,0`（失焦不隐藏）。`Esc` 关闭选择器后回到 460×105 仍可见。
- 文本保留时点「＋ 新建会话」→ 创建 `session-7dd378ed-97a4-444b-b25f-7fb70796ae44`（落在 `--D-ProgramFiles-DSH-plugin--` 工作区），目标显示「发送到 · 新会话 ▾」，窗口 460×105。其 `session_projcache` 显示 `"agentPreset":{"val":"chat"}` 与 `"modelSelection":{"val":{"pending":{"provider":"deepseek-official","model":"deepseek-flash","reasoningEffort":"low"}}}`：**聊天模式 + 默认模型 + 思考 low** 全部落实。目标标题随后自动变为「你好自我介绍」。
- 点 ↑（398,30）→ 窗口 460×222 位于 `(730,0)`，顶部回复卡显示两行自我介绍；发送键回暗、输入区清空且下移。点 ×（430,144）→ `visible=False`；发 `WM_HOTKEY` → `visible=True, 460x222, at=730,0`（回复保留）。
- 设置页由 CUA 在 DSH 主窗口打开（左下头像 → 设置 → 快捷唤醒），截图确认新增三项：会话模式=聊天模式、模型=默认 · DeepSeek-V4.1-Flash、思考方式=Low；随后将思考方式改 High 并保存，再点小窗「＋ 新建会话」得到 `session-711d7924-85ab-4372-802e-d268c375d32b`，投影 `agentPreset: chat`、`reasoningEffort: "high"`（模型 deepseek-flash）——设置页默认值生效。再在设置页把 High 改回 Low 保存（绿色保存提示、配置最终值见上），并在选择器点回「DSH 全局快捷唤醒插件开发」（当前行，第 3 行）恢复跟随；最终小窗 460×105 可见、目标为当前会话。运行中的设置弹窗已关闭。
- 静态检查：`test/shared.test.mjs` **12/12 pass**（新增 settingsOf 默认/覆盖/空串语义 1 项），`node --check index.js` 退出码 0；伴侣 `csc` 临时与正式编译均成功（成品 41,984 字节）；Host 启动、HELLO、新建/发送/回复链路均实跑通过。插件最终启用（PID 22384 的伴侣为最终二进制，窗口可见于 `(730,0)`）。
- 验证期间创建的测试会话（均在工作区 DSH-plugin）：`session-7dd378ed-97a4-444b-b25f-7fb70796ae44`（「你好自我介绍」，含一次提问与两行回复）、`session-711d7924-85ab-4372-802e-d268c375d32b`（High 测试用，无消息；标题仍为「新会话」）；之前 v2 的测试会话仍在，均可归档。

**已知限制 / 未逐项实测**

- 设置页的模型下拉只验证了「默认」项与它在重载/保存后保持；改用自定义模型、非法组合拒绝提示未在 UI 点击验证（Host 校验与回退逻辑为代码审查级）。思考方式档位随模型联动、以及「默认（不指定）」空串路径未在 UI 逐项点击。
- 窗口固定主屏；回复出现时输入区会下移（顶边固定），不再保持输入区屏幕位置不变——这是「常驻最上方」与「回复在输入区上方」的必然取舍（屏幕上边缘无法再向上扩展）。
- 物理键盘（真实热键、Shift+Enter、鼠标滚轮、IME 组合）仍非人手测试；本轮窗口按钮用 `PostMessage` 驱动点击/文本/按键，设置页用 CUA 真实点击与键盘操作完成。
- `Shift+Enter`、滚轮、审批/超时等沿用 v2 代码路径，v3 未回归专门测试。设置保存的 UI 反馈约 4 秒（期间按钮禁用并显示「正在保存…」），功能最终成功。

## 12. 迭代 v4：鼠标拖动与上次对话 Token（2026-12-25）

用户要求：给对话框再加一个可用鼠标移动位置的功能，以及自动显示上一次对话消耗了多少 token。

**鼠标拖动（伴侣）**

- 可拖动区域：Form 上所有**未被交互控件覆盖**的区域——底部提示行（含右端六点把手）、回复卡片、错误行文本、窗口空白边距；输入框（子 TextBox）内仍是文本选择，不触发拖动。提示行右端新画 2 列 × 3 行的六点 `DrawDragGrip`；在这些非交互区域悬停时光标变为 `Cursors.SizeAll`（可点击控件仍为 Hand，选择器打开时空白处为 Default）。
- `FormMouseDown` 在 picker 打开时仍先「点空白关闭选择器」；随后落空即开始拖动：`dragging=true; dragStartScreen=PointToScreen(e.Location); dragStartLocation=Location; Capture=true`。`FormMouseMove` 在 `dragging` 时计算 `screen=PointToScreen(e.Location); nx/ny = dragStartLocation + (screen - dragStartScreen)`，更新 `Location`、置 `userPositioned=true`、`ClampToScreen()`；`MouseUp` 结束并释放捕获，`MouseCaptureChanged` 兜底清标志。
- `ShowQuick`：`userPositioned` 为真时只 `ClampToScreen()`，不再回主屏顶部居中——`×`/Esc 隐藏后热键再唤起、回复/选择器改变高度都保留拖动后的位置；否则保持主屏顶部居中。位置只存在伴侣内存，伴侣/DSH 重启后回到顶部居中。窗口始终整体夹在主屏工作区内。
- 拖动不改变尺寸：460×198（带一行回复）与 460×430（回复+选择器）均按原布局。

**上次对话 Token（Host + 伴侣）**

- 数据调研：会话投影 `tokenUsage` 内部状态含 `{totals,last:{turn,step,buckets}}`，但对外 wire 视图只有 `totals`（`projections()`/`list()` 实测均仅四桶 totals）；`sessionController.wait()` 的 assistant 记录带 `usage {inputTokens,outputTokens,cacheReadTokens,cacheWriteTokens,totalTokens}` 与 `turn/step`，而新接口 `sessionController.events(request, signal)` 可非阻塞读取最近事件（`SessionEventsPage { records, hasMore, cursor }`）。因此「上一次对话」通过最新 turn 的 `assistant/message` usage 求和计算，不依赖内部状态文件。
- `src/shared.mjs` 新增 `extractLastTurnUsage(records)`：遍历 `record.event.type === 'assistant/message'` 且 `data.turn` 为数字、`data.usage` 为对象的记录；取最大 turn；对该 turn 全部 usage 的四桶求和（`inputTokens` = 未缓存输入，`outputTokens`、`cacheReadTokens`、`cacheWriteTokens`；`usageCount` 对非数/负值按 0）。返回 `{ turn, steps, tokens, input, output, cacheRead, cacheWrite }`；无 usage 记录返回 null。单测新增 1 项（共 13 项）。
- Host `refreshUsage(force=false)`：取 `target.sessionId`；空目标则清 usage（若曾非空则 pushState）；同目标 1.2 秒节流（force 绕过）；`usageSeq` 序号 + 目标一致性检查丢弃过期结果；调用 `sessionController.events({ address:{kind:'session',sessionId}, maxMessages:200 }, AbortSignal.timeout(4000))` → `extractLastTurnUsage(page.records)` → `this.usage = summary ? { ...summary, sessionId } : null` → pushState；失败只 `log('warn')`。快照 `usage` 仅当 `usage.sessionId === target.sessionId` 时下发（目标切换瞬间自动不显示旧值）。
- 触发：`refreshSessions()` 成功后 `void refreshUsage()`（start/hello/小窗显示/选择器刷新/发送后/回复后等）；`selectSession`、`newSession` 后强制刷新；`REPORT_ACTIVE` 改变目标时（比较 previousTargetId）强制刷新；`setReplyFor` 非 thinking 时 `refreshUsage(true)`（保证新回复的用量在完成时刷新，即使此前 1.2s 内刚查过）。`submitText` 成功/思考中保留上一次已完成的「上次对话」数值直到新回复完成更新。
- 伴侣：新字段 `long usageTokens = -1`；`ApplyState` 读 `state["usage"]["tokens"]`（`Convert.ToInt64`，缺失/异常为 -1）。`DrawControlsRow` 在提示行右端先画六点把手（最右），其左为 `上次对话 · {N0} tokens`（`InvariantCulture` 千分位），再左为原提示文本（可用宽度扣除用量与把手；数字很大时提示文本用省略号截短）。无 usage 时不画这段文字。该行高度不变，窗口基础仍 460×105；回复出现只按原回复卡片规则加高（该目标一行回复实测 198）。

**实测**

- v4 启用（伴侣 43,520 字节，PID 11528）后不按热键截图：`visible=True, 460x105, at=(730,0)`；提示行右侧显示 `上次对话 · 22,076,734 tokens`（当前正在运行的会话/ turn 已落盘累计，随轮次增长，后又见 23,909,192）与六点把手。目标条仍「发送到 · DSH 全局快捷唤醒插件开发」。
- 打开选择器（460×337，仍与胶囊对齐），选安静的测试会话「你好自我介绍」（`session-7dd378ed-…`）：提示行显示 **`上次对话 · 499 tokens`**——与早先 `wait` 探针该会话唯一 assistant 消息 `usage {inputTokens:460, outputTokens:39, totalTokens:499}` 一致。
- 用 `_drive-v4.ps1` 输入 `1+1=? Reply with the number only.` 并点 ↑：约 6 秒后窗口 460×198（仍 `(730,0)`），回复卡「DSH 回复」显示 `2`，提示行自动变为 **`上次对话 · 570 tokens`**，且目标标题更新为「简单自我介绍与数学问答」。同期会话 projcache 的 `tokenUsage.last = {turn:2, step:1, buckets:{uncachedInputTokens:170, outputTokens:16, cacheReadTokens:384, cacheWriteTokens:0}}`，四桶合计 570，与显示一致（该会话累计 totals 变为 uncached 630 / output 55 / cacheRead 384 / cacheWrite 0）。
- 真实鼠标拖拽（`SetCursorPos` + `mouse_event` 左键按下/分段移动/抬起，`_drive-v4.ps1 -Op realdrag`）：在回复卡片内 `(200,80)` 按住拖到 `(320,230)` → 窗口从 `(730,0)` 移到 **`(850,150)`**（460×198 不变）。`Esc` 隐藏（`visible=False`，位置记录仍 850,150），`WM_HOTKEY` 唤起后 **`visible=True, 460x198, at=(850,150)`**——拖动位置在隐藏/再唤起间保留。再从底部提示行 `(100,188)` 拖到 `(-20,38)` → 回到 **`(730,0)`**，证实提示行也是拖动区且尺寸不变。交互按钮点击（↑ 等）没有误触发拖动。
- 拖回后打开选择器（回复态，窗口 460×430，位于 730,0），当前查看行是第 2 行「• DSH 全局快捷唤醒插件开发（当前）」；点击后窗口回到 460×105 at `(730,0)`、目标恢复跟随当前会话、回复清空、用量刷新。最终态：插件启用，伴侣 PID 11528，窗口可见 `(730,0)`（userPositioned=true，同默认位置），目标跟随当前查看。
- 静态：`node --test test/shared.test.mjs` **13/13 pass**（新增 `extractLastTurnUsage` 多步同 turn 汇总/旧 turn 忽略/空记录用例）；`node --check index.js` 通过；伴侣临时与正式 csc 编译通过（43,520 字节）；JSON 校验通过；无调试残留。临时驱动/探测脚本与 TEMP 截图已清理（保留 `scripts/` 的 build-client.mjs、build-helper.ps1、dev-screenshot.ps1）。

**限制 / 未覆盖**

- 拖动位置只在伴侣进程内存、只在本次运行有效；伴侣或 DSH 重启后回主屏顶部居中；不跨多屏（限制在主屏工作区，不能部分拖出屏幕）。本功能未写入任何持久配置。
- Token 仅统计最新 turn 的 `assistant/message` usage（不含其它 turn、子代理等外部调用、不含计费换算）；缓存读计入总量；provider 未上报或 `events` 读取失败时不显示；运行中的 turn 数值会随步骤增长（此时「上次对话」代表正在进行/最新的已落盘 turn，而非上一个已完成 turn）。单 turn 超过 `maxMessages:200` 时更早消息可能未计入；可用更高上限或后续改用投影内部状态。界面只显示总 token 数，未显示输入/输出/缓存明细（数据已在 snapshot 中带 `input/output/cacheRead/cacheWrite/turn`）。
- 拖动使用真实 `mouse_event` 验证（未使用 CUA 操作伴侣——早前授权超时，继续不重试）；设置页本轮未改动/未重测（沿用 v3）。辅助鼠标移动操作可能短暂移动了系统光标（结束停在 730,0 小窗提示行附近），无持久系统改动。
- 本轮未重建 Client bundle（仅 `src/shared.mjs` 增加 Host/测试用的导出，不影响 Client）；测试会话 `session-7dd378ed-97a4-444b-b25f-7fb70796ae44` 在 v4 验证中追加问答（1+1 → 2）、标题变为「简单自我介绍与数学问答」，供归档。
