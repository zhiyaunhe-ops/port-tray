# Port Tray · 端口与后台

昨天留在后台的 Python 同步脚本，今天还在跑吗？在 Windows 托盘里点开 **端口与后台**，输入脚本名或端口号，就能看到进程、启动线索和实际绑定的端点。对于两次执行之间没有 PID 的定时任务，也能按登记名找到用途、调度和日志位置。

## 安装

在 Windows 的 PowerShell 7 中运行：

```powershell
git clone https://github.com/zhiyaunhe-ops/port-tray.git
cd port-tray
./install.ps1
```

安装后单击托盘图标，或从开始菜单打开「端口与后台」。安装器同时给本机支持的 Harness 派发共享 skill。见 [安装、更新与卸载](install.md)。

## 从端口查进程，从登记查用途

- **端口占用**：列出 IPv4 / IPv6 的 TCP 监听和 UDP 绑定，勾选后也显示 TCP 连接及对端。按端口或 PID 可以精确筛选。
- **后台程序**：查 Python、Node、PowerShell 等进程的脚本入口、父进程链和监听端口。**启动来源**列出可读取的计划任务、登录启动项和 Windows 服务；选择计划任务可看上次和下次运行时间。
- **已登记**：显示项目、用途、交付它的 Harness、入口、调度和日志路径。这些信息在进程退出后仍保留。实际 PID 和端点每次查询重新核对；预设端口不会被当作在线证据，共享脚本也不单凭文件名认领。
- **Billion Context**：列出检测到的代理和本机面板。没有运行的总览可以通过登记保留入口。

按 **F5** 刷新，**Ctrl+F** 筛选，关闭窗口回到托盘。只有打开窗口、手动刷新或 API 请求时才扫描。程序不启动 HTTP 服务器。

**单击蓝色带下划线的名称**即可打开 Web UI；鼠标移到链接上会变成手形。点 PID、端口或状态只选中该行。也可以选中后按 **Enter**。Billion Context 的代理面板随实际监听端口更新；其他面板用 `-WebUiUrl` 登记完整页面地址。

想让未运行的本机面板也能点开？对自行监听回环地址的**独立按需脚本**，登记时同时指定解释器，例如：

```powershell
& "$env:LOCALAPPDATA/PortTray/skills/background-register/scripts/register.ps1" `
  -Id project-panel -Name '项目面板' -Purpose '查看项目运行记录' -Harness 'Codex' -Kind '按需' `
  -Workspace 'D:\Work\project' -Entry 'D:\Work\project\panel.py' `
  -WebUiUrl 'http://127.0.0.1:8080/dashboard/' -StartWith 'D:\Work\project\.venv\Scripts\python.exe'
```

第一次点击会在登记的工作区启动脚本；已有实例则复用。托盘确认该进程持有监听端口，并收到页面的 HTTP 成功响应（或登录质询）后才打开浏览器。端口被其他进程占用、启动失败或 20 秒内网页仍未就绪时，窗口底部会说明原因。仅登记 Web UI 地址不会授予启动权限。

## 让 Harness 在交付后台任务时登记

共享的 [background-register skill](skills/background-register/SKILL.md) 负责登记、更新和注销。一个逻辑任务沿用同一个 ID；日志只登记路径。登记存放在当前用户的本机目录，不进入项目仓库。托盘未运行时也可以登记。

初始状态只读。需要托管停止时，登记方可以显式选择：

- `process`：限以绝对路径直接启动且能唯一归属的 Python、Node 或 PowerShell 脚本。确认后**终止进程**，不保证保存数据；有活动子进程时拒绝操作。
- `task`：结束指定计划任务**本次运行实例**，保留后续调度。单独派生的后台进程可能继续运行。

在「已登记」选择任务，点「停止…」先看目标和影响。未登记的 PID、端口、系统计划任务以及只读记录均不能用作停止目标。

## 本机 API

托盘通过当前 Windows 用户和登录会话专属的**命名管道**接受 UTF-8 JSON，每行一个请求，每次连接一个应答。用随安装提供的客户端即可调用：

```powershell
$api = "$env:LOCALAPPDATA/PortTray/api.ps1"
& $api '{"op":"list"}'                     # 已登记任务及本次观测
& $api '{"op":"ports","port":8080}'        # 占用该本地端口的端点与 PID
& $api '{"op":"get","id":"ledger-sync"}'  # 一项登记的用途、日志及实时状态
```

`get` 的 `data.Registration` 是登记资料，`data.MatchedPids` 和 `data.Endpoints` 来自实际扫描。`list`、`ports` 和 `snapshot` 返回 `data.Rows`、`data.Time`、`data.Warnings`；`snapshot` 包含未登记的发现项。读取不完整时先看 `Warnings`。`ping` 返回 API 版本。失败返回 `{"ok":false,"error":"…"}`。

停止分两次调用。先预览：

```powershell
$plan = & $api '{"op":"prepareShutdown","id":"ledger-sync"}' | ConvertFrom-Json
if (!$plan.ok) { throw $plan.error }
$plan.data.description
```

确认这是要停止的任务，再提交同一目标：

```powershell
$request = @{ op='shutdown'; id=$plan.data.id; target=$plan.data.target } | ConvertTo-Json -Compress
& $api $request
```

执行前重新核对入口和进程创建时间，或计划任务的实例 GUID。进程重启、PID 被复用或目标变化时，旧请求失效。停止成功后检查目标退出；若响应超时，先查询现状，不要盲目重试。

其他语言可连接 `\\.\pipe\PortTray.v1.<用户 SID>.<会话 ID>`，发送一行不超过 8 KiB 的 JSON。管道拒绝远程客户端，并以当前用户的普通权限工作。相同用户下运行的程序可以读取本机清单和调用已启用的停止操作，因此只为适合被自动化停止的任务开启该能力。

读取 Web UI 时，`Registration.webUiUrl` 是显式登记的地址，行上的 `Url` 是当前匹配的网页地址。离线时 `Url` 仍可为 `null`；`StartPanelId` 标识点击后可启动或等待就绪的登记项。

[MIT 许可证](LICENSE)
