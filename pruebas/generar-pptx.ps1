# Una presentación con lo habitual (formas, tabla, gráfico, imagen, degradados, SmartArt)
# hecha con PowerPoint, y cada diapositiva como PNG para comparar.
$ErrorActionPreference = 'Stop'
$docs = "$PSScriptRoot\docs"
$ref = "$docs\ref\pptx"
New-Item -ItemType Directory -Force $ref | Out-Null
$habia = [bool](Get-Process POWERPNT -ErrorAction SilentlyContinue)
$app = New-Object -ComObject PowerPoint.Application
$p = $app.Presentations.Add(-1)   # AddChart2 necesita ventana
try {
    $p.PageSetup.SlideWidth = 960; $p.PageSetup.SlideHeight = 540

    $s = $p.Slides.Add(1, 1)   # portada
    $s.Shapes.Item(1).TextFrame.TextRange.Text = 'Informe de avance de obra'
    $s.Shapes.Item(2).TextFrame.TextRange.Text = "Edificio Los Álamos`rDiciembre 2026"

    $s = $p.Slides.Add(2, 2)   # viñetas con niveles
    $s.Shapes.Item(1).TextFrame.TextRange.Text = 'Puntos principales'
    $t = $s.Shapes.Item(2).TextFrame.TextRange
    $t.Text = "Estructura terminada al 100 %`rInstalaciones en curso`rElectricidad: 60 %`rSanitaria: 45 %`rCarpintería pendiente de aprobación por la dirección de obra"
    $t.Paragraphs(3).IndentLevel = 2; $t.Paragraphs(4).IndentLevel = 2
    $t.Paragraphs(1).Words(1).Font.Bold = -1
    $t.Paragraphs(2).Font.Color.RGB = 0x2222C0

    $s = $p.Slides.Add(3, 11)  # formas
    $s.Shapes.Item(1).TextFrame.TextRange.Text = 'Formas y colores'
    $tipos = 1, 5, 9, 7, 4, 33, 52, 92, 12, 21
    for ($i = 0; $i -lt $tipos.Count; $i++) {
        $f = $s.Shapes.AddShape($tipos[$i], 40 + 180 * ($i % 5), 140 + 160 * [math]::Floor($i / 5), 150, 110)
        $f.Fill.ForeColor.ObjectThemeColor = 5 + ($i % 6)
        $f.TextFrame.TextRange.Text = "Forma $($i + 1)"
    }
    $s.Shapes.Item(2).Fill.TwoColorGradient(1, 1)
    $s.Shapes.Item(3).Shadow.Visible = -1
    $s.Shapes.Item(4).Rotation = 20
    $l = $s.Shapes.AddConnector(1, 60, 480, 900, 480); $l.Line.EndArrowheadStyle = 2; $l.Line.Weight = 3

    $s = $p.Slides.Add(4, 11)  # tabla
    $s.Shapes.Item(1).TextFrame.TextRange.Text = 'Presupuesto'
    $tb = $s.Shapes.AddTable(5, 4, 60, 140, 840, 250).Table
    $filas = @(@('Rubro', 'Previsto', 'Ejecutado', '%'), @('Excavación', '120.000', '118.500', '99'), @('Hormigón', '840.000', '812.000', '97'), @('Mampostería', '310.000', '204.000', '66'), @('Pintura', '95.000', '0', '0'))
    for ($f = 0; $f -lt 5; $f++) { for ($c = 0; $c -lt 4; $c++) { $tb.Cell($f + 1, $c + 1).Shape.TextFrame.TextRange.Text = $filas[$f][$c] } }

    $s = $p.Slides.Add(5, 11)  # gráfico
    $s.Shapes.Item(1).TextFrame.TextRange.Text = 'Avance mensual'
    $g = $s.Shapes.AddChart2(-1, 51, 100, 130, 760, 370).Chart
    $g.ChartData.Workbook.Application.WindowState = -4140
    $g.ChartData.Workbook.Close()

    $s = $p.Slides.Add(6, 11)  # imagen, fondo y texto suelto
    $s.Shapes.Item(1).TextFrame.TextRange.Text = 'Imagen y fondo'
    $s.FollowMasterBackground = 0
    $s.Background.Fill.ForeColor.RGB = 0x3A2A1F
    $s.Shapes.Item(1).TextFrame.TextRange.Font.Color.RGB = 0xFFFFFF
    $null = $s.Shapes.AddPicture("$docs\imagen.png", 0, -1, 80, 140, 420, 280)
    $c = $s.Shapes.AddTextbox(1, 540, 160, 340, 200)
    $c.TextFrame.WordWrap = -1
    $c.TextFrame.TextRange.Text = 'Un cuadro de texto con varias líneas para comprobar que el ajuste coincide con el de PowerPoint: mismo ancho, mismos saltos y la misma letra.'
    $c.TextFrame.TextRange.Font.Color.RGB = 0xE0E0E0; $c.TextFrame.TextRange.Font.Size = 24

    $s = $p.Slides.Add(7, 11)  # SmartArt
    $s.Shapes.Item(1).TextFrame.TextRange.Text = 'Proceso'
    $proceso = $app.SmartArtLayouts.Item('urn:microsoft.com/office/officeart/2005/8/layout/process1')
    $a = $s.Shapes.AddSmartArt($proceso, 80, 150, 800, 300).SmartArt
    $i = 0; foreach ($n in 'Proyecto', 'Permisos', 'Obra') { $i++; $a.AllNodes.Item($i).TextFrame2.TextRange.Text = $n }

    $p.SaveAs("$docs\diapositivas.pptx", 24)
    foreach ($d in $p.Slides) { $d.Export("$ref\$($d.SlideIndex).png", 'PNG', 960, 540) }
    "$($p.Slides.Count) diapositivas"
} finally {
    $p.Close()
    if (-not $habia -and $app.Presentations.Count -eq 0) { $app.Quit() }
}
