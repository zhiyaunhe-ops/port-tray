#Requires -Version 7.0
param([switch]$TrayOnly)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
$null=[Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'PortTray.dll'))
[PortTray.Desktop]::Run([bool]$TrayOnly)
