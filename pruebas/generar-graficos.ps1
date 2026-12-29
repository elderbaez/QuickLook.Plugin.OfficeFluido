# Libro con gráficos, reglas con fórmulas, minigráficos, formas agrupadas y una imagen EMF,
# más lo que enseña Excel (imagen de cada gráfico y color de cada celda) para comparar.
param([string]$Salida = "$PSScriptRoot\docs")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force "$Salida\ref\graficos" | Out-Null

$emf = "$Salida\dibujo.emf"
$bm = New-Object Drawing.Bitmap 10, 10; $gb = [Drawing.Graphics]::FromImage($bm); $hdc = $gb.GetHdc()
$mf = New-Object Drawing.Imaging.Metafile($emf, $hdc, (New-Object Drawing.Rectangle 0, 0, 300, 150), [Drawing.Imaging.MetafileFrameUnit]::Pixel)
$gm = [Drawing.Graphics]::FromImage($mf)
$gm.FillRectangle([Drawing.Brushes]::SeaGreen, 0, 0, 300, 150); $gm.FillEllipse([Drawing.Brushes]::White, 30, 25, 100, 100)
$gm.DrawString('EMF', (New-Object Drawing.Font 'Arial', 36), [Drawing.Brushes]::White, 160, 45)
$gm.Dispose(); $mf.Dispose(); $gb.ReleaseHdc($hdc); $gb.Dispose(); $bm.Dispose()

