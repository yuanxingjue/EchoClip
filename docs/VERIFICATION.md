# EchoClip 验证记录

版本：1.1.7（搜索匹配方式可配置：默认 fuzzy 沿用 1.1.5，strict 采用 1.1.6）  
验证日期：2026-12-25  
环境：Windows 11（NT 10.0.26300），.NET SDK 10.0.405，Windows App SDK 1.8.260921001，SQLitePCLRaw.bundle_e_sqlcipher 2.1.11。

> 说明：文中提到的发布压缩包位于工作区容器的 `dist` 交付目录；仓库内 `dist/`（若运行发布脚本）是被 `.gitignore` 忽略的本地构建输出。

## 自动化测试

`tests/EchoClip.Core.Tests` 共 61 项测试全部通过，覆盖：

- 快捷键语法、规范化与非法配置拒绝。
- 配置文件创建、读写、注释/尾随逗号、热加载所用的严格校验。
- 外观配置：`theme` 默认 `dark`、大小写/空白规范化、仅允许 `dark`/`light`；`opacity` 默认 `0.94`，接受 0.30 与 1.0 边界并拒绝越界值；旧配置缺少外观字段时自动回退深色/0.94。
- 中英文搜索、多词搜索、fuzzy/strict 双模式与 `github` 回归、`searchMode` 配置解析与运行中切换、置顶/最近使用/使用次数排序。
- 纯文本去重（兼容 CRLF 与 LF）、超出长度上限不截断、空内容忽略。
- 非置顶数量/时间清理，置顶与最近使用豁免。
- 退出重开后置顶、删除、清空和选项更新持久化。
- 随机 256 位密钥 + Windows DPAPI 当前用户保护；SQLCipher 数据库无法被普通 SQLite 打开。
- 对运行中的数据库和 WAL 做字节扫描，未发现测试明文的 UTF-8 或 UTF-16 表示。
- 损坏的 DPAPI 密钥或更换后的密钥会被拒绝，不会误删已有历史。

## 实际 UI / 功能验证

通过 Debug/Release 构建、隔离数据目录（`--data-dir`）和 UI Automation 实际运行验证：

- Release 自包含构建可独立启动，首启自动创建配置文件、DPAPI 密钥文件和 SQLCipher 数据库。
- 第二次启动将信号传给已有实例并打开其面板；成功关闭面板/应用后无残留进程。
- 从其他程序写入剪贴板后，面板自动出现新条目并高亮最新一条；同内容再次复制合并计数。
- UI Automation 输入“剪贴板”后仅匹配对应的一条中文记录；Release 构建同样通过。
- `F4` 等价路径展开 127 字符多行文本的完整预览。
- `Tab` 等价路径显示 Alfred 风格固定动作列表：粘贴、仅复制、置顶/取消置顶、查看/收起全文、删除。
- 通过动作菜单置顶后出现蓝色左侧标记与图钉；通过动作菜单删除后结果与数据库同步，搜索进入“没有匹配的文本”空状态。
- “仅复制”将所选原文写入系统剪贴板并关闭面板；剪贴板内容与原文一致。
- 暂停记录期间复制的内容未采集；恢复后新复制的内容被采集。
- 运行中修改配置中的快捷键后热加载成功；无效 JSON 被拒绝并保留上一次有效配置；修复后重新加载成功。
- 独立 WinForms 前台文本框接收 EchoClip 发出的 `Ctrl+V`：中文单行（30 字符）与置顶的 127 字符多行文本均准确粘贴，多行换行保持，最终文本框为 157 字符。
- 粘贴后前台保持为原目标窗口；应用自身写入剪贴板不回灌为一条新历史。
- 对 Release 实际运行时的 `history.db`、`history.db-wal`、`history.db-shm` 扫描，未出现剪贴板明文、SQL 列文本或表名字符串。

## 1.1.0 外观专项验证

