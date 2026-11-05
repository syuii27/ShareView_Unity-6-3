# Checks the documentation rules in AGENTS.md and exits with 1 if any file breaks them.
# Run from anywhere: powershell -ExecutionPolicy Bypass -File Tools/check-docs.ps1
# ASCII only: Windows PowerShell 5.1 misreads UTF-8 scripts without a BOM.
param([string]$Root = (Split-Path -Parent $PSScriptRoot))

$limit = 2000
$entryLimit = 150
$open = [char]0xFF08
$close = [char]0xFF09
$user = -join [char[]](0x7528, 0x6237)
$quote = -join [char[]](0x539F, 0x8BDD, 0x8981, 0x70B9)
$rules = @(
    @{ Name = 'date'; Pattern = '\d{4}-\d{2}-\d{2}' },
    @{ Name = 'attribution'; Pattern = "$open[^$close]*$user[^$close]*$close" },
    @{ Name = 'quotation'; Pattern = $quote },
    @{ Name = 'commit hash'; Pattern = '\b(?=[0-9a-f]*[a-f])(?=[0-9a-f]*\d)[0-9a-f]{7,40}\b' },
    @{ Name = 'decision number'; Pattern = 'D-\d{3}'; Except = 'DECISIONS.md' }
)

$failed = $false
$files = @(Get-ChildItem $Root -Filter *.md) + @(Get-ChildItem (Join-Path $Root 'docs') -Filter *.md)
foreach ($file in $files) {
    $text = [IO.File]::ReadAllText($file.FullName, [Text.Encoding]::UTF8)
    $problems = @()
    if ($file.Name -eq 'DECISIONS.md') {
        $entries = [regex]::Split($text, '(?m)^(?=## )') | Select-Object -Skip 1
        $long = @($entries | Where-Object { $_.Trim().Length -gt $entryLimit })
        if ($long.Count -gt 0) { $problems += "$($long.Count) entries over $entryLimit" }
    }
    elseif ($text.Length -gt $limit) { $problems += 'over the limit' }
    foreach ($rule in $rules) {
        if ($rule.Except -eq $file.Name) { continue }
        $count = [regex]::Matches($text, $rule.Pattern).Count
        if ($count -gt 0) { $problems += "$count $($rule.Name)" }
    }
    $status = if ($problems.Count -gt 0) { 'FAIL' } else { 'ok' }
    if ($problems.Count -gt 0) { $failed = $true }
    "{0,-4} {1,6} {2,-28} {3}" -f $status, $text.Length, $file.Name, ($problems -join ', ')
}
if ($failed) { exit 1 }
