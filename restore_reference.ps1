param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[a-zA-Z0-9_-]+$')]
    [string]$Scenario
)

$ErrorActionPreference = "Stop"

$container = "fyodor_kartashov_postgres"
$backup = "C:\Projects\support_backups\dz3_reference.dump"
$results = Join-Path $PSScriptRoot "load\results\dz3_corrections"

if (Get-Process SupportService -ErrorAction SilentlyContinue) {
    throw "Сначала остановите приложение SupportService"
}

if (-not (Test-Path $backup)) {
    throw "Эталонная резервная копия не найдена"
}

$reference = Get-Content "$results\reference_checksums.txt"

Start-Transcript -Path "$results\${Scenario}_restore_log.txt"

try {
    Write-Host "Scenario: $Scenario"
    Get-FileHash $backup -Algorithm SHA256 | Format-List

    docker cp $backup "${container}:/tmp/dz3_reference.dump"

    if ($LASTEXITCODE -ne 0) {
        throw "Ошибка копирования архива"
    }

    docker exec $container pg_restore `
        -U app `
        -d fyodor_kartashov `
        --clean `
        --if-exists `
        --single-transaction `
        --exit-on-error `
        /tmp/dz3_reference.dump

    if ($LASTEXITCODE -ne 0) {
        throw "Ошибка восстановления базы"
    }

    Write-Host "Restore exit code: 0" -ForegroundColor Green

    docker exec $container psql `
        -v ON_ERROR_STOP=1 `
        -U app `
        -d fyodor_kartashov `
        -c "VACUUM ANALYZE;"

    if ($LASTEXITCODE -ne 0) {
        throw "Ошибка обновления статистики"
    }

    $sql = @'
SET TIME ZONE 'UTC';

SELECT 'users' AS entity, COUNT(*) AS records,
    md5(string_agg(to_jsonb(t)::text, '' ORDER BY t."Id")) AS checksum
FROM fyodor_kartashov.users t

UNION ALL

SELECT 'categories', COUNT(*),
    md5(string_agg(to_jsonb(t)::text, '' ORDER BY t."Id"))
FROM fyodor_kartashov.categories t

UNION ALL

SELECT 'tickets', COUNT(*),
    md5(string_agg(to_jsonb(t)::text, '' ORDER BY t."Id"))
FROM fyodor_kartashov.tickets t

UNION ALL

SELECT 'comments', COUNT(*),
    md5(string_agg(to_jsonb(t)::text, '' ORDER BY t."Id"))
FROM fyodor_kartashov.comments t;
'@

    $current = docker exec $container psql `
        -v ON_ERROR_STOP=1 `
        -U app `
        -d fyodor_kartashov `
        -c $sql

    if ($LASTEXITCODE -ne 0) {
        throw "Ошибка вычисления контрольных сумм"
    }

    $current |
        Tee-Object -FilePath "$results\${Scenario}_checksums.txt"

    $difference = Compare-Object $reference $current

    if ($null -ne $difference) {
        $difference
        throw "FAIL: Differences detected"
    }

    Write-Host "PASS: Reference and restored data are identical" `
        -ForegroundColor Green
}
finally {
    Stop-Transcript
}