- 全新数据目录首次启动生成 `"theme": "dark"`、`"opacity": 0.94`；界面实际呈现深色皮肤，标题、选中态、正文、图钉与底栏均按深色主题渲染，且在 Windows 系统为浅色主题时仍保持深色默认。
- 运行中把配置改为 `"opacity": 0.55`，状态回读为 `theme=dark; opacity=0.55; backdrop=true`；面板主体与底栏同时变透明并露出桌面亚克力，文字、图标、按键提示仍保持完全不透明。重新改回 `0.94` 后恢复。
- 运行中把配置改为 `"theme": "light"`，面板文字、选中态、按键提示和背景即时切换为浅色主题；改回 `dark` 后即时恢复，无需重启。
- 不透明度应用在相互独立的主体/底栏底层，避免子层叠加使底部比主体更不透明。
- 重新采集了深色默认面板、动作列表、全文预览、中文搜索、以及 0.55 不透明度的实际截图，位于 `docs/screenshots/`。
- 1.1.0 的最终 Release 自包含构建重新冒烟：全新数据目录首启生成 `theme=dark; opacity=0.94`，实际显示深色面板；向剪贴板写入一条中文文本后，Release 面板新增该条目并高亮显示。发布产物为 `dist/EchoClip-win-x64-v1.1.0.zip`。

## 1.1.1 边缘颜色修复验证（1.1.3 已改用无描边方案）

**原因定位：**

- `OverlappedPresenter.SetBorderAndTitleBar(false, false)` 生成的无边框重叠窗口仍在客户区外保留了 3 像素非客户区：窗口外框为 `590,119 740×580`，但客户区原点为 `593,122`、尺寸 `734×574`。该区域内由系统默认浅色边框/背景填充，于是在深色面板四周出现 1–2 像素纯白与浅灰亮边。
- 此前的自定义描边使用 21% 透明度的白色，与深色主体也不统一。
- 底栏原先使用比主体更深的独立底色，窗口下边缘又与主体色不同。

**修复方式：**

- 为浮动面板窗口设置真正的 `WS_POPUP` 样式，使客户区覆盖整个窗口（验证：客户区原点 `590,119`、尺寸 `740×580`，窗口样式 `0x94080000`，并保留 `WS_EX_TOOLWINDOW` 的普通运行模式）。
- 移除自定义的浅色半透明描边；通过 `DWMWA_BORDER_COLOR` 将 DWM 最外侧 1 像素边缘设为与当前主题主体相同的底色（深色 `#1A1C22`，浅色 `#FAFBFD`），并在主题热切换时同步更新。
- 主体与底栏使用同一基础表面色和同一 `opacity` 透明度，底栏仅通过分隔线与按键提示保持层级，不再出现比主体更深的色带或不同色的下边缘。

**实际截图逐像素核对（默认 `opacity: 0.94`）：**

- 修复前左侧边缘：`x=1 → RGB(255,255,255)`、`x=2 → RGB(240,240,240)`、`x=3 → RGB(88,88,88)`，到 `x=4` 才是主体 `RGB(27,29,35)`。
- 修复后左侧边缘：`x=0 → RGB(26,28,34)`（DWM 边框），`x=1…739 → RGB(27,29,35)`（主体），无白色/浅灰亮边。
- 修复后上边缘：`y=0 → RGB(26,28,34)`，`y=1… → RGB(27,29,35)`；右边缘与下边缘同样为 `RGB(26,28,34)` 接 `RGB(27,29,35)`，底栏内部也为同一表面色。
- 浅色主题热切换后四条边均为 `RGB(250,251,253)`，与浅色主体一致。
- 修复后重新验证 `show → hide → show` 正常，并通过独立前台文本框完成 `git status --short` 的端到端粘贴（目标文本框长度变为 18）。
- 重新采集了全部深色截图；发布产物为 `dist/EchoClip-win-x64-v1.1.1.zip`。
- 1.1.1 最终 Release 自包含构建（文件版本 1.1.1.0）全新数据目录冒烟：首启生成 `theme=dark; opacity=0.94`，`Alt+E` 注册成功；截图四边均为 `RGB(26,28,34)` 的 DWM 边缘紧邻 `RGB(27,29,35)` 的主体表面，底栏与主体同色，无浅色亮边；Release 产物未包含 Debug 测试管道。

## 1.1.2 透明度修复验证

> 1.1.5 更正：下面的白底像素测试无法区分“真正透出白色窗口”和“白色回退底上的半透明黑层”。自动化窗口在屏幕外预渲染时未激活，`DesktopAcrylicController` 实际处于 `Fallback`；后来激活时才切到 `Active`，造成打开后的渐变和浅色圆角。1.1.5 改为自定义配置保持 Active，并重新在受控前后台窗口上验证，见后面的 1.1.5 小节。

