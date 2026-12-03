[CmdletBinding(DefaultParameterSetName='Write')]
param(
    [Parameter(Mandatory,ParameterSetName='Write')][Parameter(Mandatory,ParameterSetName='Remove')][Parameter(ParameterSetName='List')]
    [ValidatePattern('^[a-z0-9][a-z0-9-]{0,63}$')][string]$Id,
    [Parameter(Mandatory,ParameterSetName='Write')][string]$Name,
    [Parameter(Mandatory,ParameterSetName='Write')][string]$Purpose,
    [Parameter(Mandatory,ParameterSetName='Write')][string]$Harness,
    [Parameter(Mandatory,ParameterSetName='Write')][ValidateSet('常驻','定时','按需','登录启动')][string]$Kind,
    [Parameter(Mandatory,ParameterSetName='Write')][string]$Workspace,
    [Parameter(Mandatory,ParameterSetName='Write')][string]$Entry,
    [Parameter(ParameterSetName='Write')][string]$TaskPath,
    [Parameter(ParameterSetName='Write')][string]$ServiceName,
    [Parameter(ParameterSetName='Write')][string]$Schedule,
    [Parameter(ParameterSetName='Write')][string]$Log,
    [Parameter(ParameterSetName='Write')][string]$WebUiUrl,
    [Parameter(ParameterSetName='Write')][string]$StartWith,
    [Parameter(ParameterSetName='Write')][ValidateRange(1,65535)][int[]]$Ports,
    [Parameter(ParameterSetName='Write')][string]$StopHint,
    [Parameter(ParameterSetName='Write')][ValidateSet('none','process','task')][string]$StopMode='none',
    [Parameter(Mandatory,ParameterSetName='Remove')][switch]$Remove,
    [Parameter(Mandatory,ParameterSetName='List')][switch]$List
)
$ErrorActionPreference='Stop'
$root=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'PortTray/entries'
if ($Id) {
    if ($Id -cnotmatch '^[a-z0-9][a-z0-9-]{0,63}$' -or $Id -match '^(con|prn|aux|nul|com[1-9]|lpt[1-9])$') { throw '无效的登记 ID。' }
    $path=Join-Path $root "$Id.json"
}
if ($List) {
    if ($Id) { Get-Content -Raw -LiteralPath $path | ConvertFrom-Json; return }
    if (Test-Path -LiteralPath $root) { Get-ChildItem -LiteralPath $root -Filter '*.json' -File | ForEach-Object { Get-Content -Raw -LiteralPath $_.FullName | ConvertFrom-Json } }
    return
}
if ($Remove) { Remove-Item -LiteralPath $path; return }
foreach ($s in @($Name,$Purpose,$Harness)) {if ([string]::IsNullOrWhiteSpace($s)) {throw '名称、用途和登记方不能为空。'}}
foreach ($s in @($Entry,$Workspace,$Log) | Where-Object {$_}) {if ($s -notmatch '^[a-z]:[\\/]') {throw "使用本机绝对路径：$s"}}
if (!(Test-Path -LiteralPath $Workspace -PathType Container) -or !(Test-Path -LiteralPath $Entry -PathType Leaf)) {throw '未找到工作区或实际入口文件。'}
if ($TaskPath -and !$TaskPath.StartsWith('\')) { throw '计划任务要填完整任务路径，如 \LedgerSync。' }
$url=$null
if ($PSBoundParameters.ContainsKey('WebUiUrl')) {
    if (![uri]::TryCreate($WebUiUrl,[UriKind]::Absolute,[ref]$url) -or !$url.IsWellFormedOriginalString() -or $url.Scheme -notin 'http','https' -or !$url.Host -or $url.UserInfo) {
        throw 'Web UI 必须是没有用户凭据的 HTTP(S) 地址。'
    }
}
if ($PSBoundParameters.ContainsKey('StartWith')) {
    if ($Kind -ne '按需' -or $TaskPath -or $ServiceName -or !$url -or !$url.IsLoopback) {throw '按名称启动仅适用于有回环 Web UI 的独立按需脚本。'}
    if ($StartWith -notmatch '^[a-z]:[\\/]' -or !(Test-Path -LiteralPath $StartWith -PathType Leaf)) {throw 'StartWith 必须是本机解释器的绝对文件路径。'}
    $runtime=[IO.Path]::GetFileName($StartWith);$ext=[IO.Path]::GetExtension($Entry)
    if (!(($runtime -in 'python.exe','pythonw.exe' -and $ext -in '.py','.pyw') -or ($runtime -eq 'node.exe' -and $ext -in '.js','.mjs','.cjs') -or ($runtime -eq 'pwsh.exe' -and $ext -eq '.ps1'))) {throw '解释器与脚本类型不匹配。'}
}
if ($StopMode -eq 'task' -and (!$TaskPath -or $TaskPath -like '\Microsoft\*')) {throw 'task 停止模式需要一个非系统计划任务的完整路径。'}
if ($StopMode -eq 'process' -and ([IO.Path]::GetExtension($Entry) -notin '.py','.pyw','.js','.mjs','.cjs','.ps1' -or $ServiceName -or $TaskPath)) {throw 'process 只用于独立启动的脚本；计划任务请用 task，服务使用自身管理工具。'}
$null=New-Item -Type Directory -Path $root -Force
$record=[ordered]@{id=$Id;name=$Name;purpose=$Purpose;harness=$Harness;kind=$Kind;workspace=(Get-Item -LiteralPath $Workspace).FullName;entry=(Get-Item -LiteralPath $Entry).FullName;updated=(Get-Date -Format o);stopMode=$StopMode}
if ($PSBoundParameters.ContainsKey('WebUiUrl')) { $record.webUiUrl=$url.AbsoluteUri }
if ($PSBoundParameters.ContainsKey('StartWith')) { $record.startWith=(Get-Item -LiteralPath $StartWith).FullName }
foreach ($field in 'TaskPath','ServiceName','Schedule','Log','Ports','StopHint') {
    if ($PSBoundParameters.ContainsKey($field)) { $record[$field.Substring(0,1).ToLowerInvariant()+$field.Substring(1)]=$PSBoundParameters[$field] }
}
$tmp=Join-Path $root ([IO.Path]::GetRandomFileName())
try {
    [IO.File]::WriteAllText($tmp,($record | ConvertTo-Json -Depth 3))
    [IO.File]::Move($tmp,$path,$true)
} finally { if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) } }
[pscustomobject]$record
