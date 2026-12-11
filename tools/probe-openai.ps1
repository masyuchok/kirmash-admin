$ErrorActionPreference = 'Stop'
$key = (docker exec kirmash-admin-backend-1 printenv OpenAI__ApiKey).Trim()
$configured = (docker exec kirmash-admin-backend-1 printenv OpenAI__Model).Trim()
$candidates = @($configured, 'gpt-4.1-mini', 'gpt-4o-mini', 'gpt-4o') | Where-Object { $_ } | Select-Object -Unique

foreach ($model in $candidates) {
    $payload = @{
        model       = $model
        temperature = 0.2
        messages    = @(
            @{ role = 'system'; content = 'Reply with JSON only.' }
            @{ role = 'user'; content = 'Return {"ok":true}' }
        )
    } | ConvertTo-Json -Depth 8

    try {
        $r = Invoke-WebRequest -Method Post -Uri 'https://api.openai.com/v1/chat/completions' `
            -Headers @{ Authorization = "Bearer $key"; 'Content-Type' = 'application/json' } `
            -Body ([System.Text.Encoding]::UTF8.GetBytes($payload)) -UseBasicParsing
        Write-Host "OK model=$model status=$($r.StatusCode)"
        break
    }
    catch {
        $msg = $_.Exception.Message
        $detail = ''
        if ($_.Exception.Response) {
            $reader = New-Object System.IO.StreamReader($_.Exception.Response.GetResponseStream())
            $detail = $reader.ReadToEnd()
        }
        Write-Host "FAIL model=$model msg=$msg detail=$($detail.Substring(0, [Math]::Min(250, $detail.Length)))"
    }
}