**问题复现：**

- 用户配置 `"theme": "dark", "opacity": 0.80` 后肉眼看不到透明度变化。配置解析、热加载和 `opacity` 回读均正常，所以不是 JSON 未读到。
- 将 EchoClip 置于一个明亮的白色测试窗口上方，旧实现即使设置 `opacity: 0.30`，面板主体像素仍为 `RGB(45,45,47)`，看起来仍是不透明的深色。把 `opacity` 从 0.94 降到 0.30，主体仅从 `RGB(27,29,35)` 变到 `RGB(45,45,47)`，几乎不可感知。

**根因：**

- 旧实现使用 `DesktopAcrylicBackdrop`，其内部 `DesktopAcrylicController` 自带接近不透明的深色 tint/luminosity 材质。
- 我们设置的 `opacity` 只作用于 XAML 覆盖层 `BodyBackground` 的 alpha；这层下面仍是系统近不透明的亚克力材质，所以桌面/后方窗口透不出来。

**修复：**

- 新增 `ClearAcrylicBackdrop : SystemBackdrop`，直接驱动 `DesktopAcrylicController`，并把 `TintOpacity`、`LuminosityOpacity` 都设为 0，只保留桌面模糊。
- 主题底色与透明度完全由面板自己的 XAML 表面按 `opacity` 绘制；`opacity` 现在控制真实透出程度，`1.0` 时 XAML 表面完全不透明，`0.30` 时透出约 70% 的后方内容。
- 亚克力不受支持时仍退化为不透明底色，避免不可读的透明窗口。

**同一白色背景上方的实测主体像素：**

- 旧实现 `opacity: 0.30`：`RGB(45,45,47)`（基本不透明）。
- 新实现 `opacity: 0.30`：`RGB(187,187,189)`（明显透出白色窗口）。
- 新实现 `opacity: 0.80`：`RGB(72,73,78)`（半透明深灰）。
- 新实现 `theme: light, opacity: 0.80`：正常浅色半透明表面；主题/透明度热加载仍生效。
- 深色主题低透明度叠在浅色窗口上时，白色文字对比度会下降，属真实透明后的正常现象；文档已建议日常使用 `0.75–0.95`。

## 1.1.3 浅色背景黑边修复验证

**问题复现：**

- 1.1.2 的 `opacity` 透明确实生效，但在白底窗口上方，面板主体变亮而最外侧 DWM 1 像素边框仍是固定的不透明深色，因此出现一圈黑边；DWM `ROUND` 圆角描边同样是不透明颜色。
- 白色目标窗口上方实测 1.1.2：`opacity: 0.80` 时主体约 `RGB(72,73,78)`，边缘却为 `RGB(26,28,34)`；`opacity: 0.94` 时主体约 `RGB(39,41,47)`，边缘仍为 `RGB(26,28,34)`。

**根因：**

- DWM 边框只能设置不透明颜色，无法随机配置的 `opacity` 变化；因此任何固定的深色/浅色边框都会在某一种背景上显出异色。
- 窗口仍设置了 `ExtendsContentIntoTitleBar = true`，在去掉 DWM 边框后会在顶部留下 1 像素不透明条带。

**修复：**

- 不设置 `ExtendsContentIntoTitleBar`。
- `DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE`，关闭不透明系统描边。
- `DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_DONOTROUND`，关闭会绘制不透明轮廓的 DWM 圆角；改由 XAML 的 `BodyBackground` 与 `FooterBorder` 圆角透明表面直接绘制到窗口边缘。
- 窗口仍是 `WS_POPUP` 无客户区留白，因此不再出现早先的白色非客户区亮边，也不会在浅色背景上出现黑边。

**白色测试窗口上方的屏上取像（own-window CopyFromScreen）：**

- 新实现 `opacity: 0.80`：左、右、上、下四边与主体中心均为 `RGB(72,73,78)`；圆角外部像素为白色目标窗口（`RGB(255,255,255)`），圆角边界由 XAML 透明表面绘制。
- 新实现 `opacity: 0.94`：四边与主体中心均为 `RGB(39,41,47)`，圆角外部为白色目标窗口（约 `RGB(249,249,249)`），无黑色轮廓。
- 新的 `docs/screenshots/opacity-080.png` 为 1.1.3 在浅色窗口上方、`opacity: 0.80` 的真实屏上取像。

