$ErrorActionPreference = 'Stop'
$taskName = 'TravelPlanner-KG-Worker'
$account = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$dll = Join-Path $PSScriptRoot 'runtime\TravelPlannerWorker.dll'
if (!(Test-Path -LiteralPath $dll -PathType Leaf)) {
    throw "Publish TravelPlannerWorker to $PSScriptRoot\runtime before registering the task."
}
if (Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue) {
    throw "Task $taskName already exists. Review it in Task Scheduler before replacing it."
}

$launcher = Join-Path $PSScriptRoot 'Run-ScheduledWorker.ps1'
$shell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$action = New-ScheduledTaskAction -Execute $shell -Argument ('-NoProfile -NonInteractive -WindowStyle Hidden -File "' + $launcher + '"') -WorkingDirectory (Split-Path -Parent $PSScriptRoot)
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $account
$principal = New-ScheduledTaskPrincipal -UserId $account -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew `
    -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries

Register-ScheduledTask -TaskName $taskName -TaskPath '\' -Action $action -Trigger $trigger `
    -Settings $settings -Principal $principal -Description 'Travel Planner KG background worker for the local Development environment.'