$x = New-Object -ComObject Excel.Application
$x.Visible = $false; $x.DisplayAlerts = $false
function Put($h, $ref, $v) { $h.Range($ref).Formula = [string]$v }
try {
    $l = $x.Workbooks.Add(); $h = $l.Worksheets.Item(1); $h.Name = 'Datos'
    $filas = @(@('Mes','Obra','Materiales','Margen'), @('Enero',120,80,0.12), @('Febrero',150,95,0.18), @('Marzo',90,110,-0.05), @('Abril',180,100,0.22), @('Mayo',210,130,0.25), @('Junio',160,120,0.15))
    foreach ($f in 0..6) { foreach ($c in 0..3) { $h.Cells.Item($f + 1, $c + 1).Formula = [string]::Format([Globalization.CultureInfo]::InvariantCulture, "{0}", $filas[$f][$c]) } }
    $h.Range('D2:D7').NumberFormat = '0%'
    foreach ($f in 1..7) { Put $h "F$f" "=A$f"; Put $h "G$f" "=B$f"; Put $h "H$f" "=D$f"; Put $h "J$f" "=A$f"; Put $h "K$f" "=D$f" }; $h.Range('H2:H7').NumberFormat = '0%'; $h.Range('K2:K7').NumberFormat = '0%'

    $g = $l.Worksheets.Add([Type]::Missing, $h); $g.Name = 'Graficos'
    $tipos = @(@('columnas',51,'A1:C7'), @('apiladas',52,'A1:C7'), @('porciento',53,'A1:C7'), @('barras',57,'A1:C7'), @('lineas',4,'A1:C7'), @('marcas',65,'A1:C7'),
        @('areas',76,'A1:C7'), @('tarta',5,'A1:B7'), @('anillo',-4120,'A1:C7'), @('dispersion',-4169,'B1:C7'), @('suave',72,'B1:C7'), @('radial',-4151,'A1:C7'), @('combinado',51,'F1:H7'), @('negativos',51,'J1:K7'))
    $i = 0
    foreach ($t in $tipos) {
        $forma = $g.Shapes.AddChart2(-1, $t[1], 10 + 370 * ($i % 3), 10 + 230 * [math]::Floor($i / 3), 360, 220)
        $k = $forma.Chart
        $k.SetSourceData($h.Range($t[2]))
        $k.HasTitle = $true; $k.ChartTitle.Text = "Gráfico de $($t[0])"
        if ($t[0] -eq 'tarta') { $k.SeriesCollection(1).HasDataLabels = $true; $k.SeriesCollection(1).DataLabels().ShowPercentage = $true; $k.SeriesCollection(1).DataLabels().ShowValue = $false }
        if ($t[0] -eq 'columnas') { $k.SeriesCollection(1).HasDataLabels = $true; $k.Axes(2).HasTitle = $true; $k.Axes(2).AxisTitle.Text = 'Miles' }
        if ($t[0] -eq 'combinado') { $s = $k.SeriesCollection(2); $s.AxisGroup = 2; $s.ChartType = 65 }
        $i++
    }
    foreach ($n in 1..$g.ChartObjects().Count) { [void]$g.ChartObjects($n).Chart.Export("$Salida\ref\graficos\$($tipos[$n - 1][0]).png") }

    # ---------------- reglas con fórmulas (se escriben en inglés y Excel las traduce)
    $r = $l.Worksheets.Add([Type]::Missing, $g); $r.Name = 'Reglas'
    foreach ($f in 1..20) {
        Put $r "A$f" @('Norte','Sur','Este','Oeste')[$f % 4]; Put $r "B$f" (($f * 7) % 23); Put $r "C$f" "=B$f-10"; Put $r "D$f" "=DATE(2026,12,$($f + 10))"
        Put $r "E$f" @('Hecho','Pendiente','En curso','')[$f % 4]; Put $r "F$f" "Dato $($f % 6)"
    }
    $r.Range('D1:D20').NumberFormat = 'dd/mm/yyyy'; Put $r 'H1' 15
    function Regla($rango, $formula, $color) {
        # La fórmula local se obtiene escribiéndola un momento en la primera celda del rango.
        $celda = $r.Range($rango).Cells.Item(1, 1); $antes = $celda.Formula
        $celda.Formula = [string]$formula; $local = $celda.FormulaLocal; $celda.Formula = [string]$antes
        $r.Activate(); [void]$celda.Select()
        $q = $r.Range($rango).FormatConditions.Add(2, [Type]::Missing, $local); $q.Interior.Color = $color
    }
    Regla 'A1:A20' '=$E1="Hecho"' 0xCEEFC6
    Regla 'B1:B20' '=AND($B1>10,$C1<8)' 0x9CEBFF
    Regla 'C1:C20' '=MOD(ROW(),2)=0' 0xF2E6DC
    Regla 'D1:D20' '=D1<DATE(2026,12,20)' 0xCEC7FF
    Regla 'E1:E20' '=ISBLANK(E1)' 0x808080
    Regla 'F1:F20' '=COUNTIF($F$1:$F$20,F1)>3' 0x00C0FF
    Regla 'G1:G20' '=OR(LEFT($A1,1)="N",ISNUMBER(SEARCH("cur",$E1)))' 0xEECCAA
    $q = $r.Range('B1:B20').FormatConditions.Add(1, 5, '=$H$1'); $q.Font.Bold = $true; $q.Font.Color = 0x0000C0
    $lineas = foreach ($f in 1..20) { foreach ($c in 1..7) { $d = $r.Cells.Item($f, $c).DisplayFormat; "$f`t$c`t$(if ($d.Interior.ColorIndex -eq -4142) { '' } else { '{0:X6}' -f [int]$d.Interior.Color })`t$([bool]$d.Font.Bold)" } }
    [IO.File]::WriteAllLines("$Salida\ref\reglas.txt", [string[]]$lineas)

    # ---------------- minigráficos, formas agrupadas e imagen EMF
    $o = $l.Worksheets.Add([Type]::Missing, $r); $o.Name = 'Adornos'
    foreach ($f in 1..4) { foreach ($c in 1..6) { $o.Cells.Item($f, $c).Formula = [string]((($f * $c * 7) % 13) - 4) } }
    [void]$o.Range('G1').SparklineGroups.Add(1, 'A1:F1'); [void]$o.Range('G2').SparklineGroups.Add(2, 'A2:F2'); [void]$o.Range('G3:G4').SparklineGroups.Add(3, 'A3:F4')
    $o.Columns.Item(7).ColumnWidth = 20; $o.Range('1:4').RowHeight = 28
    $a = $o.Shapes.AddShape(9, 20, 150, 90, 60); $a.TextFrame2.TextRange.Text = 'Uno'
    $b = $o.Shapes.AddShape(5, 140, 150, 120, 60); $b.TextFrame2.TextRange.Text = 'Dos'; $b.Fill.ForeColor.RGB = 0x3399FF
    $c = $o.Shapes.AddConnector(1, 110, 180, 140, 180); $c.Line.ForeColor.RGB = 0
    [void]$o.Shapes.Range([object[]]@($a.Name, $b.Name, $c.Name)).Group()
    [void]$o.Shapes.AddPicture($emf, 0, -1, 300, 140, 200, 100)

    $g.Activate()
    $l.SaveAs("$Salida\graficos.xlsx", 51); $l.Close($false)
}
finally { $x.Quit(); [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($x); [GC]::Collect(); [GC]::WaitForPendingFinalizers() }
