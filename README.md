# ThreadGlance · Codex 项目与聊天浮窗

两个窄窗可以同时留在屏幕上。**左侧按最近使用顺序找聊天，右侧优先看还在跑的项目。** 单击整行就能切换对话。两边可以分别置顶、折叠和滚动。

[中英双语预览 · Preview](https://kmwei.github.io/threadglance/) · [下载 Windows x64 单文件版](https://github.com/kmwei/threadglance/releases/download/v1.1.1/ThreadGlance.exe) · [发行页与校验值](https://github.com/kmwei/threadglance/releases/tag/v1.1.1) · [MIT](LICENSE)

Two floating panels for Codex on Windows. Search the desktop sidebar’s recent chats and follow active local projects side by side. Click a row to switch conversations. Each panel can be pinned or collapsed independently. The UI is in Chinese.

![最近聊天与运行中的项目并排显示](docs/chats-light.png)

<details>
<summary>深色外观</summary>

![深色外观下的最近聊天和项目](docs/chats-dark.png)

</details>

图片来自演示模式，项目名和聊天标题均为虚构。此工具由社区独立开发，与 OpenAI 无隶属关系。

## 开始使用

适用于 Windows 10 22H2 或 Windows 11 x64，需 .NET Framework 4.8、系统自带的 Windows SQLite，以及注册了 `codex:` 协议的 Microsoft Store 版 OpenAI.Codex。请先打开桌面端，并展开含「最近」的聊天侧栏。下载 `ThreadGlance.exe` 到固定目录，双击启动。无需管理员权限。升级时请先退出旧版，再替换 EXE，旧项目窗偏好会保留。

| 操作 | 效果 |
| --- | --- |
| 单击「最近聊天」中的任意一行 | 打开对应聊天，同名项按侧栏顺序显示序号。鼠标停留可看完整标题 |
| 点放大镜或在聊天窗按 `Ctrl+F` | 按标题过滤，支持中文及不区分大小写的英文。按回车打开第一项，按 `Esc` 清空并收起搜索 |
| 点项目窗的气泡图标 | 显示或隐藏最近聊天，隐藏时暂停读取侧栏 |
| 点任一窗口的「已置顶」或「置顶」 | 单独切换该窗口是否前置 |
| 点任一窗口的尖括号或双击左侧标识 | 只收起或展开该窗口 |
| 拖动项目窗左上角 | 默认两个窗口一起移动，空间不足时自动换边 |
| 拖动聊天窗左上角 | 将它分离摆放。点项目窗「…」里的「聊天窗跟随项目窗」可重新并排 |
| 点项目窗「…」里的「紧凑宽度」 | 两个窗口同时切换宽度。默认紧凑，每窗可见宽度 260，取消勾选恢复到 342。使用 Windows 逻辑像素，字号和可见行数不变 |
| 点项目窗的「…」 | 切换深色外观、仅显示活跃项目，或移回主屏右上角。任务筛选不影响聊天列表 |
| 点聊天窗 × | 只隐藏聊天窗 |
| 点项目窗 × | 退出程序，不会停止 Codex 任务 |

再次启动程序会唤起已有窗口。偏好（位置、宽度、置顶、折叠、主题、筛选、显隐和跟随状态）保存在 `%LOCALAPPDATA%\ThreadGlance\appearance.txt` 和 `chats.txt`。关闭程序后删除这两个文件可以重置。不安装自启项，删除 EXE 即可卸载。

## 最近聊天

- 桌面端运行且侧栏可用时，通过 Windows UI Automation 读取官方应用「聊天历史记录 → 最近」列表中的聊天按钮。约每四秒刷新一次，保留侧栏顺序与重名行。识别到当前行就会标记「当前」。最小化后可以沿用同一窗口最近一次读到的列表。
- 单击后重新确认应用身份、窗口、列表范围、控件运行时标识和完整标题，再调用该行的默认打开动作。若列表已重建或目标不再唯一，会提示刷新后重选。不会根据相似标题跳转，不会代替用户键入或发送消息。
- 列表仅展示桌面端当前提供的项目。支持简体中文和英文的已知侧栏结构。侧栏折叠、界面版本不同、多窗口导致目标不唯一、首次启动时应用已最小化等情况可能使侧栏不可用。此时顶部显示「本机」，按本地数据库的最近使用时间读取最多 200 条未归档主对话。可以搜索本机项目名，切换后标记「刚打开」。
- 没有登录个人账号或拉取云端完整历史的功能。若找不到某条聊天，请先在桌面端检查它是否列在「最近」。窗口标题、同名序号、搜索词和对话内容不会保存到偏好文件。

## 项目状态

- 每两秒只读查询 `state_5.sqlite`，从最近 64 个候选主对话中过滤归档和子代理。将运行和待处理排前，最多展示 24 条。一个项目可以有多个对话。第一行是项目文件夹名和状态，下一行是对话标题。优先使用 `CODEX_HOME`，缺省为 `%USERPROFILE%\.codex`。数据库另支持 `CODEX_SQLITE_HOME`。
- 从 `session_index.jsonl` 末尾 4 MiB 读取改名索引。任务状态来自本机事件，每次最多向前回查单个会话日志的 8 MiB。运行中超过 15 分钟无新事件、待处理超过 12 小时会转为「未确认」。完成或中断 10 分钟后回到空闲。数据库暂不可用时保留上次列表并标明「待刷新」。
- 这里跟踪的是对话状态。长工具调用、独立运行的服务器、远端任务和桌面端数据格式变化可能影响显示。请以实际应用和任务执行结果为准。

## 跳转与隐私

项目窗和「本机」列表使用 [Codex 官方本地对话链接](https://learn.chatgpt.com/docs/app/commands#deep-links)。程序只接受规范 UUID，先核实 Windows 将协议交给 OpenAI.Codex，再打开 `codex://threads/<thread-id>`。侧栏模式直接调用官方程序中的聊天行。

程序没有网络客户端、后台服务、遥测、Hook 或自更新，不修改 Codex 数据。点击后由官方客户端加载会话。浮窗会显示真实项目名和标题，屏幕共享前请先收起或退出。

## 本地构建与测试

在 PowerShell 中进入仓库根目录，使用 Windows .NET Framework 自带的 C# 编译器。

```powershell
.\build.ps1 -Test
.\dist\ThreadGlance.exe --demo
```

`--demo` 只展示虚构数据，不读取侧栏或本地数据库，不启动对话或改写窗口偏好。常规启动请去掉该参数。发行程序没有安装器或代码签名。

可选的图形测试需要 Windows PowerShell 5.1 和交互式桌面。请先退出已打开的演示窗口，再运行 `.\tests\DemoCheck.ps1`。它会启动单独的模拟实例，验证两个窗口的位置、置顶、折叠、搜索及切换。它不会操作真实对话。

- `Monitor.cs` 读取本机 SQLite 和日志尾部
- `Sidebar.cs` 定位桌面应用中「最近」的聊天按钮并重新验证点击目标
- `ChatFeed.cs` 在后台串行刷新和激活，防止重复点击排队
- `Window.cs` 与 `ChatWindow.cs` 提供 WPF 双窗、搜索和单实例唤起
- `Platform.cs` 负责本地深链和窗口偏好
- `Brand.cs` 在构建时生成多尺寸图标

## 相关工具

切换对话后想核对 AI 的结果？试试同一作者的 [AI Handoff Lab](https://kmwei.github.io/ai-handoff-lab/)，在浏览器中检查表格、引文、字幕和日程。

[ThreadBeacon](https://github.com/ExDevilLee/codex-threadbeacon-windows) 提供主任务、子代理和用量监测。[Ttokttok Pet](https://github.com/hyukjunlim/ttokttok-pet) 支持通过桌宠气泡打开会话。ThreadGlance 聚焦中文双窗、直接跳转和独立置顶。
