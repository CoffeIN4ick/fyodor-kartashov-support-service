param(
    [int]$Seconds = 40,
    [int]$Interval = 1,
    [string]$OutputPath = ".\load\results\resources_heavy.csv"
)

$ErrorActionPreference = "Stop"
$results = @()

$process = Get-Process SupportService -ErrorAction SilentlyContinue |
    Select-Object -First 1

if (-not $process) {
    Write-Host "Процесс SupportService не найден." -ForegroundColor Red
    exit 1
}

$clock = [System.Diagnostics.Stopwatch]::StartNew()
$previousCpu = [double]$process.CPU
$previousElapsed = 0.0

Write-Host "Мониторинг запущен. Можно запускать k6." -ForegroundColor Green

for ($i = 0; $i -lt $Seconds; $i += $Interval) {

    Start-Sleep -Seconds $Interval

    $process.Refresh()

    $now = Get-Date
    $currentCpu = [double]$process.CPU
    $currentElapsed = [double]$clock.Elapsed.TotalSeconds

    $elapsed = $currentElapsed - $previousElapsed
    $cpuDelta = $currentCpu - $previousCpu

    $appCpu = ($cpuDelta / [Math]::Max($elapsed, 0.001)) * 100
    $appMemoryMb = $process.WorkingSet64 / 1MB

    $dockerLine = docker stats `
        fyodor_kartashov_postgres `
        --no-stream `
        --format "{{.CPUPerc}}|{{.MemUsage}}"

    $parts = $dockerLine -split "\|"

    $dbCpu = $parts[0].Replace("%", "")
    $dbMemory = ($parts[1] -split "/")[0].Trim()

    $connections = docker exec `
        fyodor_kartashov_postgres `
        psql -U app -d fyodor_kartashov `
        -t -A `
        -c "SELECT count(*), count(*) FILTER (WHERE state='active') FROM pg_stat_activity WHERE datname='fyodor_kartashov';"

    if ($LASTEXITCODE -ne 0 -or
    [string]::IsNullOrWhiteSpace([string]$connections)) {

    Write-Warning "PostgreSQL connection limit reached"
    $connectionParts = @($null, $null)
}
else {
    $connectionParts = $connections.Trim() -split "\|"
}

    $results += [PSCustomObject]@{
        Time = $now.ToString("HH:mm:ss")
        App_CPU_Percent = [Math]::Round($appCpu, 2)
        App_Memory_MB = [Math]::Round($appMemoryMb, 2)
        DB_CPU_Percent = $dbCpu
        DB_Memory = $dbMemory
        DB_Connections = $connectionParts[0]
        DB_Active = $connectionParts[1]
    }

    $previousCpu = $currentCpu
    $previousElapsed = $currentElapsed

    Write-Host "Измерение завершено: $($results.Count)"
}

$results | Export-Csv `
    -Path $OutputPath `
    -Encoding UTF8

$results | Format-Table -AutoSize

Write-Host ""
Write-Host "Сохранено: $OutputPath" -ForegroundColor Green
