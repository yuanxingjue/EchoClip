# EchoClip

Windows 11 原生、Alfred 风格的**本地加密剪贴板历史**。复制任意纯文本后，按默认快捷键 `Alt+E` 唤起浮动面板，输入关键词、用方向键选择、回车即可粘贴回原来的窗口。当前版本 **1.1.7**，默认深色皮肤，支持在配置文件中调整主题、背景不透明度与搜索匹配方式。

![EchoClip 浮动面板](docs/screenshots/palette.png)

## 功能

- **Windows 11 原生**：C# / .NET 10、WinUI 3 / Windows App SDK、Win32 互操作；不使用 Electron、Tauri 或 WebView。
- **Alfred 式操作**：即时搜索、方向键选择、`Enter` 粘贴、`Tab` 固定动作列表、`F4` 全文预览、`Esc` 关闭并恢复焦点。
- **无闪烁、无渐变唤起**：面板在屏幕外保持已合成状态，且亚克力底材始终保持 Active（不进入浅色 Fallback）；打开时把已绘制好的一整帧移到目标位置，不再先显示空白透明窗口，也不会在窗口出现后再渐变到最终底色。结果行在同一帧直接出现，不做淡入。
- **准确的省略号**：只有当可见字符确实超过摘要长度时才追加 `…`；换行、连续空格或首尾空白的折叠不会被误判为截断，短文本不会带省略号。
- **只采集纯文本**：读取 Unicode 剪贴板文本并丢弃富文本格式；图片、文件和纯 HTML 剪贴板不记录。
- **可配置的搜索匹配**：`searchMode` 默认为 `"fuzzy"`，沿用 1.1.5 的行为：完整连续关键词命中始终排在前面，英文查询在没有连续命中时还允许有序子序列回退（例如 `gcm` 可以匹配 `git commit -m`）。设为 `"strict"` 则采用 1.1.6 的严格规则，只接受连续完整关键词，`github` 不会命中只零散包含这些字母的长文本。中文始终要求连续匹配，英文不区分大小写；多个关键词需全部命中，顺序不限。
- **可靠的粘贴路径**：记录唤起前的前台窗口，恢复并确认焦点后才发送 `Ctrl+V`；不向不确定的窗口盲目粘贴。
- **去重与整理**：同内容合并复制次数；置顶优先；最近使用/复制时间与使用次数参与排序。非置顶记录默认最多 500 条、90 天未活动自动清理。
- **本地加密**：SQLCipher 全库加密，随机 256 位数据库密钥由 Windows DPAPI 当前用户范围保护；无明文搜索索引落盘。
- **深色外观与可调透明度**：默认 `dark` 深色皮肤；可在配置中切换 `light` 或设置 `opacity`（0.30–1.0）调整面板背景透明程度，文字和图标保持不透明。1.1.5 起在预渲染与激活阶段都使用无内置着色的 Active 亚克力底材，`opacity` 会真正透出桌面/后方窗口；系统关闭透明效果时则使用与主题一致的不透明回退底色。
- **无描边的统一边缘**：1.1.3 移除了不透明 DWM 边框和系统圆角描边，由 XAML 圆角透明表面直接绘制到窗口边缘。正常启用亚克力时，四个圆角之外完全透明并露出真实桌面，不再出现浅色回退底；主体与四边使用同一 alpha。
- **配置驱动**：无需设置界面，JSON 文件修改后自动热加载；默认 `Alt+E` 可在配置中更换，主题和透明度也会即时生效。
- **托盘常驻**：托盘菜单提供打开面板、暂停/恢复记录、清空全部历史、打开配置文件和退出；应用单实例运行。
- **自包含发布**：`dist/EchoClip` 无需预装 .NET 或 Windows App Runtime。

![动作列表](docs/screenshots/actions.png)

![全文预览](docs/screenshots/preview.png)

暗色面板在 `"opacity": 0.80` 下叠在浅色窗口上方的效果（体现背景真正透出；文字保持完全不透明）：

![深色面板 0.80 不透明度](docs/screenshots/opacity-080.png)

## 快速开始

1. 保持发布目录完整，双击其中的 `EchoClip.exe`。
2. 首次启动会在 `%LOCALAPPDATA%\EchoClip` 创建配置、数据库、密钥和日志，并请求开机启动。正常启动后没有主窗口，只在托盘常驻。
3. 在任意应用复制文本，按 `Alt+E`；输入关键词后按 `Enter` 粘贴到原窗口，或按 `Tab` 进入动作列表。
4. 右键托盘图标可暂停记录、清空历史或打开配置文件。

如果 `%LOCALAPPDATA%` 不可写，或希望使用便携数据目录，可用：

```powershell
.\EchoClip.exe --data-dir "D:\EchoClipData"
```

