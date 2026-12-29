# Crea libros de Excel de prueba con el Office instalado: uno con de todo, otro con fechas y formatos, y uno enorme.
param([string]$Salida = "$PSScriptRoot\docs")
$ErrorActionPreference = 'Stop'
$x = New-Object -ComObject Excel.Application
$x.Visible = $false; $x.DisplayAlerts = $false
# NumberFormat usa los separadores regionales: aquí, los ingleses (y al final, los que había).
$sep = $x.DecimalSeparator, $x.ThousandsSeparator, $x.UseSystemSeparators
$x.DecimalSeparator = "."; $x.ThousandsSeparator = ","; $x.UseSystemSeparators = $false
# PowerShell se lía con las matrices en Value2: se asigna por reflexión.
function Set-Matriz($r, $v) { [void][System.__ComObject].InvokeMember('Value2', [Reflection.BindingFlags]::SetProperty, $null, $r, [object[]](, $v.PSObject.BaseObject)) }
function Put($h, $ref, $v) { $h.Range($ref).Formula = [string]$v }
try {
    # ------------------------------------------------ surtido
    $l = $x.Workbooks.Add(); $h = $l.Worksheets.Item(1); $h.Name = 'Obra'
    Put $h 'A1' 'Seguimiento de obra'; $h.Range('A1:H1').Merge(); $h.Range('A1').Font.Size = 20; $h.Range('A1').Font.Bold = $true
    $h.Range('A1').HorizontalAlignment = -4108; $h.Range('A1').Interior.Color = 0x5A3C1E; $h.Range('A1').Font.Color = 0xFFFFFF
    $i = 1; foreach ($c in 'Partida', 'Fecha', 'Importe', 'Avance', 'Estado', 'Notas', 'Escala', 'Icono') { $h.Cells.Item(3, $i).Value2 = $c; $i++ }
    foreach ($f in 4..40) {
        Put $h "A$f" "Partida $($f - 3)"; Put $h "B$f" "=DATE(2026,1,$f)"; Put $h "C$f" "=($f-15)*1234.567"; Put $h "D$f" "=($f-3)/40"
        Put $h "E$f" @('Hecho', 'Pendiente', 'En curso')[$f % 3]; Put $h "G$f" "=MOD($f*7,23)"; Put $h "H$f" "=MOD($f*5,17)"
    }
    Put $h 'F4' 'Un texto largo que se sale de su celda y no debería cortarse hasta la siguiente ocupada'
    Put $h 'F6' 'Texto con ajuste de línea que ocupa varias líneas dentro de la misma celda'; $h.Range('F6').WrapText = $true
    Put $h 'F8' 'Letra mezclada en una celda'; $h.Range('F8').Characters(7, 8).Font.Bold = $true; $h.Range('F8').Characters(7, 8).Font.Color = 0x0000FF
    Put $h 'F10' 'Girado'; $h.Range('F10').Orientation = 45; Put $h 'F11' 'Vertical'; $h.Range('F11').Orientation = 90
    Put $h 'F13' '=1/0'; Put $h 'F14' '=TRUE'; Put $h 'F15' '=NA()'; Put $h 'F16' '=IF(C16>0,SUM(C4:C16),"negativo, ojo")'
    Put $h 'F18' 'Unida en bloque'; $h.Range('F18:F21').Merge(); $h.Range('F18').VerticalAlignment = -4108; $h.Range('F18').HorizontalAlignment = -4108; $h.Range('F18').Interior.Color = 0xCCF2FF
    $h.Range('C4:C40').NumberFormat = '_-* #,##0.00 "€"_-;[Rojo]-* #,##0.00 "€"_-;_-* "-"?? "€"_-;_-@_-'; $h.Range('D4:D40').NumberFormat = '0%'; $h.Range('B4:B40').NumberFormat = 'dd/mm/yyyy'
    $h.Range('A3:H3').Font.Bold = $true; $h.Range('A3:H3').Interior.Color = 0xE6D5C0; $h.Range('A3:H3').Borders.Item(9).LineStyle = -4119
    $h.Range('A4:E40').Borders.LineStyle = 1; $h.Range('A4:E40').Borders.Color = 0xBFBFBF
    $h.Range('A25:E25').Borders.Item(9).LineStyle = -4115; $h.Range('A30:E30').Borders.Item(9).Weight = 4
    [void]$h.Range('D4:D40').FormatConditions.AddDatabar(); [void]$h.Range('G4:G40').FormatConditions.AddColorScale(3); [void]$h.Range('H4:H40').FormatConditions.AddIconSetCondition()
    $q = $h.Range('E4:E40').FormatConditions.Add(1, 3, '="Hecho"'); $q.Interior.Color = 0xCEEFC6; $q.Font.Color = 0x006100
    $h.Columns.Item(1).ColumnWidth = 14; $h.Columns.Item(2).ColumnWidth = 12; $h.Columns.Item(3).ColumnWidth = 16; $h.Columns.Item(6).ColumnWidth = 24
    $h.Rows.Item(35).Hidden = $true; $h.Tab.Color = 0x50A000
    if (Test-Path "$Salida\imagen.png") { [void]$h.Shapes.AddPicture("$Salida\imagen.png", 0, -1, 700, 60, 200, 120) }
    $k = $h.Shapes.AddChart2(201, 51, 700, 200, 300, 180).Chart; $k.SetSourceData($h.Range('G3:G12')); $k.HasTitle = $true; $k.ChartTitle.Text = 'Escala por partida'
    $o = $h.Shapes.AddShape(1, 700, 400, 200, 50); $o.TextFrame2.TextRange.Text = 'Forma con texto'
    $h.Activate(); $x.ActiveWindow.SplitRow = 3; $x.ActiveWindow.SplitColumn = 1; $x.ActiveWindow.FreezePanes = $true

    $o = $l.Worksheets.Add([Type]::Missing, $h); $o.Name = 'Tablas'
    $n = 0
    foreach ($estilo in 'TableStyleMedium2', 'TableStyleMedium9', 'TableStyleLight1', 'TableStyleLight16', 'TableStyleMedium16', 'TableStyleLight9') {
        $f0 = 1 + 9 * [math]::Floor($n / 2); $c0 = 1 + 5 * ($n % 2)
        foreach ($c in 0..3) { $o.Cells.Item($f0, $c0 + $c).Value2 = "Campo $($c + 1)"; foreach ($f in 1..6) { $o.Cells.Item($f0 + $f, $c0 + $c).Value2 = [double]($f * ($c + 1)) } }
        $t = $o.ListObjects.Add(1, $o.Range($o.Cells.Item($f0, $c0), $o.Cells.Item($f0 + 6, $c0 + 3)), $null, 1); $t.TableStyle = $estilo; $n++
    }
    $o = $l.Worksheets.Add([Type]::Missing, $o); $o.Name = 'Sin cuadrícula'; $x.ActiveWindow.DisplayGridlines = $false; Put $o 'B2' 'Sin líneas'; $x.ActiveWindow.Zoom = 130
    $o = $l.Worksheets.Add([Type]::Missing, $o); $o.Name = 'Oculta'; $o.Visible = 0
    $h.Activate(); $l.SaveAs("$Salida\surtido.xlsx", 51)
    # Imagen de referencia de la primera pantalla.
    $l.ExportAsFixedFormat(0, "$Salida\ref\surtido.xlsx.pdf"); $l.Close($false)

    # ------------------------------------------------ formatos: lo que enseña Excel, para comparar celda a celda
    $l = $x.Workbooks.Add(); $h = $l.Worksheets.Item(1); $h.Name = 'Formatos'
    $formatos = 'General', '0', '0.00', '#,##0', '#,##0.00', '0%', '0.00%', '0.00E+00', '##0.0E+0', '# ?/?', '# ??/??', '# ?/8', '#,##0 "€"', '#,##0.00 "€";[Rojo]-#,##0.00 "€"', '#,##0,"K"', '0.0,,"M"',
        '_-* #,##0.00_-;-* #,##0.00_-;_-* "-"??_-', '000-00-0000', '00000', '0.0##', '?0.0?', '"Total: "0', '[>100]"alto";[<0]"bajo";0', '0;-0;"cero"', '(#,##0);(#,##0)', '#', '#.##', '+0;-0',
        'dd/mm/yyyy', 'd-mmm-yy', 'dddd, d mmmm yyyy', 'mmm-yy', 'h:mm', 'hh:mm:ss', 'h:mm AM/PM', '[h]:mm', '[mm]:ss', 'mm:ss.0', 'yyyy-mm-dd hh:mm', 'd/m/yy h:mm', 'mmmmm', '[$-C0A]d "de" mmmm "de" yyyy', '[$-409]mmmm d, yyyy', '[$$-409]#,##0.00', '@', '0" m²"'
    $valores = 0, 1, -1, 0.5, -0.001, 12.345, 1234.5, -1234.567, 1234567.891, 0.333333333, 99999999999, 123456789012, 0.0000123, 46022.75, 45000.123456, 60.5, 1.99999
    $v = New-Object 'object[,]' $formatos.Count, $valores.Count
    foreach ($a in 0..($formatos.Count - 1)) { foreach ($b in 0..($valores.Count - 1)) { $v[$a, $b] = [double]$valores[$b] } }
    Set-Matriz $h.Range($h.Cells.Item(1, 1), $h.Cells.Item($formatos.Count, $valores.Count)) $v
    foreach ($a in 0..($formatos.Count - 1)) { try { $h.Rows.Item($a + 1).NumberFormat = $formatos[$a] } catch { "Excel no acepta: $($formatos[$a])" } }
    $h.Columns.ColumnWidth = 40
    $lineas = foreach ($a in 0..($formatos.Count - 1)) { foreach ($b in 0..($valores.Count - 1)) { "$($a + 1)`t$($b + 1)`t$($formatos[$a])`t$($h.Cells.Item($a + 1, $b + 1).Text)" } }
    [IO.File]::WriteAllLines("$Salida\ref\formatos.txt", $lineas)
    $l.SaveAs("$Salida\formatos.xlsx", 51); $l.Close($false)

    # ------------------------------------------------ enorme: 100 000 filas por 12 columnas, con textos y fórmulas
    $l = $x.Workbooks.Add(); $h = $l.Worksheets.Item(1); $h.Name = 'Datos'
    $x.Calculation = -4135
    $nf = 100000; $v = New-Object 'object[,]' $nf, 10
    foreach ($a in 0..($nf - 1)) {
        $v[$a, 0] = "Cliente $($a % 5000)"; $v[$a, 1] = "Artículo n.º $a"; $v[$a, 2] = [double](45000 + $a % 700)
        for ($b = 3; $b -lt 10; $b++) { $v[$a, $b] = [double](($a * $b) % 9973) / 7 }
    }
    Set-Matriz $h.Range("A2:J$($nf + 1)") $v; $h.Range("C2:C$($nf + 1)").NumberFormat = 'dd/mm/yyyy'; $h.Range("D2:L$($nf + 1)").NumberFormat = '#,##0.00'
    $h.Range("K2:K$($nf + 1)").Formula = '=SUM(D2:J2)'; $h.Range("L2:L$($nf + 1)").Formula = '=K2*$D$2'
    foreach ($b in 1..12) { $h.Cells.Item(1, $b).Value2 = "Columna $b" }; $h.Range('A1:L1').AutoFilter() | Out-Null; $h.Columns.AutoFit() | Out-Null
    $x.Calculate(); $l.SaveAs("$Salida\enorme.xlsx", 51); $l.Close($false)
}
finally { $x.DecimalSeparator = $sep[0]; $x.ThousandsSeparator = $sep[1]; $x.UseSystemSeparators = $sep[2]; $x.Quit(); [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($x); [GC]::Collect(); [GC]::WaitForPendingFinalizers() }
Get-ChildItem $Salida -Filter *.xlsx | Select-Object Name, Length
