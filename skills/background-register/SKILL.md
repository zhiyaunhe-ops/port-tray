---
name: background-register
description: 在这台 Windows 机器上创建、迁移、修改或移除会在当前对话结束后继续运行的后台程序、定时同步、守护进程或登录启动项时，将其登记到「端口与后台」托盘。也用于补登记已有任务。一次性前台命令不需要登记。
---

交付后台任务时，让用户第二天也能在托盘的「已登记」里找到它。用本 skill 的 [register.ps1](scripts/register.ps1) 登记真实入口，不要另建一套清单。登记不会创建、启动、停止任务或开端口。

- 先核对实际执行的脚本或专用程序、所属工作区、启动机制。名称和用途写给用户看，Harness 填实际交付方（如 Codex、DSH、YonCode）；补录来源不明的旧任务，填「本机既有」。
- 给每个逻辑任务一个稳定的小写 ID；同一任务改端口、改入口、换调度或重新部署时，沿用该 ID 重写完整记录。先用下面的 `-List` 查旧值，保留仍有效的信息。
- 有任务计划就填完整任务路径（含开头的反斜杠），有 Windows 服务就填系统服务名。没有端口就不填；动态端口不要当固定端口。日志填路径，不填内容。可供用户停止任务的说明填 `-StopHint`。
- 有 Web UI 时，用 `-WebUiUrl` 填用户实际打开的完整 HTTP(S) 页面地址，保留子路径；修改任务时一并核对和回读。不要填 API、凭据或临时令牌，也不要根据端口号猜地址。自动发现的 Billion Context 代理面板不用登记瞬时端口。
- 用户希望点名称即可启动时，为独立监听回环 Web UI 的「按需」脚本登记 `-StartWith`，填实际使用的 Python、Node 或 PowerShell 7 解释器绝对路径。工作目录为 `-Workspace`，脚本为 `-Entry`，不接受额外启动命令或参数。不要为计划任务、服务或需要其他启动参数的脚本启用此选项。
- 用户需要从托盘停止时，独立的 Python、Node 或 PowerShell 脚本可选 `-StopMode process`；它会终止进程，不能保存数据。计划任务可选 `-StopMode task`，只结束正在执行的那一次。不适合硬停止、由其他守护程序自动拉起或共享入口的任务保留默认 `none`，填它自己的停止方法。
- 多台机器只登记在本机运行的部分。远端服务通过本机隧道访问时，说明本机这端的作用。不要登记口令、令牌、环境变量值、完整命令行或带凭据的 URL。

从 skill 目录运行 PowerShell 7。例如下面是参数示意，执行时替换为已核实的值：

```powershell
./scripts/register.ps1 -List
./scripts/register.ps1 -Id ledger-sync -Name '台账定时同步' -Purpose '每十分钟把本机台账同步到归档目录' `
  -Harness 'Codex' -Kind '定时' -Workspace 'D:\Work\ledger' -Entry 'D:\Work\ledger\sync.py' `
  -TaskPath '\LedgerSync' -Schedule '每 10 分钟' -Log 'D:\Work\ledger\logs\sync.log' `
  -StopHint '在任务计划程序中禁用 LedgerSync'
```

登记后用 `-List -Id ledger-sync` 回读，刷新托盘。登记只说明用途与归属；要宣称“已运行”，还要核对实际进程、监听端口或系统任务状态。真正移除任务后才用 `-Remove -Id ledger-sync` 注销；两轮定时执行之间、临时停机或编译失败都不要注销。

托盘在线时，可用安装目录的 `api.ps1` 查询：`& "$env:LOCALAPPDATA/PortTray/api.ps1" '{"op":"get","id":"ledger-sync"}'`。只有用户明确要求停止具体任务时才使用停止 API：先 `prepareShutdown` 展示对象及影响，再用同一个 `id` 和返回的 `target` 执行 `shutdown`。目标变化或停止失败就报告，不自动重试。