发布目录可放在任意固定位置；开机启动项会记录当前可执行文件路径，移动目录后请再次运行一次。

## 键盘操作

| 按键 | 作用 |
|---|---|
| `↑` / `↓` | 切换选中项（首尾循环） |
| `Enter` | 恢复原窗口并粘贴所选文本 |
| `Ctrl+Enter` | 仅把内容放入系统剪贴板，不自动粘贴 |
| `Tab` | 对选中内容打开固定动作列表 |
| `F4` | 展开 / 收起完整文本预览 |
| `Esc` | 动作列表内返回搜索；主面板中关闭并恢复原窗口焦点 |
| 再次按快捷键 | 关闭面板并恢复原窗口焦点 |
| 点击其他窗口 | 关闭面板，不执行粘贴，也不修改剪贴板 |
| 双击结果 | 等同于 `Enter` 粘贴 |

动作列表内：

- `粘贴到前台应用`：恢复原窗口并发送 `Ctrl+V`。
- `仅复制到剪贴板`：关闭面板并恢复焦点，不发送粘贴。
- `置顶这条文本` / `取消置顶`：置顶内容不被数量/时间清理。
- `查看完整文本` / `收起全文预览`：也可用 `F4`。
- `删除这条记录`：从加密历史中永久删除。

使用中文输入法时，组字期间的 `Enter`、方向键先交给输入法候选窗口；组字结束后按键才用于面板操作。

## 配置

配置文件位置：`%LOCALAPPDATA%\EchoClip\config.json`（使用 `--data-dir` 时位于该目录下）。首次启动会生成下面这份**完整默认配置**，其中已经包含当前支持的全部配置项：

```json
{
  "hotkey": "Alt+E",
  "startWithWindows": true,
  "maxHistoryItems": 500,
  "retentionDays": 90,
  "maxTextLength": 100000,
  "theme": "dark",
  "opacity": 0.94,
  "searchMode": "fuzzy"
}
```

### 配置项一览

| 字段 | JSON 类型 | 默认值 | 支持的内容 | 说明 |
|---|---|---|---|---|
| `hotkey` | 字符串 | `"Alt+E"` | 至少一个修饰键 + 一个主键，格式见下方“快捷键格式” | 全局快捷键。大小写不敏感，保存后自动规范化为 `Ctrl`、`Alt`、`Shift`、`Win` 的顺序并重新注册。 |
| `startWithWindows` | 布尔值 | `true` | `true` / `false` | 是否写入当前用户的开机启动项 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`。 |
| `maxHistoryItems` | 整数 | `500` | `1`–`100000` | **非置顶**记录的最大数量；置顶记录不参与该上限。 |
| `retentionDays` | 整数 | `90` | `0`–`3650` | 非置顶记录按最近复制/使用时间保留的天数；`0` 表示不按时间清理。 |
| `maxTextLength` | 整数 | `100000` | `1`–`5000000` | 单条文本最大**字符数**；超过上限的内容整体跳过并给出托盘提示，绝不截断保存。 |
| `theme` | 字符串 | `"dark"` | `"dark"` / `"light"` | 界面皮肤。只接受深色或浅色，不跟随系统主题；忽略大小写与首尾空白。 |
| `opacity` | 数字 | `0.94` | `0.30`–`1.0`（含边界） | 面板**背景**不透明度：`1.0` 完全不透明，数值越小越透明。文字、图标保持不透明。 |
| `searchMode` | 字符串 | `"fuzzy"` | `"fuzzy"` / `"strict"` | 搜索匹配方式，含义见下方“搜索模式”。忽略大小写与首尾空白。 |

除上述 8 项外，没有其他受支持的配置项；未知字段不会生效。JSON 类型必须匹配：字符串要加双引号，布尔值写 `true` 或 `false`，数值不要加引号。

### 快捷键格式（`hotkey`）

- **修饰键**：`Alt`、`Ctrl`（也可写 `Control`）、`Shift`、`Win`（也可写 `Windows`）。至少需要一个，可以组合；同一个修饰键不能重复。
- **主键（只能有一个）**：
  - 字母 `A`–`Z`、数字 `0`–`9`、功能键 `F1`–`F24`；
  - 命名按键：`Space`、`Enter` / `Return`、`Tab`、`Backspace`、`Insert`、`Delete`、`Home`、`End`、`PageUp`、`PageDown`、`Up` / `Down` / `Left` / `Right`、`Escape` / `Esc`、`Minus`、`Equal`、`Comma`、`Period`、`Slash`、`Backtick`、`Semicolon`、`Apostrophe`、`LeftBracket`、`RightBracket`、`Backslash`。
- 各部分用 `+` 连接，例如 `"Alt+E"`、`"Ctrl+Shift+V"`、`"Win+Space"`、`"Alt+F2"`。修饰键不能单独作为主键，单独一个主键也不合法。

### 搜索模式（`searchMode`）

| 值 | 匹配规则 |
|---|---|
| `"fuzzy"`（默认） | 沿用 1.1.5 的行为：连续完整的关键词命中排在前面；英文查询在没有连续命中时，允许按顺序零散出现的字母作为回退。例如 `gcm` 可以匹配 `git commit -m`。`github` 也会先返回真正含有 `github` 的记录，再返回只零散包含 `g i t h u b` 的长文本。 |
| `"strict"` | 1.1.6 的严格规则：每个关键词都必须连续完整出现。例如 `github` 只返回真正含有 `github` 的记录，`gcm` 只匹配连续出现 `gcm` 的文本。 |

两种模式下，中文都要求连续匹配，英文不区分大小写；多个空格分隔的关键词必须全部命中，各关键词出现的顺序不限。

### 修改、热加载与校验

- 支持 JSON 的 `//` 单行注释和尾随逗号。字段名读取时不区分大小写，推荐使用表中的 camelCase 写法。
- 保存后自动热加载，无需重启：
  - `theme`、`opacity` 即时应用到已打开的面板；
  - `searchMode` 改变后，已打开面板的结果立即按新模式重新筛选和排序；
  - `hotkey` 立即重新注册；若新快捷键被其他程序占用，会提示并继续使用旧快捷键；
  - `startWithWindows` 立即更新开机启动项；
  - `maxHistoryItems`、`retentionDays` 缩短后会立即清理超出限制的非置顶记录；`maxTextLength` 影响后续采集。
