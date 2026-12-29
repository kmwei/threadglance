# ThreadGlance · Codex 项目浮窗

用一个窄窗看哪些项目还在跑。点一整行就能回到对应的本地对话，点「已置顶」就能取消置顶。收起后只留一行状态。

[下载 Windows x64 单文件版](https://github.com/kmwei/threadglance/releases/download/v1.0.0/ThreadGlance.exe) · [发行页与校验值](https://github.com/kmwei/threadglance/releases/tag/v1.0.0) · [MIT](LICENSE)

A compact Windows overlay for Codex. Click a row to open its local chat. Pin, collapse, filter or change the theme from the title bar. The UI is in Chinese.

| 浅色 | 深色 |
| --- | --- |
| ![四个示例任务](docs/demo.png) | ![深色外观](docs/dark.png) |

图片来自演示模式，项目名和对话均为虚构。此项目由社区独立开发，与 OpenAI 无隶属关系。

## 开始使用

适用于 Windows 10 22H2 或 Windows 11 x64，需要 .NET Framework 4.8、系统自带的 Windows SQLite，以及注册了 `codex:` 协议的 Microsoft Store 版 OpenAI.Codex。请先运行一次桌面端并打开一个本地对话。

1. 把 `ThreadGlance.exe` 下载到固定目录，双击启动。首次默认在主屏右上角置顶，无需管理员权限。再次启动会把已有浮窗带到前面。
2. **单击任务行**。第一行是项目文件夹名和状态，下一行是对话标题。点击任一区域都按唯一对话 ID 打开，标题相同也能区分。将鼠标停在行上可查看较长的标题。
3. **点「已置顶」或「置顶」** 锁定或解除前置。拖动左上角的 Codex 标识移动浮窗。点尖括号或双击标识区收起及展开。
4. **点「…」** 切换只看运行中和待处理、切换深色外观，或把窗口移回主屏。默认显示四行，其他对话用滚轮查看。点右上角 × 即可退出，不会停止任何 Codex 任务。

程序没有自动启动项。关闭后删除 EXE 即可卸载。窗口位置、置顶、折叠、主题与筛选偏好保存在 `%LOCALAPPDATA%\ThreadGlance\appearance.txt`。删除此文件可恢复默认设置。

## 任务状态如何产生

- 后台每两秒读取本机 `state_5.sqlite`，按最近活动选取最多 64 个候选主对话，过滤归档和子代理。运行和待处理排在前面，最多展示 24 条。一个项目有多个对话时会出现多行。
- 读取 `session_index.jsonl` 尾部的改名索引，将最近的标题覆盖到显示名称上。优先使用 `CODEX_HOME`，缺省为 `%USERPROFILE%\.codex`。数据库另支持 `CODEX_SQLITE_HOME`。只支持本地目录。
- 改名索引最多读末尾 4 MiB，单次扫描会话文件最多回溯 8 MiB。根据开始、等待、完成、中断等事件推断状态，按文件大小和修改时间缓存结果。若事件不完整、长时间无更新或日志不可用，可能显示「未确认」。运行中超过 15 分钟没有新事件、待处理超过 12 小时会转为「未确认」。完成或中断 10 分钟后回到空闲。数据库暂不可用时保留上次列表并显示「待刷新」，自动重试。
- 状态来自本地事件推断。长工具调用、外部运行、远端对话、未记录的授权请求和未来的桌面版格式变化都可能影响准确性。这里显示的是 Codex 对话状态，独立运行的服务器或构建进程需要另行检查。

## 跳转与隐私

使用 [Codex 官方本地对话链接](https://learn.chatgpt.com/docs/app/commands#deep-links)。程序只接受规范 UUID，核实 Windows 将协议交给 OpenAI.Codex 后，交给系统打开 `codex://threads/<thread-id>`。不会模拟键盘输入、替你发送消息或安装 Hook。若系统关联不符，会提示检查默认应用。此处没有跳转到远程主机或其他发行渠道的逻辑。

只读查询任务元数据，在内存中识别本地日志的事件字段。程序没有网络客户端、后台服务、遥测或自更新，也不修改 Codex 配置。浮窗会显示真实的项目名和标题，屏幕共享前请先收起或退出。

## 本地构建

安装了 Windows .NET Framework 4.8 的系统可使用自带的 C# 编译器。PowerShell 中在仓库根目录执行以下命令。

```powershell
.\build.ps1 -Test
.\dist\ThreadGlance.exe --demo
```

`--demo` 只展示虚构数据，不连接本地数据库、启动对话或改写窗口设置。常规启动请去掉该参数。`tests` 中的测试使用临时合成数据库与文件，覆盖标题变更、任务状态、数据只读、深链限制及偏好持久化。单文件程序没有附带安装器或代码签名。

- `Monitor.cs` 读取本机 SQLite 和日志尾部
- `Window.cs` 提供 WPF 窗口、任务行、筛选和单实例唤起
- `Platform.cs` 负责深链和窗口偏好
- `Brand.cs` 构建时生成多尺寸任务栏图标

## 相关项目

[ThreadBeacon](https://github.com/ExDevilLee/codex-threadbeacon-windows) 提供主任务、子代理和用量等更完整的监测功能。[Ttokttok Pet](https://github.com/hyukjunlim/ttokttok-pet) 支持以桌宠气泡打开会话。本项目聚焦常驻的精简中文任务列表、直接跳转和显式置顶开关。
