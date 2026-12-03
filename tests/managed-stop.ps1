# Integration check against the installed tray. Owns only randomly named fixtures.
#Requires -Version 7.0
$ErrorActionPreference='Stop'
$tag='port-tray-test-'+[guid]::NewGuid().ToString('N')
$dir=Join-Path ([IO.Path]::GetTempPath()) $tag
$null=New-Item -ItemType Directory -Path $dir
$body=Join-Path $dir 'wait.ps1'
Set-Content -LiteralPath $body -Value '[Threading.Thread]::Sleep(120000)'
$api=Join-Path $env:LOCALAPPDATA 'PortTray/api.ps1'
$reg=Join-Path $env:LOCALAPPDATA 'PortTray/skills/background-register/scripts/register.ps1'
$pwsh=(Get-Process -Id $PID).Path
$argv="-NoProfile -NonInteractive -File `"$body`""
$record=@{Id=$tag;Name='Port Tray integration test';Purpose='Temporary shutdown fixture';Harness='Test';Kind='按需';Workspace=$dir;Entry=$body}
function CallApi($request){ & $api ($request | ConvertTo-Json -Compress) | ConvertFrom-Json }
function Require($ok,$message){if(!$ok){throw $message}}
$child=$null;$madeTask=$false;$registered=$false
try {
    $null=& $reg @record;$registered=$true
    Require (!(CallApi @{op='prepareShutdown';id=$tag}).ok) 'Read-only registration accepted a stop'
    $null=& $reg @record -StopMode process
    $child=Start-Process -FilePath $pwsh -ArgumentList $argv -WindowStyle Hidden -PassThru
    $old=CallApi @{op='prepareShutdown';id=$tag}; Require $old.ok $old.error
    $child.Kill();$child.WaitForExit()
    $child=Start-Process -FilePath $pwsh -ArgumentList $argv -WindowStyle Hidden -PassThru
    $stale=CallApi @{op='shutdown';id=$tag;target=$old.data.target}
    Require (!$stale.ok -and !$child.HasExited) 'A stale target was accepted'
    $plan=CallApi @{op='prepareShutdown';id=$tag};Require $plan.ok $plan.error
    $done=CallApi @{op='shutdown';id=$tag;target=$plan.data.target}
    Require ($done.ok -and $child.WaitForExit(2000)) "Managed process did not exit: $($done.error)"
    'PASS: read-only guard, stale instance rejection and verified process exit.'

    $action=New-ScheduledTaskAction -Execute $pwsh -Argument $argv
    $null=Register-ScheduledTask -TaskName $tag -Action $action;$madeTask=$true
    $null=& $reg @record -StopMode task -TaskPath "\$tag"
    Start-ScheduledTask -TaskName $tag
    $limit=(Get-Date).AddSeconds(8)
    do {$plan=CallApi @{op='prepareShutdown';id=$tag};if(!$plan.ok){Start-Sleep -Milliseconds 150}}until($plan.ok -or (Get-Date) -ge $limit)
    Require $plan.ok $plan.error
    $done=CallApi @{op='shutdown';id=$tag;target=$plan.data.target}
    Require ($done.ok -and (Get-ScheduledTask -TaskName $tag).State -ne 'Running') "Task instance did not stop: $($done.error)"
    'PASS: scheduled instance stopped; task definition retained.'
} finally {
    if($madeTask){Stop-ScheduledTask -TaskName $tag -ErrorAction SilentlyContinue;Unregister-ScheduledTask -TaskName $tag -Confirm:$false}
    if($child -and !$child.HasExited){$child.Kill();$child.WaitForExit()}
    if($registered){& $reg -Remove -Id $tag}
    Remove-Item -LiteralPath $body
    [IO.Directory]::Delete($dir)
}
