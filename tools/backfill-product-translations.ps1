# Backfill Shopify product translations (en/ru/pl/uk) for products missing locale titles.
# Reads Shopify/OpenAI credentials from the running backend container env (DOCKER_HOST must be set).
# Usage: pwsh -File tools/backfill-product-translations.ps1
# Resumes from %TEMP%\kirma-translation-backfill-progress.jsonl

$ErrorActionPreference = 'Stop'
$Container = 'kirmash-admin-backend-1'
$Locales = @('en', 'ru', 'pl', 'uk')
$ChunkSize = 1
$BodyMaxChars = 800
$ProgressPath = Join-Path $env:TEMP 'kirma-translation-backfill-progress.jsonl'
$MissingPath = Join-Path $env:TEMP 'kirma-missing-translations.json'
$LogPath = Join-Path $env:TEMP 'kirma-translation-backfill.log'

function Write-Log([string]$msg) {
    $line = "$(Get-Date -Format o) $msg"
    Add-Content -Path $LogPath -Value $line -Encoding utf8
    Write-Host $line
}

function Get-ContainerEnv([string]$name) {
    return (docker exec $Container printenv $name).Trim()
}

function Invoke-ShopifyGraphQl($token, $shop, $query, $variables = $null) {
    $headers = @{
        'X-Shopify-Access-Token' = $token
        'Content-Type'           = 'application/json; charset=utf-8'
    }
    $payload = if ($null -eq $variables) {
        @{ query = $query }
    }
    else {
        @{ query = $query; variables = $variables }
    }
    $body = $payload | ConvertTo-Json -Depth 20 -Compress
    # Windows PowerShell 5.1: -Body must be a string (byte[] throws "Argument types do not match")
    $r = Invoke-RestMethod -Method Post -Uri "https://$shop/admin/api/2024-10/graphql.json" -Headers $headers -Body $body
    return $r
}

function Test-TransientNetworkError([string]$message) {
    return $message -match 'could not be resolved|underlying connection was closed|timed out|Unable to connect|connection attempt failed|Name or service not known|Temporarily unavailable|502|503|529'
}

function Get-ChatContent([string]$apiKey, [string]$model, [string]$system, [string]$user) {
    $payloadObj = @{
        model           = $model
        temperature     = 0.2
        response_format = @{ type = 'json_object' }
        messages        = @(
            @{ role = 'system'; content = $system }
            @{ role = 'user'; content = $user }
        )
    }
    # Depth high enough for nested product fields; Compress keeps payload smaller.
    $payload = $payloadObj | ConvertTo-Json -Depth 12 -Compress
    $headers = @{
        Authorization  = "Bearer $apiKey"
        'Content-Type' = 'application/json; charset=utf-8'
    }
    $attempts = 6
    for ($attempt = 1; $attempt -le $attempts; $attempt++) {
        try {
            $resp = Invoke-RestMethod -Method Post -Uri 'https://api.openai.com/v1/chat/completions' -Headers $headers -Body ([System.Text.Encoding]::UTF8.GetBytes($payload))
            return [string]$resp.choices[0].message.content
        }
        catch {
            $detail = ''
            try {
                if ($_.Exception.Response) {
                    $stream = $_.Exception.Response.GetResponseStream()
                    if ($stream) {
                        $reader = New-Object System.IO.StreamReader($stream)
                        $detail = $reader.ReadToEnd()
                    }
                }
            }
            catch {}
            $msg = "$($_.Exception.Message) $detail"
            $transient = Test-TransientNetworkError $msg
            if ($transient -and $attempt -lt $attempts) {
                $delay = [Math]::Min(90, [Math]::Pow(2, $attempt) * 2)
                Write-Log "OpenAI transient error (attempt $attempt/$attempts), sleep ${delay}s: $msg"
                Start-Sleep -Seconds $delay
                continue
            }
            throw "OpenAI chat failed: $msg"
        }
    }
}

function Extract-JsonObject([string]$content) {
    $trimmed = $content.Trim()
    if ($trimmed -match '(?s)```(?:json)?\s*(\{.*\})\s*```') {
        return $Matches[1]
    }
    $start = $trimmed.IndexOf('{')
    $end = $trimmed.LastIndexOf('}')
    if ($start -ge 0 -and $end -gt $start) {
        return $trimmed.Substring($start, $end - $start + 1)
    }
    return $trimmed
}

function Get-Digests($token, $shop, [string]$productGid) {
    $query = @'
query($id: ID!) {
  translatableResource(resourceId: $id) {
    translatableContent { key digest value }
  }
}
'@
    $r = Invoke-ShopifyGraphQl $token $shop $query @{ id = $productGid }
    $map = @{}
    $nodes = $r.data.translatableResource.translatableContent
    foreach ($n in @($nodes)) {
        $key = [string]$n.key
        if ($key -in @('title', 'body_html', 'meta_title', 'meta_description') -and $n.digest) {
            $map[$key] = [string]$n.digest
        }
    }
    return $map
}

