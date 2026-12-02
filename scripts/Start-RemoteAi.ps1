[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$PcAddress,
    [string]$Model = 'qwen2.5:7b',
    [ValidateRange(30, 1800)]
    [int]$TimeoutSeconds = 300,
    [switch]$TestOnly,
    [switch]$TestGeneration
)

$ErrorActionPreference = 'Stop'
# Accept a host/IP, never a URL with credentials or a path.
if ($PcAddress -notmatch '^[a-zA-Z0-9][a-zA-Z0-9.-]*$') {
    throw 'PcAddress must be the PC Tailscale IPv4 address or hostname, without http:// or a port.'
}
$baseUrl = "http://${PcAddress}:11434"
try {
    $tags = Invoke-RestMethod -Uri "$baseUrl/api/tags" -TimeoutSec 15
} catch {
    throw "Cannot reach $baseUrl. Check Tailscale on both devices, Ollama listener and PC firewall. $($_.Exception.Message)"
}
if (@($tags.models | Where-Object { $_.name -eq $Model }).Count -eq 0) {
    throw "Model '$Model' is missing on the PC. Run ollama list on the PC and choose the exact model name."
}
Write-Host "Connected to $baseUrl; model $Model is available."

if ($TestGeneration) {
    $body = @{ model = $Model; prompt = 'Reply with JSON: {"message":"hello"}'; format = 'json'; stream = $false; options = @{ num_predict = 64 } } | ConvertTo-Json -Depth 5
    $reply = Invoke-RestMethod -Uri "$baseUrl/api/generate" -Method Post -ContentType 'application/json' -Body $body -TimeoutSec $TimeoutSeconds
    if (-not $reply.done -or [string]::IsNullOrWhiteSpace($reply.response)) {
        throw 'Ollama did not complete the test response.'
    }
    $null = $reply.response | ConvertFrom-Json
    Write-Host "Generation test passed: $($reply.response)"
}
if ($TestOnly) { return }

$settings = @{
    AI__Provider = 'Ollama'
    Ollama__BaseUrl = $baseUrl
    Ollama__Model = $Model
    Ollama__TimeoutSeconds = [string]$TimeoutSeconds
}
$previous = @{}
try {
    foreach ($key in $settings.Keys) {
        $previous[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [Environment]::SetEnvironmentVariable($key, $settings[$key], 'Process')
    }
    $project = Join-Path $PSScriptRoot '../travel_planner_api/TravelPlannerAPI.csproj'
    Write-Host 'Starting laptop API at http://localhost:5004 with remote AI.'
    & dotnet run --project $project --launch-profile http
    if ($LASTEXITCODE -ne 0) { throw "API exited with code $LASTEXITCODE." }
} finally {
    foreach ($key in $previous.Keys) {
        [Environment]::SetEnvironmentVariable($key, $previous[$key], 'Process')
    }
}
