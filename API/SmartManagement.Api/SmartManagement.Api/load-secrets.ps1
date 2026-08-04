## .\load-secrets.ps1
## dotnet user-secrets list
$envFile = ".env"

if (-not (Test-Path $envFile)) {
    Write-Host "Error: .env file not found!" -ForegroundColor Red
    exit 1
}

Write-Host "Loading secrets from $envFile ..." -ForegroundColor Cyan

Get-Content $envFile | ForEach-Object {
    $line = $_.Trim()

    if ($line -eq "" -or $line.StartsWith("#")) {
        return
    }

    $parts = $line -split '=', 2
    if ($parts.Count -ne 2) {
        Write-Host "Skipping invalid line: $line" -ForegroundColor Yellow
        return
    }

    $key = $parts[0].Trim()
    $value = $parts[1].Trim()
    $secretKey = $key -replace '__', ':'

    Write-Host "Setting: $secretKey" -ForegroundColor Green
    dotnet user-secrets set "$secretKey" "$value" | Out-Null
}

Write-Host "`nDone! Run this to see all secrets:" -ForegroundColor Cyan
Write-Host "dotnet user-secrets list" -ForegroundColor White