function Register-Translations($token, $shop, [string]$productGid, $inputs) {
    $list = @($inputs)
    if ($list.Count -eq 0) { return $true }
    $query = @'
mutation($id: ID!, $translations: [TranslationInput!]!) {
  translationsRegister(resourceId: $id, translations: $translations) {
    userErrors { field message }
  }
}
'@
    # Materialize as Object[] of hashtables — List[object] breaks ConvertTo-Json / GraphQL variables
    $translationInputs = @(foreach ($t in $list) {
            @{
                key                       = [string]$t.key
                locale                    = [string]$t.locale
                value                     = [string]$t.value
                translatableContentDigest = [string]$t.translatableContentDigest
            }
        })
    $r = Invoke-ShopifyGraphQl $token $shop $query @{
        id           = $productGid
        translations = $translationInputs
    }
    $errs = @($r.data.translationsRegister.userErrors)
    if ($errs.Count -gt 0 -and $null -ne $errs[0]) {
        Write-Log "register errors for $productGid : $($errs | ConvertTo-Json -Compress)"
        return $false
    }
    return $true
}

function Build-PayloadItems($products) {
    $payloadItems = @()
    foreach ($p in @($products)) {
        $body = [string]$p.bodyHtml
        if ($body.Length -gt $BodyMaxChars) { $body = $body.Substring(0, $BodyMaxChars) }
        $payloadItems += @{
            id               = [string]$p.id
            title            = [string]$p.title
            body_html        = $body
            meta_title       = [string]$p.seoTitle
            meta_description = [string]$p.seoDescription
            missing_locales  = @(([string]$p.missingLocales).Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
        }
    }
    return $payloadItems
}

function Invoke-TranslateChunk([string]$apiKey, [string]$model, [string]$system, $products) {
    $payloadItems = Build-PayloadItems $products
    $user = ($payloadItems | ConvertTo-Json -Depth 6 -Compress)
    $content = Get-ChatContent $apiKey $model $system $user
    $json = Extract-JsonObject $content
    $parsed = $json | ConvertFrom-Json
    $items = @($parsed.items)
    $byId = @{}
    foreach ($it in $items) {
        if ($it.id) { $byId[[string]$it.id] = $it }
    }
    return $byId
}

function Save-Progress($obj) {
    Add-Content -Path $ProgressPath -Encoding utf8 -Value ($obj | ConvertTo-Json -Compress)
}

function Apply-ProductTranslations($token, $shop, $p, $byId, [ref]$ok, [ref]$fail) {
    $productGid = [string]$p.id
    try {
        $digests = Get-Digests $token $shop $productGid
        if ($digests.Count -eq 0) {
            Write-Log "no digests $productGid"
            Save-Progress @{ id = $productGid; ok = $false; reason = 'no-digests' }
            $fail.Value++
            return
        }

        $tr = $byId[$productGid]
        if (-not $tr) {
            Write-Log "LLM missing item $productGid"
            Save-Progress @{ id = $productGid; ok = $false; reason = 'llm-miss' }
            $fail.Value++
            return
        }

        $needed = @(([string]$p.missingLocales).Split(',') | ForEach-Object { $_.Trim() } | Where-Object { $_ })
        if ($needed.Count -eq 0) { $needed = $Locales }

        $inputs = @()
        foreach ($loc in $needed) {
            $block = $tr.$loc
            if (-not $block) { continue }
            foreach ($key in @('title', 'body_html', 'meta_title', 'meta_description')) {
                $val = $null
                if ($key -eq 'title') { $val = [string]$block.title }
                elseif ($key -eq 'body_html') { $val = [string]$block.body_html; if (-not $val) { $val = [string]$block.bodyHtml } }
                elseif ($key -eq 'meta_title') { $val = [string]$block.meta_title; if (-not $val) { $val = [string]$block.metaTitle } }
                elseif ($key -eq 'meta_description') { $val = [string]$block.meta_description; if (-not $val) { $val = [string]$block.metaDescription } }
                if ([string]::IsNullOrWhiteSpace($val)) { continue }
                if (-not $digests.ContainsKey($key)) { continue }
                $trimmed = $val.Trim()
                # Shopify product title max 255
                if ($key -eq 'title' -and $trimmed.Length -gt 255) {
                    $trimmed = $trimmed.Substring(0, 252) + '...'
                }
                if ($key -eq 'meta_title' -and $trimmed.Length -gt 255) {
                    $trimmed = $trimmed.Substring(0, 252) + '...'
                }
                $inputs += @{
                    key                       = $key
                    locale                    = $loc
                    value                     = $trimmed
                    translatableContentDigest = [string]$digests[$key]
                }
            }
        }

        $registered = Register-Translations $token $shop $productGid $inputs
        Save-Progress @{
            id    = $productGid
            ok    = [bool]$registered
            count = @($inputs).Count
        }
        if ($registered) { $ok.Value++ } else { $fail.Value++ }
    }
    catch {
        Write-Log "product failed $productGid : $($_.Exception.Message)"
        Save-Progress @{ id = $productGid; ok = $false; reason = $_.Exception.Message }
        $fail.Value++
    }
}

Write-Log '=== backfill start ==='
$token = Get-ContainerEnv 'Shopify__AccessToken'
$shop = Get-ContainerEnv 'Shopify__Shop'
$openAiKey = Get-ContainerEnv 'OpenAI__ApiKey'
$openAiModel = 'gpt-4.1-mini'
if ([string]::IsNullOrWhiteSpace($token) -or [string]::IsNullOrWhiteSpace($openAiKey)) {
    throw 'Missing Shopify or OpenAI credentials from container env'
}
Write-Log "using OpenAI model=$openAiModel chunk=$ChunkSize"

if (-not (Test-Path $MissingPath)) {
    throw "Missing list not found: $MissingPath"
}

$missing = Get-Content $MissingPath -Raw -Encoding utf8 | ConvertFrom-Json
Write-Log "missing products: $($missing.Count)"

$doneIds = @{}
if (Test-Path $ProgressPath) {
    Get-Content $ProgressPath -Encoding utf8 | ForEach-Object {
        try {
            $row = $_ | ConvertFrom-Json
            # Only skip successful ones so failures are retried
            if ($row.id -and $row.ok) { $doneIds[[string]$row.id] = $true }
        }
        catch {}
    }
    Write-Log "already done: $($doneIds.Count)"
}

$pending = @($missing | Where-Object { -not $doneIds.ContainsKey([string]$_.id) })
Write-Log "pending: $($pending.Count)"

$system = @'
You translate bookstore product copy for Kirma.sh.
Source language is usually Belarusian.
For each product, translate into the locales listed in missing_locales (subset of en, ru, pl, uk).
Keep HTML tags in body_html; translate text only. Shorten body if needed but keep meaning.
Keep "| Kirma.sh" on meta_title when present.
Return ONLY JSON:
{"items":[{"id":"gid://shopify/Product/...","en":{"title":"...","body_html":"...","meta_title":"...","meta_description":"..."},"ru":{...},"pl":{...},"uk":{...}}]}
Include only requested locales. Omit empty fields. Preserve each product id exactly.
'@

$ok = 0
$fail = 0
$total = $pending.Count
$i = 0
while ($i -lt $pending.Count) {
    $end = [Math]::Min($i + $ChunkSize - 1, $pending.Count - 1)
    $chunk = @($pending[$i..$end])

    $byId = @{}
    $hardFailed = @{}
    $retryChunk = $false
    try {
        $byId = Invoke-TranslateChunk $openAiKey $openAiModel $system $chunk
    }
    catch {
        Write-Log "LLM chunk failed at $i (size=$($chunk.Count)): $($_.Exception.Message)"
        if (Test-TransientNetworkError $_.Exception.Message) {
            Write-Log 'network still bad after retries — backing off 60s then retrying same chunk'
            Start-Sleep -Seconds 60
            continue
        }
        # Non-transient: retry one-by-one so one bad product does not skip the whole chunk
        foreach ($one in $chunk) {
            $oneId = [string]$one.id
            try {
                $oneMap = Invoke-TranslateChunk $openAiKey $openAiModel $system @($one)
                foreach ($k in $oneMap.Keys) { $byId[$k] = $oneMap[$k] }
                Start-Sleep -Milliseconds 200
            }
            catch {
                Write-Log "LLM single failed ${oneId}: $($_.Exception.Message)"
                if (Test-TransientNetworkError $_.Exception.Message) {
                    Write-Log 'aborting singles due to network — will retry chunk later'
                    $retryChunk = $true
                    Start-Sleep -Seconds 60
                    break
                }
                Save-Progress @{ id = $oneId; ok = $false; reason = 'llm-error' }
                $hardFailed[$oneId] = $true
                $fail++
            }
        }
        if ($retryChunk) { continue }
    }

    foreach ($p in $chunk) {
        $gid = [string]$p.id
        if ($hardFailed.ContainsKey($gid)) { continue }
        Apply-ProductTranslations $token $shop $p $byId ([ref]$ok) ([ref]$fail)
        Start-Sleep -Milliseconds 80
    }

    $i += $ChunkSize
    $processed = [Math]::Min($i, $total)
    Write-Log ("progress {0}/{1} ok={2} fail={3}" -f $processed, $total, $ok, $fail)
    Start-Sleep -Milliseconds 250
}

Write-Log "=== backfill done ok=$ok fail=$fail ==="
