# 在 Windows 上安装 Port Tray

需要 Windows 10 1703 或更新版本、64 位 Windows、PowerShell 7，以及系统 .NET Framework 4.8 的 C# 编译器。安装在当前用户目录，无需管理员权限。用 `pwsh` 打开项目目录后运行：

```powershell
./install.ps1
```

安装器从源码编译，将程序、图标、API 客户端和一份 skill 放到 `%LOCALAPPDATA%\PortTray`，在开始菜单创建「端口与后台」，启动托盘并通过 `ping` 验证就绪。如果通知区域没有直接显示图标，点任务栏的 **∧**。需要每次登录都运行，可在托盘右键菜单勾选「登录时启动」。

## 一份 skill，多个 Harness 入口

安装的正本是 `%LOCALAPPDATA%\PortTray\skills\background-register`。安装器为以下入口创建目录联接（Windows junction），不为各 Harness 复制独立版本：

| 入口 | 安装条件 |
| --- | --- |
| `~/.agents/skills/background-register`（Codex、DeepSeek Harness 等） | 总是创建 |
| `~/.yoncode/skills/background-register` | 已存在 YonCode 配置目录 |
| `~/.gemini/config/skills/background-register` | 已存在对应 Gemini 配置目录 |
| `~/.claude/skills/background-register`、`~/.workbuddy/skills/background-register` | 已存在对应 Harness 配置目录 |

已有同名但指向其他内容的入口不会被覆盖。后来安装新的 Harness，可重新运行安装器；在新会话或重新加载技能后使用。所有入口都写入 `%LOCALAPPDATA%\PortTray\entries\<id>.json`，所以托盘和不同 Harness 能追踪同一项任务。

验证本机入口：

```powershell
& "$env:LOCALAPPDATA/PortTray/api.ps1" '{"op":"ping"}'
Get-Item "$HOME/.agents/skills/background-register" | Select-Object LinkType, Target
```

## 更新与移除

更新前右键退出托盘。在检出的项目中运行 `git pull --ff-only`，再运行 `./install.ps1`。更新替换程序和共享 skill，保留登记。**退出托盘不会停止被追踪的任务**。

卸载时，先在托盘菜单取消「登录时启动」，再退出。移除开始菜单快捷方式和上表中确实指向本安装目录的联接，然后删除 `%LOCALAPPDATA%\PortTray` 中的程序文件和 `skills`。想保留登记就保留 `entries`。移除联接本身即可，不要递归删除联接指向的文件。

## 本地构建

```powershell
./build.ps1 -Test
pwsh -NoProfile -STA -File ./tests/on-demand.ps1
```

第一条命令检查 TCP/UDP 端点与 PID、筛选和界面渲染。第二条用临时面板检查按需启动：网页先返回 503，再返回 200，只有就绪后才触发打开；同时检查端口冲突和重复点击。生成物在忽略提交的 `build/` 内；界面预览包含本机信息，不要上传。
