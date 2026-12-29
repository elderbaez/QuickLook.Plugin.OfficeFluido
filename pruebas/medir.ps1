# Convierte los documentos con cada motor, mide el tiempo y dibuja los PDF con el lector de Windows.
param([string]$Docs = "$PSScriptRoot\docs", [string]$Salida = "$PSScriptRoot\resultado", [int]$Veces = 5)
$ErrorActionPreference = 'Stop'
$m = "$PSScriptRoot\..\motores"
$motores = [ordered]@{
    foffice    = @{ exe = "$m\foffice\foffice.exe"; ext = 'docx', 'doc'; arg = { param($e, $s) "convert --overwrite --to pdf --out `"$s`" `"$e`"" } }
    oxdocx     = @{ exe = "$m\oxdocx\oxdocx.exe"; ext = , 'docx'; arg = { param($e, $s) "`"$e`" `"$s`"" } }
    oxidocs    = @{ exe = "$m\oxi-src\target\release\oxidocs.exe"; ext = 'docx', 'xlsx', 'pptx'; arg = { param($e, $s) "$([IO.Path]::GetExtension($e).Substring(1))-to-pdf --quiet `"$e`" `"$s`"" } }
    office2pdf = @{ exe = "$m\office2pdf\office2pdf-v0.12.1-x86_64-pc-windows-msvc\office2pdf.exe"; ext = 'docx', 'xlsx', 'pptx'; arg = { param($e, $s) "--xlsx-ui-script latin -o `"$s`" `"$e`"" } }
}

Add-Type -AssemblyName System.Runtime.WindowsRuntime
[void][Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
[void][Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType = WindowsRuntime]
[void][Windows.Storage.Streams.InMemoryRandomAccessStream, Windows.Storage.Streams, ContentType = WindowsRuntime]
$tareas = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 }
$conValor = $tareas | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
$sinValor = $tareas | Where-Object { $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncAction' } | Select-Object -First 1
function Wait-Valor($op, $tipo) { $t = $conValor.MakeGenericMethod($tipo).Invoke($null, @($op)); $t.Wait(); $t.Result }

function Export-Paginas($pdf, $carpeta) {
    New-Item -ItemType Directory -Force $carpeta | Out-Null
    $f = Wait-Valor ([Windows.Storage.StorageFile]::GetFileFromPathAsync((Resolve-Path $pdf).Path)) ([Windows.Storage.StorageFile])
    $d = Wait-Valor ([Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($f)) ([Windows.Data.Pdf.PdfDocument])
    for ($i = 0; $i -lt $d.PageCount; $i++) {
        $p = $d.GetPage($i)
        $o = New-Object Windows.Data.Pdf.PdfPageRenderOptions
        $o.DestinationWidth = [uint32]($p.Size.Width * 1.25)
        $s = New-Object Windows.Storage.Streams.InMemoryRandomAccessStream
        $sinValor.Invoke($null, @($p.RenderToStreamAsync($s, $o))).Wait()
        $w = [IO.File]::Create("$carpeta\$($i + 1).png")
        [System.IO.WindowsRuntimeStreamExtensions]::AsStreamForRead($s.GetInputStreamAt(0)).CopyTo($w)
        $w.Close(); $s.Dispose(); $p.Dispose()
    }
}

if (Test-Path $Salida) { throw "Ya existe $Salida; indica otra carpeta con -Salida." }
New-Item -ItemType Directory -Force $Salida | Out-Null
foreach ($r in Get-ChildItem "$Docs\ref" -Filter *.pdf) { Export-Paginas $r.FullName "$Salida\ref\$($r.BaseName)" }
foreach ($n in $motores.Keys) {
    $q = $motores[$n]
    foreach ($d in Get-ChildItem $Docs -File | Where-Object { $_.Extension.TrimStart('.') -in $q.ext }) {
        New-Item -ItemType Directory -Force "$Salida\$n" | Out-Null
        $pdf = "$Salida\$n\$($d.Name).pdf"; $t = @(); $mem = 0; $err = ''
        foreach ($i in 1..$Veces) {
            $si = New-Object Diagnostics.ProcessStartInfo $q.exe, (& $q.arg $d.FullName $pdf)
            $si.UseShellExecute = $false; $si.CreateNoWindow = $true; $si.RedirectStandardError = $true; $si.RedirectStandardOutput = $true
            $c = [Diagnostics.Stopwatch]::StartNew(); $p = [Diagnostics.Process]::Start($si)
            $e = $p.StandardError.ReadToEndAsync(); [void]$p.StandardOutput.ReadToEndAsync()
            while (-not $p.WaitForExit(5)) { try { $p.Refresh(); $mem = [math]::Max($mem, $p.PeakWorkingSet64) } catch { } }
            $t += $c.ElapsedMilliseconds; if ($p.ExitCode) { $err = "salida $($p.ExitCode): $($e.Result)" }
        }
        $o = $t | Select-Object -Skip 1 | Sort-Object
        "{0,-11}{1,-20} primera {2,5} ms   despues {3,5} ms   memoria {4,4} MB {5}" -f $n, $d.Name, $t[0], $o[[int][math]::Floor($o.Count / 2)], [int]($mem / 1MB), $err
        if (Test-Path $pdf) { Export-Paginas $pdf "$Salida\$n\$($d.Name)" }
    }
}
