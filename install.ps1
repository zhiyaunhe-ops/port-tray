#Requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$homeDir=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'PortTray'
$skill=[IO.Path]::GetFullPath((Join-Path $homeDir 'skills/background-register'))
$sourceSkill=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'skills/background-register'))
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$gate=$null
if ([Threading.Mutex]::TryOpenExisting("Local\PortTray.$sid",[ref]$gate)) {
    $gate.Dispose(); throw '请先右键「端口与后台」托盘图标并退出，再安装更新。登记不会丢失。'
}
& "$PSScriptRoot/build.ps1"
$roots=@("$HOME/.agents/skills")
foreach($r in @("$HOME/.yoncode/skills","$HOME/.gemini/config/skills","$HOME/.claude/skills","$HOME/.workbuddy/skills")) {
    if(Test-Path -LiteralPath (Split-Path $r -Parent)){$roots+=$r}
}
foreach($r in $roots) {
    $link=Get-Item -Force -LiteralPath (Join-Path $r 'background-register') -ErrorAction SilentlyContinue
    if ($link -and ($link.LinkType -notin 'Junction','SymbolicLink' -or $link.Target -notin $skill,$sourceSkill)) {throw "已有其他内容：$($link.FullName)。未替换。"}
}
$null=New-Item -ItemType Directory -Force -Path "$skill/scripts"
foreach($file in 'PortTray.dll','PortTray.ico','start.ps1','api.ps1'){Copy-Item -LiteralPath "$PSScriptRoot/build/$file" -Destination $homeDir -Force}
Copy-Item -LiteralPath "$sourceSkill/SKILL.md" -Destination $skill -Force
Copy-Item -LiteralPath "$sourceSkill/scripts/register.ps1" -Destination "$skill/scripts" -Force
foreach($r in $roots) {
    $null=New-Item -ItemType Directory -Force -Path $r
    $dest=Join-Path $r 'background-register';$link=Get-Item -Force -LiteralPath $dest -ErrorAction SilentlyContinue
    if($link -and $link.Target -eq $skill){continue}
    if($link){[IO.Directory]::Delete($link.FullName)}
    $null=New-Item -ItemType Junction -Path $dest -Target $skill
}
$pwsh=[IO.Path]::Combine($env:ProgramFiles,'PowerShell','7','pwsh.exe')
if(!(Test-Path -LiteralPath $pwsh)){$pwsh=(Get-Process -Id $PID).Path}
$arguments="-NoLogo -NoProfile -STA -WindowStyle Hidden -File `"$homeDir\start.ps1`""
$shell=New-Object -ComObject WScript.Shell
$shortcut=$shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Programs')) '端口与后台.lnk'))
$shortcut.TargetPath=$pwsh; $shortcut.Arguments=$arguments; $shortcut.WorkingDirectory=$homeDir
$shortcut.IconLocation="$homeDir\PortTray.ico,0";$shortcut.Save()
Start-Process -FilePath $pwsh -ArgumentList "$arguments -TrayOnly" -WorkingDirectory $homeDir -WindowStyle Hidden
$health=& "$homeDir/api.ps1" '{"op":"ping"}' | ConvertFrom-Json
if(!$health.ok -or $health.data.version -ne 1){throw '已安装，但托盘 API 未就绪。请从开始菜单打开「端口与后台」。'}
Write-Output "已安装：$homeDir"
