#Requires -Version 7.0
# Exercise the name link against a temporary panel that returns 503 before 200.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$reg=Join-Path $root 'skills/background-register/scripts/register.ps1'
$id='port-tray-test-'+[guid]::NewGuid().ToString('N')
$dir=Join-Path ([IO.Path]::GetTempPath()) $id
$null=New-Item -ItemType Directory -Path $dir
$file=Join-Path $dir 'panel.ps1'
$socket=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0);$socket.Start()
$port=$socket.LocalEndpoint.Port;$socket.Stop()
$registered=$false
try{
    $script=@'
$ErrorActionPreference='Stop'
Add-Content -LiteralPath "$PSScriptRoot/pids" $PID
$listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,PORT_NUMBER)
$listener.Start()
$attempt=0
while($true){
    $client=$listener.AcceptTcpClient()
    try {
        $stream=$client.GetStream()
        $reader=[IO.StreamReader]::new($stream)
        $line=$reader.ReadLine()
        while($reader.ReadLine()){}
        $status='404 Not Found'
        if($line -eq 'GET /panel/ HTTP/1.1'){
            $attempt++
            if($attempt -eq 1){$status='503 Service Unavailable'}else{
                Set-Content -LiteralPath "$PSScriptRoot/ready" 'ready'
                $status='200 OK'
            }
        }
        $bytes=[Text.Encoding]::ASCII.GetBytes("HTTP/1.1 $status`r`nContent-Length: 2`r`nConnection: close`r`n`r`nok")
        $stream.Write($bytes,0,$bytes.Length)
    }finally{$client.Dispose()}
}
'@
    Set-Content -LiteralPath $file -Value $script.Replace('PORT_NUMBER',"$port")
    $null=& $reg -Id $id -Name $id -Harness Test -Purpose 'Temporary local panel readiness check' -Kind '按需' -Entry $file -Workspace $dir -WebUiUrl "http://127.0.0.1:$port/panel/" -StartWith (Get-Process -Id $PID).Path
    $registered=$true
    Add-Type -AssemblyName System.Windows.Forms
    $null=[Reflection.Assembly]::LoadFrom("$root/build/Check.dll")
    [PortTray.Check]::OnDemand($id,$dir,"$root/build/PortTray.ico")
    'PASS: one click, port conflict, HTTP readiness, duplicate clicks and existing instance reuse.'
}finally{
    if(Test-Path -LiteralPath "$dir/pids"){
        foreach($n in Get-Content -LiteralPath "$dir/pids"){
            $p=Get-CimInstance Win32_Process -Filter "ProcessId=$([int]$n)"
            if($p.Name -eq 'pwsh.exe' -and $p.CommandLine.EndsWith(('"'+$file+'"'))){$proc=Get-Process -Id $n;$proc.Kill();$proc.WaitForExit()}
        }
    }
    if($registered){& $reg -Remove -Id $id;if(& $reg -List|Where-Object id -eq $id){throw 'Test registration still present'}}
    foreach($name in 'panel.ps1','pids','ready'){
        $path=Join-Path $dir $name;if(Test-Path -LiteralPath $path){Remove-Item -LiteralPath $path}
    }
    [IO.Directory]::Delete($dir)
}
