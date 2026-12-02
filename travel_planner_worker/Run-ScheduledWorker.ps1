$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$env:DOTNET_ENVIRONMENT = 'Development'
$env:TRAVEL_PLANNER_SHARED_CONFIG_DIR = Join-Path $projectRoot 'travel_planner_api'
$runtime = Join-Path $PSScriptRoot 'runtime'
$log = Join-Path $runtime 'worker.log'
$errorLog = Join-Path $runtime 'worker.stderr.log'
$launcherLog = Join-Path $runtime 'launcher.log'
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
$dll = Join-Path $runtime 'TravelPlannerWorker.dll'
$statusPath = Join-Path $runtime 'launcher-status.json'
$lastFailure = $null
try {
    if (Test-Path -LiteralPath $statusPath) {
        $lastFailure = (Get-Content -LiteralPath $statusPath -Raw | ConvertFrom-Json).lastFailure
    }
}
catch {
    $lastFailure = $null
}

function Write-WorkerStatus($state, $startedAt, $nextRetryAt, $attempt) {
    try {
        $snapshot = @{
            state = $state
            updatedAt = [DateTimeOffset]::UtcNow.ToString('o')
            startedAt = $startedAt
            nextRetryAt = $nextRetryAt
            attempt = $attempt
            lastFailure = $lastFailure
        } | ConvertTo-Json -Depth 3 -Compress
        $temporaryPath = "$statusPath.tmp"
        [IO.File]::WriteAllText($temporaryPath, $snapshot)
        if ([IO.File]::Exists($statusPath)) {
            [IO.File]::Replace($temporaryPath, $statusPath, [NullString]::Value)
        } else {
            [IO.File]::Move($temporaryPath, $statusPath)
        }
    }
    catch {
        Add-Content -LiteralPath $launcherLog -Value 'Could not update the Worker status file.'
    }
}

for ($attempt = 0; $attempt -le 3; $attempt++) {
    $startedAt = [DateTimeOffset]::UtcNow
    $failureCode = 'worker_exit'
    Write-WorkerStatus 'starting' ($startedAt.ToString('o')) $null $attempt
    try {
        foreach ($file in @($log, $errorLog)) {
            if (Test-Path -LiteralPath $file) {
                Move-Item -LiteralPath $file -Destination ($file + '.previous') -Force
            }
        }
        $worker = Start-Process -FilePath $dotnet -ArgumentList ('"' + $dll + '"') -WindowStyle Hidden `
            -RedirectStandardOutput $log -RedirectStandardError $errorLog -PassThru -Wait
        $exitCode = $worker.ExitCode
    }
    catch {
        Add-Content -LiteralPath $launcherLog -Value ("Worker launcher failed (" + $_.Exception.GetType().Name + ")")
        $failureCode = 'launch_failed'
        $exitCode = 1
    }
    if ($exitCode -eq 0) {
        Write-WorkerStatus 'stopped' $null $null $attempt
        exit 0
    }
    if ([DateTimeOffset]::UtcNow - $startedAt -ge [TimeSpan]::FromMinutes(5)) {
        $attempt = 0
    }
    $lastFailure = @{ code = $failureCode; exitCode = $exitCode; at = [DateTimeOffset]::UtcNow.ToString('o') }
    Add-Content -LiteralPath $launcherLog -Value ("{0:o} Worker exited with code {1}, retry budget used {2}/3." -f [DateTimeOffset]::UtcNow, $exitCode, $attempt)
    if ($attempt -lt 3) {
        Write-WorkerStatus 'retry_wait' $null ([DateTimeOffset]::UtcNow.AddMinutes(1).ToString('o')) $attempt
        Start-Sleep -Seconds 60
    }
}
Write-WorkerStatus 'exhausted' $null $null 3
exit 1
