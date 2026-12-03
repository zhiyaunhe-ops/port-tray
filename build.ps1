[CmdletBinding()]
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$out = Join-Path $PSScriptRoot 'build'
$null = New-Item -Type Directory -Force $out
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = (Get-ChildItem (Join-Path $PSScriptRoot 'src') -Filter '*.cs').FullName
$common = @('/nologo','/optimize+','/utf8output','/codepage:65001','/platform:anycpu','/r:System.Management.dll','/r:System.Runtime.Serialization.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:Microsoft.CSharp.dll')
& $compiler @common /target:library "/out:$out\PortTray.dll" @sources
if ($LASTEXITCODE) { throw "托盘编译失败：$LASTEXITCODE" }
Copy-Item -LiteralPath "$PSScriptRoot/start.ps1","$PSScriptRoot/api.ps1","$PSScriptRoot/src/PortTray.ico" -Destination $out -Force
if ($Test) {
    & $compiler @common /target:library "/out:$out\Check.dll" @sources "$PSScriptRoot\tests\Check.cs"
    if ($LASTEXITCODE) { throw "检查程序编译失败：$LASTEXITCODE" }
    Add-Type -AssemblyName System.Windows.Forms
    $null=[Reflection.Assembly]::LoadFrom("$out\Check.dll")
    [PortTray.Check]::Main([string[]]@($out))
}
