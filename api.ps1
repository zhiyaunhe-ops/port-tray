#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory,ValueFromPipeline)][string]$Request)
process {
    $ErrorActionPreference='Stop'
    if ($Request.Contains([char]10) -or [Text.Encoding]::UTF8.GetByteCount($Request) -gt 8192) {throw '每次传入一行 JSON，最多 8 KiB。'}
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $session=[Diagnostics.Process]::GetCurrentProcess().SessionId
    $pipe=[IO.Pipes.NamedPipeClientStream]::new('.', "PortTray.v1.$sid.$session", 'InOut', [IO.Pipes.PipeOptions]::CurrentUserOnly)
    try {
        $pipe.Connect(5000)
        $bytes=[Text.Encoding]::UTF8.GetBytes($Request+[char]10)
        $pipe.Write($bytes,0,$bytes.Length)
        $reader=[IO.StreamReader]::new($pipe,[Text.Encoding]::UTF8)
        try {
            $read=$reader.ReadLineAsync()
            if(!$read.Wait(30000)){throw '托盘未在 30 秒内答复；若是停止操作，请先查询现状。'}
            if(!$read.Result){throw '托盘已断开连接。'}
            $read.Result
        } finally { $reader.Dispose() }
    } finally { $pipe.Dispose() }
}