- 启动时若配置文件无效，会使用默认配置并给出托盘提示；运行中无效的新配置会被拒绝并继续使用上一次有效配置，同时提示原因。无效情况包括：JSON 语法错误、类型不匹配、数值越界（如 `opacity: 0.1`）、不支持的 `theme` 值、不支持的 `searchMode` 值（如 `"exact"`）以及无法解析的快捷键。若新快捷键格式有效但被其他程序占用，会单独提示并保留旧快捷键，其余有效配置仍会应用。
- 旧版配置缺少字段时自动采用该项默认值保持兼容：缺少 `theme`、`opacity`、`searchMode` 时分别为 `"dark"`、`0.94`、`"fuzzy"`。

`opacity` 依赖 Windows 11 的亚克力（DesktopAcrylic）背景。1.1.5 起使用自定义的 `ClearAcrylicBackdrop`：`DesktopAcrylicController` 始终保持 Active，`TintOpacity` 和 `LuminosityOpacity` 都设为 0，仅提供桌面模糊；主题底色和透明度完全由面板自身的 XAML 表面按 `opacity` 绘制。因此在浅色窗口上方，`opacity: 0.80` 会明显透出后方的浅色内容，`opacity: 0.30` 会更加透明。

极低透明度叠在浅色窗口上方时，白色文字与背景的对比度会下降；建议日常使用 `0.75–0.95`。在极少数不支持桌面亚克力的环境中，面板会退化为不透明底色以保证可读性，此时 `opacity` 不再产生透明效果。

> **注意：** `Alt+E` 是全局占用。EchoClip 运行时，其他应用原本的 `Alt+E` 组合键不会到达它们。这是全局唤起键的预期行为；如冲突请在配置中改用其他组合。

