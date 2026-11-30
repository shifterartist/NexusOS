# Nexus OS: creates scheduled tasks \NexusOS\{perf-on,perf-off,maxfan-on,maxfan-off,probe} that run hpwmi.ps1
# with highest privileges, so the app can switch HP performance mode / max fan without a UAC prompt.
# Remove them any time with:  Unregister-ScheduledTask -TaskPath '\NexusOS\' -Confirm:$false
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Start-Process powershell -Verb RunAs -Wait -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$($MyInvocation.MyCommand.Path)`" -User `"$env:USERDOMAIN\$env:USERNAME`""
    if (Test-Path "$dir\register.ok") { 'Nexus OS: задачи игрового режима созданы.' } else { 'Nexus OS: задачи не созданы (окно прав отклонено?).' }
    exit
}
$user = if ($args.Count -ge 2 -and $args[0] -eq '-User') { $args[1] } else { "$env:USERDOMAIN\$env:USERNAME" }
$script = Join-Path $dir 'hpwmi.ps1'
foreach ($a in 'perf-on', 'perf-off', 'maxfan-on', 'maxfan-off', 'probe') {
    $act = New-ScheduledTaskAction -Execute 'conhost.exe' -Argument ('--headless powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + $script + '" -Action ' + $a)
    $pr = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Highest
    $set = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 2) -MultipleInstances Queue
    Register-ScheduledTask -TaskPath '\NexusOS\' -TaskName $a -Action $act -Principal $pr -Settings $set -Force | Out-Null
}
'ok' | Set-Content "$dir\register.ok"
