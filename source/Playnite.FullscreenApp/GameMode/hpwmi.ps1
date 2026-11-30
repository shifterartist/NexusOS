# Nexus OS game mode helper: talks to the HP BIOS WMI interface (hpqBIntM.hpqBIOSInt128), needs admin.
# Usage: hpwmi.ps1 -Action probe|perf-on|perf-off|maxfan-on|maxfan-off
# Commands (from Linux hp-wmi): command 0x20008 (GM); 0x10 fan count, 0x1A set performance mode,
# 0x26 max fan get, 0x27 max fan set. Results go to state.json / log.txt next to this script.
param([string]$Action = 'probe')
$ErrorActionPreference = 'Stop'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = Join-Path $dir 'log.txt'
function Log($m) { Add-Content $log ("{0:yyyy-MM-dd HH:mm:ss} {1} {2}" -f (Get-Date), $Action, $m) }

function Invoke-HpBios([int]$commandType, [byte[]]$data, [int]$outSize = 128) {
    $bios = Get-WmiObject -Namespace root\wmi -Class hpqBIntM | Select-Object -First 1
    if (-not $bios) { throw 'hpqBIntM instance not found' }
    $in = ([wmiclass]'root\wmi:hpqBDataIn').CreateInstance()
    $in.Sign = [byte[]](0x53, 0x45, 0x43, 0x55)   # 'SECU'
    $in.Command = [uint32]0x20008
    $in.CommandType = [uint32]$commandType
    if ($data -and $data.Length -gt 0) {
        $in.Size = [uint32]$data.Length
        $in.hpqBData = $data
    } else {
        $in.Size = [uint32]0
    }
    $out = $bios.("hpqBIOSInt$outSize")($in)
    [pscustomobject]@{ Code = $out.OutData.rwReturnCode; Data = $out.OutData.Data }
}
try {
    $state = @{}
    switch ($Action) {
        'probe' {
            $fc = Invoke-HpBios 0x10 ([byte[]](0,0,0,0)) 4
            $mf = Invoke-HpBios 0x26 ([byte[]](0,0,0,0)) 4
            $state = @{ fanCountCode = $fc.Code; fanCount = ($fc.Data | Select-Object -First 4) -join ','; maxFanCode = $mf.Code; maxFan = ($mf.Data | Select-Object -First 4) -join ',' }
        }
        'perf-on'    { $null = Invoke-HpBios 0x10 ([byte[]](0,0,0,0)) 4; $r = Invoke-HpBios 0x1A ([byte[]](0xFF, 0x01)) 4; $state = @{ perfCode = $r.Code } }
        'perf-off'   { $r = Invoke-HpBios 0x1A ([byte[]](0xFF, 0x00)) 4; $state = @{ perfCode = $r.Code } }
        'maxfan-on'  { $null = Invoke-HpBios 0x10 ([byte[]](0,0,0,0)) 4; $r = Invoke-HpBios 0x27 ([byte[]](1,0,0,0)) 4; $state = @{ maxFanCode = $r.Code } }
        'maxfan-off' { $r = Invoke-HpBios 0x27 ([byte[]](0,0,0,0)) 4; $state = @{ maxFanCode = $r.Code } }
        default { throw "unknown action $Action" }
    }
    $state.action = $Action; $state.ok = $true; $state.time = (Get-Date).ToString('s')
    $state | ConvertTo-Json | Set-Content (Join-Path $dir 'result.json') -Encoding utf8
    Log ("ok " + ($state | ConvertTo-Json -Compress))
} catch {
    @{ action = $Action; ok = $false; error = "$_"; time = (Get-Date).ToString('s') } | ConvertTo-Json | Set-Content (Join-Path $dir 'result.json') -Encoding utf8
    Log ("ERROR $_")
    exit 1
}

