$ErrorActionPreference = 'Stop'
$dir = 'd:\novolis\novolis-avalonia\src\Novolis.Avalonia.Map'
$mainPath = Join-Path $dir 'MapControl.cs'

function Get-ClassBodyLines([string]$path) {
    $lines = Get-Content $path
    $classLine = -1
    for ($i = 0; $i -lt $lines.Length; $i++) {
        if ($lines[$i] -match 'class MapControl') { $classLine = $i; break }
    }
    if ($classLine -lt 0) { throw "no class in $path" }
    $open = $classLine
    while ($open -lt $lines.Length -and $lines[$open] -notmatch '\{') { $open++ }
    $close = $lines.Length - 1
    while ($close -gt $open -and $lines[$close].Trim() -ne '}') { $close-- }
    if ($close -le $open) { throw "bad braces $path" }
    return $lines[($open + 1)..($close - 1)]
}

$mainLines = Get-Content $mainPath
for ($i = 0; $i -lt $mainLines.Length; $i++) {
    if ($mainLines[$i] -match 'sealed partial class MapControl') {
        $mainLines[$i] = $mainLines[$i] -replace 'sealed partial class', 'sealed class'
        break
    }
}

$lastBrace = $mainLines.Length - 1
while ($lastBrace -ge 0 -and $mainLines[$lastBrace].Trim() -ne '}') { $lastBrace-- }
$before = $mainLines[0..($lastBrace - 1)]
$after = $mainLines[$lastBrace..($mainLines.Length - 1)]

$partials = @('MapControl.Input.cs', 'MapControl.Paint.cs', 'MapControl.Tiles.cs')
$merged = [System.Collections.Generic.List[string]]::new()
[void]$merged.AddRange([string[]]$before)
foreach ($p in $partials) {
    $merged.Add('')
    [void]$merged.AddRange([string[]](Get-ClassBodyLines (Join-Path $dir $p)))
}
[void]$merged.AddRange([string[]]$after)
$merged | Set-Content $mainPath -Encoding utf8
foreach ($p in $partials) { Remove-Item (Join-Path $dir $p) }
Write-Output 'Merged MapControl'