param([switch]$NoBrowser)
$ErrorActionPreference = 'Stop'
$coachDir = $PSScriptRoot
$coachUrl = 'http://127.0.0.1:3217'
$nodeCommand = Get-Command node.exe -ErrorAction SilentlyContinue
if (-not $nodeCommand) { throw 'Node.js 22 이상을 설치한 후 다시 실행해 주세요.' }
$existingCoach = $null
try { $existingCoach = Invoke-RestMethod -Uri "$coachUrl/api/health" -TimeoutSec 3 } catch {}
if ($existingCoach -and $existingCoach.app -ne 'opgg-ollama-coach') { throw '3217 포트를 다른 앱이 사용하고 있습니다.' }
if (-not $existingCoach) {
    $coachRuntime = Join-Path $coachDir '.runtime'
    New-Item -ItemType Directory -Path $coachRuntime -Force | Out-Null
    $coachServer = Join-Path $coachDir 'server.mjs'
    $coachProcess = Start-Process -FilePath $nodeCommand.Source -ArgumentList @('"' + $coachServer + '"') -WorkingDirectory $coachDir -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $coachRuntime 'server.log') -RedirectStandardError (Join-Path $coachRuntime 'server-error.log')
    $coachReady = $false
    for ($coachAttempt = 0; $coachAttempt -lt 25; $coachAttempt++) {
        Start-Sleep -Milliseconds 400
        if ($coachProcess.HasExited) { throw "도우미가 종료됐습니다. $coachRuntime\server-error.log를 확인해 주세요." }
        try { $coachHealth = Invoke-RestMethod -Uri "$coachUrl/api/health" -TimeoutSec 2; if ($coachHealth.app -eq 'opgg-ollama-coach') { $coachReady = $true; break } } catch {}
    }
    if (-not $coachReady) { throw '시작에 시간이 걸리고 있습니다. 잠시 후 다시 실행해 주세요.' }
}
Write-Output "GG Coach 실행 주소: $coachUrl"
if (-not $NoBrowser) { Start-Process $coachUrl -WindowStyle Hidden }