## 1.1.4 打开闪烁与省略号修复验证

**打开闪烁复现：**

- 对隐藏窗口调用 `AppWindow.Show()` 后，以约 1 ms 间隔从屏幕读取面板内部的背景像素：在 1.1.3 中，窗口先变成透明/未绘制的浅色帧（连续出现 `RGB(249,249,249)`、`RGB(250,250,250)`、`RGB(251,251,251)` 约 100 ms），随后才出现最终内容 `RGB(39,41,47)`。
- 改用 `AppWindow.Hide()/Show()` 仍会触发首帧空白；即使窗口此前已经显示过，隐藏后再次显示依然复现。

**修复：**

- 面板关闭时不再调用 `AppWindow.Hide()`；窗口保持可见但停在虚拟桌面之外的 `-32000,-32000`，让 WinUI/DWM 继续持有已绘制的合成帧。
- `ShowPalette` 先在屏幕外刷新查询与结果，等待 20 ms 让内容提交，再通过一次 `SetWindowPos(HWND_TOPMOST, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW)` 移到目标显示器；不再调用 `AppWindow.Show()` / `Window.Activate()`。
- 关闭时只移回屏幕外并撤销 topmost；`_showGeneration` 防止快速连续开关时旧的异步显示流程覆盖新的状态。
- 清空 `ResultsList` 与 `ActionsList` 的 `ItemContainerTransitions`，避免新结果行在窗口出现后再淡入。

**修复后实测：**

- 新进程首次打开：预先用 `GetPixel` 采样屏幕，命令发出后像素只发生一次跳变：背景色直接变为面板颜色 `RGB(39,41,47)`，没有透明空白帧或中途色值。
- 已有一条短文本历史的窗口打开：面板直接显示该结果行，不再出现之前约 600 ms 的文字淡入；实际取像中 17 字短文本完整显示且末尾无 `…`。

**省略号修复：**

- 根因：旧 `CreateSnippet` 用 `value.Length > snippet.Length` 判断截断，只要原文含换行、制表符、首尾空白或连续空格，规范化摘要就会比原文短，于是错误追加 `…`。
- 新逻辑只在遇到无法容纳的下一个可见非空白字符时设置 `truncated`，尾部空白永不算截断。
- 新增测试覆盖：`"短文本  \\r\\n\\t"` 不含省略号、`"  a   b  "` 限制 3 字时为 `"a b"`、`"  abc  "` 不截断、`"a b "` 不截断、`"abcdef"` 限制 3 字时为 `"abc…"`、`"a b c"` 限制 3 字时为 `"a b…"`、多行中文仅在真正丢弃可见文字时追加 `…`。
- `docs/screenshots/short-text.png` 为 1.1.4 的实际取像：17 字短文本完整显示且末尾没有 `…`。

## 1.1.5 打开渐变与浅色圆角修复验证

**问题复现与根因：**

- 1.1.4 在屏幕外预渲染时，`ClearAcrylicBackdrop.OnTargetConnected` 使用默认 `SystemBackdropConfiguration`。此时窗口未激活，实测 `DesktopAcrylicController.State` 为 `Fallback`；窗口被激活并切为前台后才变为 `Active`。
- `Fallback` 状态使用默认浅色回退底，而 XAML 圆角之外的四个角没有被主题表面覆盖，所以深色面板四角露出浅色；窗口显示/激活后回退底再过渡到 Active 亚克力，产生用户看到的渐变过程。1.1.2–1.1.4 的自动化验证只把面板叠在白色窗口上，误把“白色回退底上的半透明深色覆盖层”当成真正透出，掩盖了该问题。
- 1.1.5 在激活前后的两种状态均直接检测控制器 `State` 区分 Fallback 与 Active，并用前后 Z 序确认的深色/白色窗口直接置于面板下方。

**修复：**

