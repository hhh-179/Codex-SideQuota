# Codex-SideQuota（v3.0.0）

停靠在 Windows 版 Codex 窗口左下角的原生余额小组件，界面按
[rannist/balance-dsh](https://github.com/rannist/balance-dsh) 的新版侧栏余额行重新设计：
左侧是 **今日消耗 + 空闲/高峰剩余时间 + 全天峰谷刻度条**，右侧上方是与「今日」同一水平线的 **本月消耗**，下方是 **绿色余额胶囊**。

![新版界面离屏渲染预览](design/ui-preview@2x.png)

深色模式（Codex 使用深色外观时自动切换）：

![深色主题离屏渲染预览](design/ui-preview-dark@2x.png)

参考图与实际渲染的 2 倍对比见 [design/comparison.png](design/comparison.png)。
浅色 / 深色主题上下对比见 [design/theme-comparison.png](design/theme-comparison.png)。

## 界面说明

窗口为高度固定 **73 px**、宽度自适应的浅色扁平卡片（背景 `#F9FAFC`，圆角 16 px），不再使用 v1.x 的液态玻璃风格。**左右边界贴合 Codex 左侧栏内容区左右边界（账号按钮左右边缘），随侧边栏拖拽/展开/收起实时变化；默认宽度约 267 px，高度始终 73 px。**

- **左上「今日 ¥x」**：今天的实际消费，12 px 中性灰 `#828589`，金额固定两位小数。
- **左下「空闲 / 高峰 剩 …」**：当前计费时段。空闲为绿色 `#22C55E` 加粗，高峰为红色 `#E5484D` 加粗；剩余时间按参考实现的 `formatRemain` 输出，例如 `45m`、`3h12m`、`2d7h`、`1d57m`。
- **下方刻度条**：画的是**北京时间当天 00:00 → 24:00 的完整峰谷分布**，不是已经过去的时间比例。空闲段为亮绿 `#02F052`，高峰段为亮红 `#FE0404`，1 px 中性灰描边、圆角胶囊；2 px 黑色竖线指针按当前时刻在当天轨道上移动，每秒更新。
- **右上「本月 ¥x」**：本月的实际消费，与左上「今日」使用相同字号、字重和中性灰，并在右侧 112 px 列中水平居中，与「今日」严格处于同一水平线。
- **右下余额胶囊**：112 × 30 px，圆角 15 px，显示 `10.62 CNY` 这种「金额 + 币种代码」。位于 `y=32…62`，底边与峰谷刻度条底边 `y=62` 平齐。余额 ≥ ¥10 为绿色文字 `#22C55E` + 浅绿底 `#DAF2E4`；0 < 余额 < ¥10 转琥珀色；余额耗尽或 `is_available=false` 时只把胶囊替换为红色「充值」；≥1000 元显示整数，<1000 元显示两位小数；位数多时自动降字号，胶囊宽度保持恒定。

> v2.1.0 布局调整：右侧余额胶囊下移，底边与峰谷刻度条底边平齐；胶囊上方新增「本月」行，与「今日」平行显示本月已用额度。

## 主题与深色模式（v2.2.0 新增）

额度条会自动跟随 Codex 桌面版当前生效的外观，不需要重启软件：

1. 只读解析 `%USERPROFILE%\.codex\config.toml` 中 **`[desktop]` 小节**的 `appearanceTheme`（Codex 桌面版实际写入位置；同时兼容顶层旧写法，两处同时存在时以 `[desktop]` 为准）。本机 Codex 允许的值为 `"system"`、`"light"`、`"dark"`。
2. `appearanceTheme = "dark"` → 额度条使用深色调色板；`"light"` → 使用浅色调色板（显式设置优先于 Windows 系统主题）。
3. `appearanceTheme = "system"`、缺失或无法识别时，读取 `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`：`0` 为深色，`1` 为浅色。
4. 主题检测使用独立的 **150 ms** 定时器，与 1 秒一次的峰谷时钟分开。每次只比较 `config.toml` 的修改时间与长度，文件未变化时直接复用上次解析结果，不重复读取和解析；Windows 注册表值每 150 ms 读取一次（开销可忽略）。Codex 写入新主题后通常 **0.1–0.2 秒内**生效；配置或注册表暂时读取失败时保留上一次主题。检测全程只读，不修改 Codex 配置，也不需要管理员权限。
5. Codex 最小化或被隐藏时额度条继续隐藏，但主题仍会更新；Codex 恢复显示时直接使用当前主题。托盘右键菜单、悬浮状态、刷新数据都会沿用当前主题。

深色调色板以 `#1B1B1C` 为卡片底色，今日 / 本月 / 剩余时间改为 `#9A9DA3`，空闲绿 / 高峰红保持，余额胶囊使用深色底的半透明绿叠加色，刻度条描边改为 `#74767A`、指针由黑色改为 `#E6E6E8`。浅色调色板与 v2.1.0 完全一致。

> v2.2.1 修复：v2.2.0 只读取了 `config.toml` 顶层键，而 Codex 实际把 `appearanceTheme` 写在 `[desktop]` 表内，导致检测始终回落到 `system`。现已按 TOML 小节解析 `[desktop]`，并补充对应自检用例。

> v2.2.2 提速：主题检测拆成独立 150 ms 定时器，并为 `config.toml` 增加「修改时间 + 文件长度」缓存，仅在文件变化时重新解析；峰谷时钟仍保持 1 秒。实际切换延迟主要取决于 Codex 把新主题写入配置的时间。

## 数据口径

- **余额**：来自 DeepSeek 官方 `GET https://api.deepseek.com/user/balance`，读取 `%USERPROFILE%\.codex\config.toml` 中 `[model_providers.deepseek]` 的 `experimental_bearer_token`（或 `DEEPSEEK_API_KEY`）。程序只读，不修改 Codex 配置；如果未配置 API Key 或官方余额接口暂不可用，而自己的平台账单会话有效，则使用平台余额查询结果。
- **今日花费 / 本月花费**：仍沿用本软件 v1.x 的官方平台账单接口，按北京时间自然日 / 自然月统计，包含账户下 Codex、Harness 等全部 API Key 的模型与工具调用消费。**界面同时显示今日花费与本月花费**；两项金额与余额仍会同步写入悬浮提示、`status.json` 和日志。
- **与参考插件的数字差异**：balance-dsh 的「今日」是它根据 DSH 本地会话 token 按价表做的**本地估算**；本软件的「今日」是 DeepSeek 开放平台的**官方账单**。本次只参考它的界面设计、峰谷时段算法和节假日表，没有改成读取 DSH 会话文件，也没有安装或修改 balance-dsh 插件。
- **峰谷时段**：DeepSeek 官方口径（北京时间）——工作日 09:00–12:00、14:00–18:00 为高峰；其余时段、周末及中国法定节假日全天空闲。调休上班的周末也按空闲处理，与官方原文及 balance-dsh 的实现一致。
- 内置 2026、2027 年中国大陆法定节假日表（来自 balance-dsh 的 `CN_CALENDAR`，MIT 许可）。表外年份暂时按「周一至周五高峰窗口、周末空闲」兜底，需后续补录新年份节假日。

## 安装方法

> [!TIP]
> **不想手动安装？让 AI 帮你装**
> 复制下面整段内容，发送给能够执行 Windows 命令的 AI 助手。

```text
请在我的 Windows 电脑上安装 Codex-SideQuota v3.0.0（SideQuota），这是一个停靠在 Codex 左侧栏的 DeepSeek 余额小组件。

安装包官方地址：
https://github.com/hhh-179/Codex-SideQuota/releases/download/v3.0.0/Codex-SideQuota.exe

请按以下步骤操作：
1. 从上面的地址下载安装包。
2. 计算下载文件的 SHA-256，必须等于：
36fe6b79b9b872399ce17084dc69d96fc82213c71e2e9554fabebbe69e242a6e
如果不一致，立即停止，不要运行该文件。
3. 创建目录：%LOCALAPPDATA%\Programs\SideQuota
4. 将下载的文件保存到该目录，并命名为 SideQuota.exe。
5. 在开始菜单程序文件夹和开机启动文件夹中，分别创建名为 SideQuota.lnk 的快捷方式，指向该 SideQuota.exe。
6. 启动 SideQuota.exe，并告诉我是否安装成功。
7. 不要修改我的 Codex 配置文件，也不要读取、输出或上传我的 API Key、Cookie、平台令牌或余额记录。如遇到下载失败、校验失败或系统安全提示，请停下来告诉我原因。

补充：Codex-SideQuota.exe 与 SideQuota.exe 是同一个程序，只是发布附件名不同，所以安装时需要重命名为 SideQuota.exe。
```

> **注意**：上面的提示词只负责安装，不代替下面的首次凭据配置。API Key 和平台令牌都是敏感凭据，请只在本机配置，不要发给 AI 助手、Issue、聊天记录或其他人。

### 首次配置（新用户必读）

程序不内置发布者或任何人的账号，也不会读取发布者的数据。每位使用者都需要在自己的电脑上配置自己的 DeepSeek 凭据；程序只在本机读取并直接请求 DeepSeek 官方接口，不会把凭据或余额发送给发布者。

两种凭据用途不同，不能互相替代：

| 凭据 | 从哪来 | 用途 |
|---|---|---|
| **API Key**（通常以 `sk-` 开头） | DeepSeek 开放平台 → API Keys 页面创建 | 查询账户余额 |
| **平台账单会话令牌**（`userToken`，通常以 `eyJ` 开头的一长串） | 登录 `platform.deepseek.com` 后的网页登录会话 | 查询今日 / 本月消耗，也可读取平台余额 |

#### 1. 配置余额：自己的 DeepSeek API Key

如果本机 Codex 已经使用 DeepSeek 官方 API，SideQuota 会自动读取 API Key，无需在组件里重复填写。程序按以下顺序查找：

1. 环境变量 `DEEPSEEK_API_KEY`（或 `DEEPSEEK_KEY`）；
2. `%USERPROFILE%\.codex\config.toml` 中 `[model_providers.deepseek]` 小节的 `experimental_bearer_token` 或 `api_key`。

该 Key 必须是 DeepSeek 官方开放平台签发的有效 API Key。没有在 Codex 里配置的用户，也可以在自己的环境中设置上述环境变量，然后重新启动 SideQuota 并刷新。只配置 API Key 时，余额可以更新；今日 / 本月仍需要下面的平台账单会话。

#### 2. 配置今日 / 本月消耗：自己的平台账单会话

1. 用 Edge 或 Chrome 打开 `https://platform.deepseek.com/usage`，登录**你自己的** DeepSeek 开放平台账号。
2. 按 `F12` 打开开发者工具，进入 **Application（应用）→ Local Storage（本地存储）→ `https://platform.deepseek.com`**，找到键 **`userToken`**。
3. 如果它的内容形如 `{"value":"…"}`，只复制 `value` 字段中的原始令牌，不要带花括号、引号或 `value` 字样。
4. 不要在公开页面、聊天或 AI 对话中粘贴令牌。平台可能会调整网页存储方式，若找不到 `userToken`，请以 DeepSeek 官方当前页面为准，不要安装第三方“提取工具”。

推荐把令牌保存到 Windows 凭据管理器。先复制自己的令牌，再在 PowerShell 中执行（令牌通过标准输入传入，不会出现在命令行参数或程序日志中）：

```powershell
$exe = "$env:LOCALAPPDATA\Programs\SideQuota\SideQuota.exe"
$psi = [System.Diagnostics.ProcessStartInfo]::new()
$psi.FileName = $exe
$psi.Arguments = '--store-token'
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$process = [System.Diagnostics.Process]::Start($psi)
$process.StandardInput.Write((Get-Clipboard -Raw).Trim())
$process.StandardInput.Close()
$process.WaitForExit()
if ($process.ExitCode -eq 0) { "平台会话已保存到 Windows 凭据管理器" }
else { "保存失败，退出码：$($process.ExitCode)（2 = 令牌为空或过短，3 = 写入失败）" }
$process.Dispose()
```

保存成功后请清空剪贴板（例如复制一段普通文字覆盖它），然后双击组件或右键托盘图标选择「立即刷新」。程序会把令牌保存为 Windows 通用凭据 `SideQuota/platform`；只有凭据管理器不可用时，才回退到当前 Windows 用户 DPAPI 加密的 `%LOCALAPPDATA%\SideQuota\platform.bin`。程序不会把令牌写入日志或状态文件。

如需清除本机保存的平台会话：

```powershell
& "$env:LOCALAPPDATA\Programs\SideQuota\SideQuota.exe" --clear-token
```

也可以在用户环境中自行配置 `DEEPSEEK_PLATFORM_TOKEN`（或 `DEEPSEEK_USER_TOKEN`）。环境变量优先于 Windows 凭据管理器和旧版缓存，适合由启动器临时注入；如果没有清除环境变量却更换凭据后仍提示过期，请先检查是否残留了旧的环境变量。不要把令牌写进公开脚本、仓库或截图。

#### 3. 验证是否读取成功

| 本机凭据情况 | 组件表现 |
|---|---|
| 只有有效的 DeepSeek 官方 API Key | 余额正常更新；今日 / 本月显示 `¥—`，悬浮提示“余额实时；今日 / 本月账单暂不可用：尚未保存 DeepSeek 平台账单会话” |
| 保存了有效的自己的平台账单会话 | 余额、今日消耗、本月消耗均正常更新，悬浮提示“实时数据 · 更新于 HH:mm:ss”；没有 API Key 时余额来自平台查询 |
| 平台账单会话过期 | 今日 / 本月暂不可用或保留上次值，悬浮提示“DeepSeek 账单会话已过期，请重新登录开放平台”；此时仍可用自己的 API Key 更新余额 |
| 两种凭据都没有，或 API Key 无效 | 无法读取对应数据，悬浮提示会给出缺少凭据、HTTP 状态或网络错误等原因 |

平台会话失效后，重新登录 `https://platform.deepseek.com/usage`，按上面的步骤复制新的 `userToken` 并再次执行保存命令，然后刷新即可。程序查询余额和账单时只连接 `api.deepseek.com` 与 `platform.deepseek.com`；余额和消费记录只会写入本机的 `%LOCALAPPDATA%\SideQuota\status.json` 与 `quota.log`，相关文件已从 Git 仓库排除。

## 交互

- 鼠标悬浮在余额胶囊上时底色轻微加深。
- 卡片位置由侧边栏自动决定，不再支持手动拖动或保存偏移；旧版 `position.txt` 会被忽略（文件保留不删除）。
- **双击卡片**：立即刷新余额与账单。
- **右键卡片或托盘图标**：弹出菜单——立即刷新、打开 DeepSeek 用量页面、重新贴合 Codex 侧边栏、切换开机自动启动、退出额度条。即使 Codex 未启动、最小化或移出屏幕，托盘右键菜单也能正常停留与选择操作。
- 每 60 秒自动刷新余额与账单；峰谷状态、剩余时间、刻度条指针每秒更新。
- Codex 窗口可见且处于**主聊天页**时，卡片左右边界直接对齐 Codex 左侧栏左右边界，底部默认位置与图 1 一致：卡片底边距 Codex 窗口底边 **62 px**，高度 **73 px**（顶部距 Codex 底边 135 px）。Codex 窗口移动时跟随；侧边栏拖宽/拖窄时宽度实时变化，刻度条随左侧弹性列伸缩，右侧余额胶囊保持 112 px 固定宽度。
- **事件加速位置跟随（v2.7.0 方案 A）**：用 `SetWinEventHook` 监听 Codex 主窗口的 `EVENT_OBJECT_LOCATIONCHANGE`（仅目标进程，`WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS`）。回调只过滤并合并同帧通知，随后在 `Dispatcher(Render)` 中执行 `GetWindowRect` + Win32 `SetWindowPos`，不做任何 UIA 或阻塞调用。保留约 **250 ms** 低频兜底轮询；缓存 DPI 250 ms 并跳过位置/尺寸完全未变的重复 `SetWindowPos`。右键菜单新增可勾选的 **「事件加速跟随」**：取消勾选即卸载钩子并退回约 16 ms 纯轮询，随时可回退。UIA 页面/菜单/边界检测仍只在后台 MTA 线程运行。
- **仅主聊天页显示**：通过 Windows UI Automation 只读检测 Codex 主窗口，存在 `ProseMirror` 消息输入框才视为聊天页。打开「设置」页面（含设置搜索框 `settings-search`，无消息输入框）或其他非聊天页面时卡片自动隐藏，返回聊天页后自动恢复。**所有 UIA 调用都在独立的后台 MTA 线程中执行，额度条 UI 线程只读取原子结果，绝不同步等待 Codex 的无障碍树响应。**
- **账号菜单不被遮挡**：点击左下角 `deepseek` 打开个人资料菜单时，Codex 的 UI Automation 树中会出现 `Name = 打开个人资料菜单` 的 `Menu` 元素，后台线程检测到后把结果交给 UI 线程隐藏额度条，让「显示智能伙伴 / 设置 / 帮助」等菜单项完整可见；菜单关闭后该 `Menu` 元素消失，额度条自动重新出现。若从菜单进入设置页，则保持隐藏直到返回聊天页。
- **侧边栏边界读取**：后台 MTA 线程在同一次账号按钮 UIA 查询中读取按钮 `BoundingRectangle`，**直接取按钮左右边缘作为额度条左右边界**（不再向外扩 8 px），并按物理像素向内取整（左 `Ceiling`、右 `Floor`）避免小数 DPI 下向外超出；不新增同步 UIA 调用。边界变化时通过 `BoundsChanged` 推送到 UI 线程，UI 只做 `SetWindowPos` 设置窗口 `x / y / width / height`。边界连续变化期间查询临时提速到约 **50 ms**，停止变化 500 ms 后恢复约 100 ms。侧边栏折叠到宽度小于 **240 px** 时额度条自动隐藏，展开后恢复。
- Codex 未启动、最小化、被系统隐藏或移出屏幕时卡片同样完全隐藏，只保留托盘进程；恢复主聊天窗口后自动重新出现。UI Automation 只读取界面状态，不模拟点击、不修改 Codex 界面。

> v2.3.0 新增：仅主聊天页显示、设置页自动隐藏、个人资料菜单展开期间隐藏额度条避免遮挡。

> v2.3.1 优化：拆分「16 ms 高频位置跟随」与「220 ms 低频界面状态检测」，位置跟随只做 `GetWindowRect` + `SetWindowPos`，降低跟随延迟与拖动时的卡顿。

> v2.4.0（方案 B）：位置跟随改为 `WinEventHook` 事件驱动，同一帧内的事件合并后立即更新；250 ms 定时器只作兜底，空闲时几乎不消耗 CPU。

> v2.4.1 稳定性修复：Windows 事件日志确认 v2.3.0 / v2.4.0 的同步 UIA 轮询会导致 `MoAppHangXProc`（Codex 等待 DeepSeekQuotaBar.exe）并让 Codex 被系统关闭。本版移除 WinEventHook，恢复 16 ms 原生位置跟随；UIA 查询迁移到独立后台 MTA 线程并降低频率，UI 线程不再参与任何跨进程同步调用。若后台 UIA 仍不稳定，下一步将彻底移除 UIA 相关页面/菜单自动检测。

> v2.5.0 响应提速：在保持后台 MTA 线程隔离、无 WinEventHook、无 UI 线程同步 UIA 的前提下，后台改为分层轮询——账号菜单 `FindFirst(Menu)` 约 **100 ms** 一次，主聊天页 / 设置页 `Edit` 枚举约 **300 ms** 一次；非聊天页跳过菜单查询，Codex 不可见时目标句柄为 0 完全停止 UIA。状态变化时后台线程立即通过 `StateChanged` 推送，UI 线程在 `Dispatcher(Render)` 中隐藏或显示额度条，不再等待 220 ms 定时器；该定时器仅作兜底。

> v2.6.0 自适应宽度：左右边界改为贴合 Codex 左侧栏内容区边界，随侧边栏宽度实时变化；底部固定为图 1 默认位置（底边距 Codex 窗口底边 62 px），卡片高度固定 73 px。内部由固定 Canvas 改为响应式 Grid：左侧时间线列为弹性宽度，刻度条随列宽拉伸；右侧本月与余额胶囊列固定 112 px。取消手动拖动与位置偏移，旧 `position.txt` 忽略；侧边栏宽度小于 240 px 时自动隐藏。

> v2.6.1 边界修正：v2.6.0 在账号按钮边界上左右各向外扩 8 px，额度条贴合的是窗口外缘，覆盖了侧栏左右内边距，看起来仍向外超出。本版改为直接使用账号按钮的 `Left / Right` 作为额度条左右边界并向内取整；默认宽度由 283 px 调整为 267 px（实际值随侧栏宽度变化），底部位置、高度、内部响应式布局与稳定性机制均不变。

> v2.7.0 跟随提速（方案 A）：恢复 WinEventHook 仅作位置变化唤醒，同帧通知合并后在下一帧立即移动额度条；250 ms 定时器只作兜底，DPI 与上次位置缓存减少重复调用。右键菜单「事件加速跟随」可一键关闭并退回 16 ms 纯轮询。UIA 继续全部在后台 MTA 线程执行，不恢复 UI 线程同步 UIA。

> v3.0.0 更名：软件正式命名为 **SideQuota**，项目/仓库名称为 **Codex-SideQuota**。窗口标题、托盘名称、程序文件名、安装目录、快捷方式和文档统一更新；新版程序为 `SideQuota.exe`，安装到 `%LOCALAPPDATA%\Programs\SideQuota`，快捷方式为 `SideQuota.lnk`。首次运行自动把旧 `%LOCALAPPDATA%\DeepSeekQuotaBar` 下的 `status.json`、`quota.log`、`position.txt`、`platform.bin` 复制到新目录 `%LOCALAPPDATA%\SideQuota`（旧目录保留作备份）；Windows 凭据管理器从旧 `DeepSeekQuotaBar/platform` 自动迁移到 `SideQuota/platform`。项目源码目录仍为 `D:\deepseek余额软件`。

## 文件结构

所有源码、构建产物、设计稿与文档都位于 `D:\deepseek余额软件`：

```
D:\deepseek余额软件
├─ src
│  ├─ Program.cs          入口、--self-test / --render-preview / 凭据命令
│  ├─ AppController.cs    窗口停靠、刷新、峰谷定时更新、托盘与右键菜单
│  ├─ CodexUiInspector.cs 只读 UIA 检测：主聊天页 / 设置页 / 账号菜单 / 侧边栏边界
│  ├─ MainWindow.xaml     响应式界面布局（高度 73 px，宽度随侧栏变化）
│  ├─ TimelineBar.cs      24 小时峰谷色带与时刻指针（WPF 自绘，支持切换主题色）
│  ├─ QuotaSchedule.cs    北京时间峰谷时段、剩余时间、节假日表与自检
│  ├─ ThemePalette.cs     浅色 / 深色两套界面调色板
│  ├─ ThemeDetector.cs    只读检测 Codex appearanceTheme + Windows 系统主题
│  ├─ DeepSeekClient.cs   官方余额接口 + 平台账单接口
│  ├─ Credentials.cs      Windows 凭据管理器读取 / 迁移平台会话
│  ├─ Models.cs           数据结构
│  ├─ NativeMethods.cs    Win32 窗口 / 鼠标钩子声明
│  ├─ PreviewRenderer.cs  离屏渲染真实 XAML 生成设计预览
│  ├─ AssemblyInfo.cs     版本 3.0.0.0
│  └─ app.manifest        Per-Monitor V2 DPI 感知
├─ design
│  ├─ reference-ui.png    参考图（balance-dsh 界面截图）
│  ├─ ui-preview.png      实际 XAML 的 1× 渲染（默认 267×73）
│  ├─ ui-preview@2x.png   实际 XAML 的 2× 渲染（560×146）
│  ├─ ui-preview-dark.png     深色主题 1× 渲染
│  ├─ ui-preview-dark@2x.png  深色主题 2× 渲染
│  ├─ ui-preview-318@2x.png   318 px 宽 2× 渲染
│  ├─ ui-preview-wide@2x.png  431 px 宽 2× 渲染
│  ├─ theme-comparison.png    浅色 / 深色主题对比
│  ├─ responsive-preview.png  267 / 318 / 431 px 三种宽度对比
│  └─ comparison.png      参考图 / 新界面上下对比
├─ docs
│  └─ THIRD_PARTY_NOTICES.md   参考项目 MIT 许可与使用范围
├─ dist
│  ├─ SideQuota.exe
│  └─ SideQuota.exe.sha256
├─ build.ps1
├─ install.ps1
└─ uninstall.ps1
```

## 构建与安装

```powershell
cd 'D:\deepseek余额软件'
.\build.ps1        # 编译并运行数据层 + 峰谷时段自检
.\install.ps1      # 覆盖安装并启动
```

`build.ps1` 会把工程目录临时映射成一个空闲盘符，在纯 ASCII 路径下调用 .NET Framework 4.x 的 `csc.exe`（旧版编译器对中文路径支持不稳定），编译产物写回本目录的 `dist`，结束后清理 `_build` 与临时映射。

`install.ps1` 安装到 `%LOCALAPPDATA%\Programs\SideQuota\SideQuota.exe`，开始菜单 / 开机启动快捷方式均为 `SideQuota.lnk`；安装时会停止旧版进程、清理旧快捷方式和旧安装目录。升级不会清除：

- Windows 凭据管理器中的平台会话（首次读取时自动从旧 `DeepSeekQuotaBar/platform` 迁移到 `SideQuota/platform`）；
- `%LOCALAPPDATA%\SideQuota\status.json`、`quota.log`（首次运行从旧目录自动复制；旧 `position.txt` 仅复制备份但自 v2.6.0 起忽略）。

上一代 v1.4.1 的源码工程仍保留在 `D:\Codex\默认\deepseek-quota-bar`，本次没有改动它；本目录是重新设计的 v2.x / v3.x 源码（当前 **SideQuota v3.0.0**）。

## 状态与排查

`%LOCALAPPDATA%\SideQuota\status.json` 在原有字段基础上新增：

- `period`：`peak` 或 `offpeak`；
- `periodRemainMs`：距离下一次峰谷切换的剩余毫秒；
- `periodRemainText`：与界面相同的短文案，如 `14h24m`。
- `theme`：当前生效的界面主题，`light` 或 `dark`。

界面预览可随时用实际安装的同一份 XAML 重新生成：

```powershell
.\dist\SideQuota.exe --render-preview 'D:\deepseek余额软件\design\ui-preview@2x.png' 2 light 267
.\dist\SideQuota.exe --render-preview 'D:\deepseek余额软件\design\ui-preview-dark@2x.png' 2 dark 267
.\dist\SideQuota.exe --render-preview 'D:\deepseek余额软件\design\ui-preview-wide@2x.png' 2 light 431
```

平台账单接口属于 DeepSeek 网页端使用的接口，官方可能调整字段或鉴权；若平台会话失效，余额仍会更新，今日 / 本月花费显示 `¥—`，悬浮提示会给出原因。重新登录 `https://platform.deepseek.com/usage` 后更新平台会话即可。

## 许可与致谢

界面布局、配色与字号比例、峰谷时段计算、剩余时间格式、节假日表参考自
[Rannist/balance-dsh](https://github.com/Rannist/balance-dsh)（MIT License，Copyright (c) 2026 Rannist）。
详细说明见 [docs/THIRD_PARTY_NOTICES.md](docs/THIRD_PARTY_NOTICES.md)。
