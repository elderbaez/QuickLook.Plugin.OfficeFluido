# Abre cada presentación con el complemento, cronometra y deja una hoja PNG por diapositiva.
param([string]$Salida, [string[]]$Libros)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
$ql = "$env:LOCALAPPDATA\Programs\QuickLook"
[void][Reflection.Assembly]::LoadFrom("$ql\QuickLook.Common.dll")
$a = [Reflection.Assembly]::LoadFrom("$PSScriptRoot\..\salida\QuickLook.Plugin.OfficeFluido\QuickLook.Plugin.OfficeFluido.dll")
$t = $a.GetType('QuickLook.Plugin.OfficeFluido.Documento')
New-Item -ItemType Directory -Force $Salida | Out-Null
foreach ($libro in $Libros -split ',') {
    $args_ = [object[]]@($libro, $null, $null)
    $r = [Diagnostics.Stopwatch]::StartNew()
    $estado = $t.GetMethod('Abrir').Invoke($null, $args_)
    "$([IO.Path]::GetFileName($libro)): abrir $($r.ElapsedMilliseconds) ms, $estado"
    $doc = $args_[2]
    if (-not $doc) { continue }
    $n = $t.GetField('Paginas').GetValue($doc)
    $r.Restart()
    for ($i = 0; $i -lt $n; $i++) {
        $tam = $t.GetMethod('Tam').Invoke($doc, [object[]]@($i))
        $k = 960 / $tam.Width
        $b = $t.GetMethod('Pintar').Invoke($doc, [object[]]@($i, [double]$k, 0, 0, 960, [int][math]::Round($tam.Height * $k), [double]96, $false))
        $png = New-Object Windows.Media.Imaging.PngBitmapEncoder
        $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b))
        $f = [IO.File]::Create("$Salida\$([IO.Path]::GetFileNameWithoutExtension($libro))_$($i + 1).png"); $png.Save($f); $f.Close()
    }
    "  $n diapositivas pintadas en $($r.ElapsedMilliseconds) ms"
}
