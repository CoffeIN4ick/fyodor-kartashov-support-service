param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[a-zA-Z0-9_-]+$')]
    [string]$Scenario
)

$ErrorActionPreference = "Stop"

$results = Join-Path $PSScriptRoot "load\results\dz3_corrections"

$limits = @(
    "=== Windows host ==="

    Get-CimInstance Win32_Processor | ForEach-Object {
        "CPU=$($_.Name)"
        "Cores=$($_.NumberOfCores)"
        "LogicalProcessors=$($_.NumberOfLogicalProcessors)"
    }

    Get-CimInstance Win32_ComputerSystem | ForEach-Object {
        "RAMBytes=$($_.TotalPhysicalMemory)"
    }

    "=== Docker resources ==="

    docker info --format 'CPUs={{.NCPU}} MemoryBytes={{.MemTotal}}'

    if ($LASTEXITCODE -ne 0) {
        throw "Ошибка получения ресурсов Docker"
    }

    "=== Container limits ==="

    docker inspect fyodor_kartashov_postgres fyodor_kartashov_rabbitmq `
        --format '{{.Name}} | NanoCPUs={{.HostConfig.NanoCpus}} | Memory={{.HostConfig.Memory}} | MemorySwap={{.HostConfig.MemorySwap}} | CpuQuota={{.HostConfig.CpuQuota}} | CpuPeriod={{.HostConfig.CpuPeriod}} | CpusetCpus={{.HostConfig.CpusetCpus}}'

    if ($LASTEXITCODE -ne 0) {
        throw "Ошибка получения лимитов контейнеров"
    }

    "=== PostgreSQL settings ==="

    docker exec fyodor_kartashov_postgres psql `
        -v ON_ERROR_STOP=1 `
        -U app -d fyodor_kartashov -t -A `
        -c "SELECT name, setting, unit FROM pg_settings WHERE name IN ('max_connections', 'shared_buffers', 'work_mem', 'effective_cache_size') ORDER BY name;"

    if ($LASTEXITCODE -ne 0) {
        throw "Ошибка получения параметров PostgreSQL"
    }
)

$limits | Tee-Object -FilePath "$results\${Scenario}_limits.txt"

$referencePath = "$results\before_mixed_64_limits.txt"

if ($Scenario -ne "before_mixed_64") {
    $reference = Get-Content $referencePath

    $pattern = '^CPUs=\d+ MemoryBytes=(\d+)$'

    $referenceDocker = @($reference | Where-Object { $_ -match $pattern })
    $currentDocker = @($limits | Where-Object { $_ -match $pattern })

    if ($referenceDocker.Count -ne 1 -or $currentDocker.Count -ne 1) {
        throw "FAIL: Docker resources not found"
    }

    $referenceMemory = [long]($referenceDocker[0] -replace $pattern, '$1')
    $currentMemory = [long]($currentDocker[0] -replace $pattern, '$1')

    $memoryDifference = [Math]::Abs($referenceMemory - $currentMemory)
    $memoryTolerance = 4096

    Write-Host ""
    Write-Host "Reference Docker memory: $referenceMemory bytes"
    Write-Host "Current Docker memory:   $currentMemory bytes"
    Write-Host "Memory difference:       $memoryDifference bytes"
    Write-Host "Allowed difference:      $memoryTolerance bytes"

    $referenceNormalized = $reference -replace '^(CPUs=\d+) MemoryBytes=\d+$', '$1'
    $currentNormalized = $limits -replace '^(CPUs=\d+) MemoryBytes=\d+$', '$1'

    $difference = Compare-Object $referenceNormalized $currentNormalized

    if ($null -ne $difference) {
        $difference
        throw "FAIL: Resource limits differ"
    }

    if ($memoryDifference -gt $memoryTolerance) {
        throw "FAIL: Docker memory difference exceeds tolerance"
    }

    Write-Host "PASS: Resource limits match within memory tolerance" `
        -ForegroundColor Green
}