数据位置（`%LOCALAPPDATA%\EchoClip\`）：

| 路径 | 用途 |
|---|---|
| `config.json` | 普通 JSON 配置，不含剪贴板内容或密钥。 |
| `data\history.db` | SQLCipher 全库加密的剪贴板历史和元数据。 |
| `data\history.db-wal`、`history.db-shm` | SQLite 运行时文件；WAL 同样由 SQLCipher 加密。 |
| `data\db.key` | 经 Windows DPAPI 当前用户保护的随机数据库密钥，Base64 文本。 |
| `logs\app.log` | 诊断日志，只记录事件、错误码和路径，不记录剪贴板正文。 |

## 隐私与安全

- 数据库使用 **SQLCipher** 页级加密（含正文、哈希、时间与置顶信息），并非只对正文列做加密。
- 随机 256 位密钥由 **Windows DPAPI `CurrentUser`** 保护；密钥不写入配置文件或日志，也不需要口令。Windows 用户配置或密钥文件丢失后旧历史不可恢复，这是预期行为。
- 搜索使用仅在进程内存中保存的规范化文本，不在磁盘生成明文 FTS 索引或预览缓存；应用退出后内存释放。
- 写入所选内容时只写入 Unicode 纯文本格式；不会把原先的 HTML/RTF 富文本重新带回剪贴板。
- 遵守剪贴板所有者的排除标记：`ExcludeClipboardContentFromMonitorProcessing`、`CanIncludeInClipboardHistory = 0`、`Clipboard Viewer Ignore`。
- 托盘可暂停记录；可删除单条或清空全部历史。清空使用 `secure_delete`、截断 WAL 与 `VACUUM` 压实数据库。
- **威胁模型边界：** 加密保护的是磁盘上及其他 Windows 账户无法读取的历史；应用运行时必须在内存中持有解密文本，因此无法防御以当前用户身份运行的恶意软件、键盘记录器或已取得当前登录会话的攻击者。未实现 Windows Hello、主密码或云同步。
- 不能可靠识别所有密码管理器。排除标记取决于复制内容的程序是否设置；请对不合作的敏感应用使用“暂停记录”。

## 已知限制

- 当前版本仅支持纯文本（Unicode 文本剪贴板格式）。图片、文件列表、仅富文本/HTML 的剪贴板不记录。
- 自动粘贴依赖目标应用响应模拟的 `Ctrl+V`。普通用户权限的 EchoClip 无法向管理员权限窗口注入输入；原窗口不明确、已关闭、失焦或拒绝输入时，内容仍保留在剪贴板，应用提示手动按 `Ctrl+V`。
- 搜索暂不支持拼音、正则、OCR、语义搜索或插件式工作流；动作列表是固定的五种操作。
- 目标是 Windows 11 x64。没有云同步或多设备共享。
- 托盘图标要求正常的交互式 Windows 桌面和资源管理器。极少数受限/低完整性会话会拒绝 `Shell_NotifyIcon`；此时应用继续运行（快捷键、采集、加密和粘贴可用），并只写日志，不会崩溃。

## 实现结构

| 路径 | 说明 |
|---|---|
| `.github/workflows/ci.yml` | GitHub Actions：在 `windows-latest` 上运行核心测试并构建 WinUI 应用。 |
| `.github/pull_request_template.md` | Pull Request 验证清单。 |
| `.editorconfig`、`.gitattributes`、`.gitignore` | 跨编辑器格式约定、换行/二进制规则和构建产物忽略规则。 |
| `CHANGELOG.md`、`CONTRIBUTING.md`、`SECURITY.md` | 版本变更记录、贡献指南和安全报告说明。 |
| `src/EchoClip` | WinUI 3 应用、浮动面板、托盘消息窗口、全局快捷键、剪贴板读取、焦点恢复与粘贴、配置热加载。 |
| `src/EchoClip.Core` | 独立的核心库：SQLCipher 存储、DPAPI 密钥、设置校验、快捷键解析、搜索与排序。 |
| `tests/EchoClip.Core.Tests` | 61 项 xUnit 测试。 |
| `tools/PasteTarget`、`tools/DevLauncher`、`tools/TrayProbe` | 开发验证辅助工具，不随发布目录分发。 |
| `scripts/publish.ps1` | 运行测试并生成 Release 自包含发布目录。 |
| `docs/VERIFICATION.md` | 本次实际验证内容、结果与环境限制。 |

核心库不引用 WinUI，可单独测试；WinUI 窗口只负责呈现与键盘流程。全局快捷键通过 `RegisterHotKey` 实现，不使用键盘钩子。

## 构建与测试

要求：.NET 10 SDK、Windows 11；建议安装 Visual Studio Build Tools（含 Windows SDK 10.0.26100 相关组件）以保证 WinUI 3 构建组件完整。NuGet 包会从 `NuGet.Config` 的 `nuget.org` 源还原。

```powershell
# 仅测试核心
dotnet test tests\EchoClip.Core.Tests\EchoClip.Core.Tests.csproj -c Release

# 测试 + 自包含发布到 dist\EchoClip
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1
```

发布脚本会优先使用仓库内或上层工作区容器中的 `.tools\dotnet` 本地 SDK，否则回退到 `PATH` 中的 `dotnet`；对应的 NuGet 与构建缓存写入该 `.tools`，临时目录写入同级的 `.tmp`。`.tools`、`.tmp`、`dist` 已在 `.gitignore` 中忽略，不进入版本控制。

Debug 构建包含仅供本地 UI 自动化验证的命令管道，只有同时使用 `--dev-capture` 启动才会开启；Release 构建完全不编译该管道。运行发布脚本后，仓库的 `dist\EchoClip` 中会生成可直接运行的自包含目录，可自行压缩后发布到 GitHub Releases。

## 持续集成

`.github/workflows/ci.yml` 在 push 到 `main`、Pull Request 或手动触发时运行：

1. 在 `windows-latest` 上安装 .NET 10 SDK；
2. 运行 `EchoClip.Core.Tests`；
3. 以 `Release|x64` 构建 WinUI 3 应用。

项目结构遵循常见 GitHub .NET 仓库约定：仓库根目录直接放置 `README.md`、解决方案、CI 工作流、变更记录、贡献与安全说明等元数据，源码位于 `src/`，测试位于 `tests/`，文档位于 `docs/`。
