# Reúne en THIRD-PARTY.txt las licencias de todo lo que va dentro de office_quicklook.dll.
$ErrorActionPreference = 'Stop'
$env:RUSTUP_HOME = 'D:\Rust\rustup'; $env:CARGO_HOME = 'D:\Rust\cargo'; $env:PATH = "D:\Rust\cargo\bin;$env:PATH"
$usados = & cargo tree --manifest-path "$PSScriptRoot\nativo\Cargo.toml" --prefix none --edges normal --format '{p}' |
    ForEach-Object { ($_ -split ' ')[0..1] -join ' ' } | Sort-Object -Unique
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$m = (& cargo metadata --manifest-path "$PSScriptRoot\nativo\Cargo.toml" --format-version 1) -join '' | ConvertFrom-Json
$textos = [ordered]@{}
$lista = foreach ($p in $m.packages | Where-Object { "$($_.name) v$($_.version)" -in $usados -and $_.name -ne 'office-quicklook' } | Sort-Object name, version) {
    $quien = "$($p.name) $($p.version)"
    $d = Split-Path $p.manifest_path
    $f = @(Get-ChildItem $d -File | Where-Object { $_.Name -match '^(LICEN[CS]E|COPYING|NOTICE|UNLICENSE)' })
    foreach ($x in $f) {
        $t = [IO.File]::ReadAllText($x.FullName).Replace("`r", '').Trim()
        if (-not $textos.Contains($t)) { $textos[$t] = New-Object Collections.Generic.List[string] }
        $textos[$t].Add($quien)
    }
    "{0,-38} {1,-44} {2}{3}" -f $quien, $p.license, $p.repository, $(if ($f) { '' } else { '  (sin fichero de licencia en el paquete)' })
}
$s = New-Object Text.StringBuilder
[void]$s.AppendLine("Software de terceros incluido en office_quicklook.dll`n").AppendLine(($lista -join "`n"))
foreach ($t in $textos.Keys) { [void]$s.AppendLine("`n" + '=' * 78).AppendLine(($textos[$t] | Select-Object -Unique) -join ', ').AppendLine('=' * 78 + "`n").AppendLine($t) }
[IO.File]::WriteAllText("$PSScriptRoot\THIRD-PARTY.txt", $s.ToString().Replace("`r", ''), (New-Object Text.UTF8Encoding($false)))
"$(@($lista).Count) paquetes; sin fichero de licencia: $(@($lista | Where-Object { $_ -match 'sin fichero' }).Count)"
$m.packages.license | Sort-Object -Unique