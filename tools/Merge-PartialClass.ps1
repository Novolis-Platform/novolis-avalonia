param(
    [Parameter(Mandatory)]
    [string]$Directory,
    [Parameter(Mandatory)]
    [string]$MainFileName,
    [Parameter(Mandatory)]
    [string]$ClassName,
    [string[]]$PartialFileNames
)

$ErrorActionPreference = 'Stop'
$mainPath = Join-Path $Directory $MainFileName

function Get-ClassBodyLines([string]$path, [string]$className) {
    $lines = Get-Content $path
    $classLine = -1
    for ($i = 0; $i -lt $lines.Length; $i++) {
        if ($lines[$i] -match "class $className") { $classLine = $i; break }
    }
    if ($classLine -lt 0) { throw "no class $className in $path" }
    $open = $classLine
    while ($open -lt $lines.Length -and $lines[$open] -notmatch '\{') { $open++ }
    $close = $lines.Length - 1
    while ($close -gt $open -and $lines[$close].Trim() -ne '}') { $close-- }
    if ($close -le $open) { throw "bad braces $path" }
    return $lines[($open + 1)..($close - 1)]
}

$mainLines = Get-Content $mainPath
for ($i = 0; $i -lt $mainLines.Length; $i++) {
    if ($mainLines[$i] -match "partial class $className") {
        $mainLines[$i] = $mainLines[$i] -replace 'partial class', 'class'
        break
    }
}

$lastBrace = $mainLines.Length - 1
while ($lastBrace -ge 0 -and $mainLines[$lastBrace].Trim() -ne '}') { $lastBrace-- }
$before = $mainLines[0..($lastBrace - 1)]
$after = $mainLines[$lastBrace..($mainLines.Length - 1)]

$merged = [System.Collections.Generic.List[string]]::new()
[void]$merged.AddRange([string[]]$before)
foreach ($p in $PartialFileNames) {
    $merged.Add('')
    [void]$merged.AddRange([string[]](Get-ClassBodyLines (Join-Path $Directory $p) $className))
}
[void]$merged.AddRange([string[]]$after)
$merged | Set-Content $mainPath -Encoding utf8
foreach ($p in $PartialFileNames) { Remove-Item (Join-Path $Directory $p) }
Write-Output "Merged $ClassName into $MainFileName"