- `ClearAcrylicBackdrop` 改为自定义 `SystemBackdropConfiguration { IsInputActive = true, Theme = ... }`，使停在屏幕外的已渲染面板也保持 Active 亚克力，不再等窗口出现后才切换材质。主题变化时同步更新配置的 `Theme`。
- 保持 `TintOpacity = 0`、`LuminosityOpacity = 0`；`FallbackColor` 随深色/浅色主题同步为 `RGB(26,28,34)` / `RGB(250,251,253)`，系统关闭透明效果或亚克力不可用时使用对应主题的不透明回退底，而不是白色。
- 保留 1.1.4 的离屏预渲染、单次 topmost 移动和结果行无插入动画；这些措施解决空白首帧，1.1.5 的始终 Active 配置解决材质渐变与浅色回退圆角。

**受控取像与像素结果：**

- 直接位于面板下方的深色目标：`RGB(22,27,38)`。Active 面板主体中心与四边：`RGB(25,28,34)`；左上角、左下角、右下角圆角外侧采样点均为 `RGB(22,27,38)`，与后方深色一致，不再出现浅色材料。
- 直接位于面板下方的白色目标：`RGB(255,255,255)`。面板主体中心：`RGB(39,41,47)`；圆角外为白色目标（边缘抗锯齿中间点 `RGB(253,253,253)`），证明圆角是透出真实背景而不是浅色回退底。
- 打开过程：用 `SetWindowPos` 将已 Active 的预渲染面板提到白色目标上方并激活，单像素约 1 ms 高频采样 4 秒；命令前为 `RGB(255,255,255)`，在 t≈213 ms 一次性变为最终 `RGB(39,41,47)`，之后 4 秒内没有中间色值或渐变。
- 1.1.5 Release 自包含产物包含目标版本和恢复的正式托盘/热键路径，不包含 Debug 测试管道；48 项核心测试全部通过。

## 1.1.6 搜索误命中修复验证

> 1.1.7 更新：下面的严格连续匹配保留为 `searchMode: "strict"` 的可选行为；默认恢复为 1.1.5 的连续优先加英文有序子序列回退，即 `searchMode: "fuzzy"`。

**问题复现：**

- 搜索 `github` 时，前面真正连续包含 `github` 的记录排在前列；后面还会出现摘要中看不到 `github` 的长记录，例如 `"logging in through the user button"`、`"git status and hub configuration"`、`"good ideas that help us build better tools"`。
- 这些记录在旧实现中确实会被 `ScoreTerm → ScoreSubsequence` 判定为命中：旧逻辑只要原文按顺序零散出现 `g`、`i`、`t`、`h`、`u`、`b` 就接受，并不要求形成连续的 `github`。旧排序把这种子序列分数限制在 250–440，所以出现在连续匹配（560–1000）之后，表现正是“前面符合、后面出现不带关键字的记录”。
- `EncryptedHistoryStore.Search` 直接转交给 `ClipboardSearcher`，`RefreshResults` 每次重建结果列表，没有任何追加或缓存旧结果的路径；误命中全部来自搜索评分规则。

**修复：**

- 删除英文查询的有序子序列回退及 `ScoreSubsequence` / `IsPrintableAscii`。
- 每个关键词必须作为完整连续的字符串出现在规范化文本中；英文仍不区分大小写，中文与标点照常匹配，多个空格分隔的关键词仍要求全部命中且顺序不限。
- 保留原有评分层级：完全相等 > 开头命中 > 词边界命中 > 普通子串命中，在此之上叠加置顶、最近使用、使用次数的小幅排序加权。

**回归测试：**

- 新增 `Search_GitHub_ReturnsOnlyItemsContainingTheContiguousKeyword`：混合 URL、大小写不同的 `GitHub` 以及三类旧逻辑会误命中的长文本，搜索 `github` 只返回真正包含关键字的 2 条。
- 原子序列测试改为 `Search_DoesNotUseScatteredLetterSubsequenceMatching`：`gcm` 不再命中 `"git commit -m ..."`，只命中连续出现 `gcm` 的 `"gcm configuration"`。
- 新增 `MultiTermSearch_Strict_AllowsSeparateContiguousTermsInAnyOrder`：`git hub` 每个词都要连续出现，可匹配 `GitHub` 或分别出现 `git`、`hub` 的文本，不匹配只零散含这些字母的文本。
- 全部 **50 项**核心测试通过。

## 1.1.7 可配置搜索模式验证

**配置约定：**

