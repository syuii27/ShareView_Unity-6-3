# Checks the documentation rules in AGENTS.md, DECISIONS.md, docs/index.md and docs/motion-cue-designs.md and exits
# with 1 if any file breaks them.
# Run from anywhere: powershell -ExecutionPolicy Bypass -File Tools/check-docs.ps1
# ASCII only: Windows PowerShell 5.1 misreads UTF-8 scripts without a BOM.
param([string]$Root = (Split-Path -Parent $PSScriptRoot))

$limit = 2000
$entryLimit = 300
$open = [char]0xFF08
$close = [char]0xFF09
$colon = [char]0xFF1A
$user = -join [char[]](0x7528, 0x6237)
$quote = -join [char[]](0x539F, 0x8BDD, 0x8981, 0x70B9)
$reason = -join [char[]](0x539F, 0x56E0)
$reopen = -join [char[]](0x91CD, 0x8BAE)
# Index types: reference, evidence, report.
$types = @((-join [char[]](0x53C2, 0x8003)), (-join [char[]](0x4F9D, 0x636E)), (-join [char[]](0x62A5, 0x544A)))
$rules = @(
    @{ Name = 'date'; Pattern = '\d{4}-\d{2}-\d{2}' },
    @{ Name = 'attribution'; Pattern = "$open[^$close]*$user[^$close]*$close" },
    @{ Name = 'quotation'; Pattern = $quote },
    @{ Name = 'commit hash'; Pattern = '\b(?=[0-9a-f]*[a-f])(?=[0-9a-f]*\d)[0-9a-f]{7,40}\b' },
    @{ Name = 'decision number'; Pattern = 'D-\d{3}' }
)
# The comparison tool's variant names (A1, C2) are temporary debugging labels, allowed only in its two documents.
$variantName = '(?<![A-Za-z0-9])[A-C][0-9](?![A-Za-z0-9])'
$variantDocs = @('motion-cue-designs.md', 'motion-cue-tool.md')

# DECISIONS.md: '## ' topics hold only '### ' entries, and each entry states its reason and when to reopen it.
function Test-Decisions([string]$text) {
    $problems = @()
    $topics = @([regex]::Split($text, '(?m)^(?=## )') | Select-Object -Skip 1)
    $entries = @()
    $loose = 0
    foreach ($topic in $topics) {
        $parts = [regex]::Split($topic, '(?m)^(?=### )')
        $intro = @($parts[0] -split "`r?`n" | Select-Object -Skip 1) -join ''
        if ($intro.Trim()) { $loose++ }
        $entries += @($parts | Select-Object -Skip 1)
    }
    if ($entries.Count -eq 0) { return @('no entries') }
    if ($loose -gt 0) { $problems += "$loose topics with text outside entries" }
    $long = @($entries | Where-Object { $_.Trim().Length -gt $entryLimit })
    if ($long.Count -gt 0) { $problems += "$($long.Count) entries over $entryLimit" }
    $noReason = @($entries | Where-Object { $_ -notmatch "(?m)^$reason$colon" })
    if ($noReason.Count -gt 0) { $problems += "$($noReason.Count) entries without reason" }
    $noReopen = @($entries | Where-Object { $_ -notmatch "(?m)^$reopen$colon" })
    if ($noReopen.Count -gt 0) { $problems += "$($noReopen.Count) entries without reopen condition" }
    return $problems
}

# docs/index.md: one row per document in docs/, as '- <type> docs/<name>.md<colon><what it holds and when to read it>'.
function Test-Index([string]$text, [string[]]$docs) {
    $problems = @()
    $row = "^- ($($types -join '|')) docs/([^\s$colon]+\.md)$colon\S"
    $listed = @()
    $bad = 0
    foreach ($line in ($text -split "`r?`n")) {
        if (-not $line.StartsWith('- ')) { continue }
        $m = [regex]::Match($line, $row)
        if ($m.Success) { $listed += $m.Groups[2].Value } else { $bad++ }
    }
    if ($bad -gt 0) { $problems += "$bad malformed rows" }
    $missing = @($docs | Where-Object { $listed -notcontains $_ })
    if ($missing.Count -gt 0) { $problems += "not listed: $($missing -join ' ')" }
    $unknown = @($listed | Where-Object { $docs -notcontains $_ })
    if ($unknown.Count -gt 0) { $problems += "listed but missing: $($unknown -join ' ')" }
    $twice = @($listed | Group-Object | Where-Object { $_.Count -gt 1 } | ForEach-Object { $_.Name })
    if ($twice.Count -gt 0) { $problems += "listed twice: $($twice -join ' ')" }
    return $problems
}

$failed = $false
$docsDir = Join-Path $Root 'docs'
$docs = @(Get-ChildItem $docsDir -Filter *.md | Where-Object { $_.Name -ne 'index.md' } | ForEach-Object { $_.Name })
if (-not (Test-Path (Join-Path $docsDir 'index.md'))) {
    'FAIL        index.md                     missing'
    $failed = $true
}
$files = @(Get-ChildItem $Root -Filter *.md) + @(Get-ChildItem $docsDir -Filter *.md)
foreach ($file in $files) {
    $text = [IO.File]::ReadAllText($file.FullName, [Text.Encoding]::UTF8)
    $problems = @()
    if ($file.Name -eq 'DECISIONS.md') { $problems += Test-Decisions $text }
    elseif ($text.Length -gt $limit) { $problems += 'over the limit' }
    if ($file.Name -eq 'index.md' -and $file.DirectoryName -eq $docsDir) { $problems += Test-Index $text $docs }
    foreach ($rule in $rules) {
        $count = [regex]::Matches($text, $rule.Pattern).Count
        if ($count -gt 0) { $problems += "$count $($rule.Name)" }
    }
    if ($variantDocs -notcontains $file.Name) {
        $count = [regex]::Matches($text, $variantName).Count
        if ($count -gt 0) { $problems += "$count variant names" }
    }
    $status = if ($problems.Count -gt 0) { 'FAIL' } else { 'ok' }
    if ($problems.Count -gt 0) { $failed = $true }
    "{0,-4} {1,6} {2,-28} {3}" -f $status, $text.Length, $file.Name, ($problems -join ', ')
}
if ($failed) { exit 1 }