- `config.json` 新增 `searchMode`，默认 `"fuzzy"`。`"fuzzy"` 恢复 1.1.5 的评分行为：连续命中（560–1000）始终排在英文有序子序列回退（250–440）之前；`"strict"` 保留 1.1.6 的只接受连续关键词行为。
- 旧配置没有 `searchMode` 字段时反序列化使用默认值 `"fuzzy"`，不改写也不需要用户手动迁移；`SettingsStore.LoadOrCreate` 为新配置写出的 JSON 包含 `"searchMode": "fuzzy"`。
- 解析时会 `Trim().ToLowerInvariant()`；只接受 `"fuzzy"` 或 `"strict"`，其他值抛出带字段名的 `SettingsException`，由 App 的配置热加载/启动路径继续使用上一次有效配置并提示。

**实现链路：**

- `AppSettings.SearchMode` 负责 JSON 解析与校验；`App.ToHistoryOptions` 映射为 `EchoClip.Core.Search.SearchMode` 枚举；`HistoryOptions.SearchMode` 默认 `Fuzzy`。
- `EncryptedHistoryStore.Search` 将当前 `_options.SearchMode` 传给 `ClipboardSearcher.SearchDocuments`；`ClipboardSearcher.Search/SearchDocuments` 新增可选的最后一个 `mode` 参数，默认 `SearchMode.Fuzzy`，保持旧调用方兼容。
- `ReloadSettings → ApplySettings → UpdateOptions` 更新存储中的模式，随后 `_palette.OnHistoryChanged()` 在面板打开时重新执行 `RefreshResults`，因此已打开面板会即时按新模式筛选和排序。

**测试覆盖（61 项全部通过）：**

- `Search_FuzzyIsDefault_AndKeepsLegacySubsequenceMatchesAfterContiguousOnes`：`gcm` 默认（等同显式 `Fuzzy`）结果为 `[gcm configuration, git commit …, grocery item]`；`Strict` 只有 `gcm configuration`。
- `Search_Strict_GitHub_ReturnsOnlyItemsContainingTheContiguousKeyword`：`strict` 下 `github` 只返回真正的两条连续命中；`Search_Fuzzy_GitHub_PutsRealMatchesFirstThenLegacySubsequenceMatches`：`fuzzy` 下前两条仍是真正的连续命中，三条旧的零散字母命中随后出现。
- `SearchModeOption_SwitchesBetweenFuzzyAndStrictAtRuntime`：同一存储实例搜索 `gcm` 默认返回 2 条；`UpdateOptions(Strict)` 后返回 1 条；再切回 `Fuzzy` 恢复 2 条。
- `SettingsStore_CreatesDefaultFileAndRoundTrips`、`SettingsStore_AcceptsCommentsTrailingCommasAndNormalizesHotkey`：新配置写出 `"fuzzy"`，缺少该字段的旧配置保持默认 `"fuzzy"`。
- `Settings_NormalizesSearchMode` 与 `SettingsStore_LoadsStrictSearchModeFromJson`：大小写与首尾空白归一化，JSON 中 `" STRICT "` 读取为 `"strict"`。
- `SettingsStore_RejectsInvalidValuesWithUsefulMessage` 新增 `"regex"`、`"exact"`、空字符串三种非法值，错误信息包含 `searchMode`。

## 本验证环境的限制

本次自动化进程运行在 Windows **低完整性级别（Low integrity，S-1-16-4096）**。已用独立 Win32 探针确认：`Shell_NotifyIconW(NIM_ADD)` 因 `ERROR_ACCESS_DENIED` 被资源管理器拒绝，不是结构体布局问题（`NOTIFYICONDATAW` 布局与 Windows SDK x64 一致，大小 976 字节）。因此以下依赖普通用户完整性上下文的路径无法在本会话中交互式验收，代码在普通桌面首次启动时会继续尝试：

- 托盘图标、左键打开面板、右键菜单及其中的清空确认/打开配置/退出。
- 写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的开机启动项。
- 真正的全局 `Alt+E` 按键触发（`RegisterHotKey` 已成功注册；本会话无法注入系统级按键，系统输入审批超时）。
- 管理员权限目标窗口拒绝模拟输入时的托盘气泡降级提示（剪贴板降级的逻辑分支已实现）。

应用在托盘不可用时不会崩溃：仍可通过独立实例信号打开面板，并继续使用全局快捷键、剪贴板采集、加密存储和粘贴；原因只写入本地日志。Release 构建不包含 Debug 构建的测试命令管道。
