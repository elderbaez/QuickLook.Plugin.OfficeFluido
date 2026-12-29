# Crea documentos de prueba con el Office instalado y su PDF de referencia.
param([string]$Salida = "$PSScriptRoot\docs")
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Salida, "$Salida\ref" | Out-Null
Add-Type -AssemblyName System.Drawing

$img = "$Salida\imagen.png"
$b = New-Object Drawing.Bitmap 600, 360
$g = [Drawing.Graphics]::FromImage($b)
$g.Clear([Drawing.Color]::SteelBlue)
$g.FillEllipse([Drawing.Brushes]::Gold, 60, 40, 240, 240)
$g.FillRectangle([Drawing.Brushes]::Firebrick, 340, 120, 200, 180)
$g.Dispose(); $b.Save($img); $b.Dispose()

$frases = 'La obra se ejecutará conforme al proyecto aprobado y a las indicaciones de la dirección facultativa.',
    'Los materiales empleados cumplirán la normativa vigente, y su recepción quedará documentada en el libro de órdenes.',
    'Cualquier modificación deberá acordarse por escrito antes de su ejecución; en caso contrario, no dará derecho a pago alguno.',
    'El plazo comenzará a contar desde la firma del acta de replanteo.',
    'Se prestará especial atención a la estanqueidad de la cubierta, a los encuentros con los petos y a la evacuación de aguas pluviales.',
    'Según los cálculos adjuntos, la carga máxima admisible es de 3,5 kN/m² en las zonas de paso.'
$script:semilla = 7
function Get-Parrafo([int]$n) {
    (1..$n | ForEach-Object { $script:semilla = ($script:semilla * 31 + 11) % 997; $frases[$script:semilla % $frases.Count] }) -join ' '
}
function Close-Com($app) {
    [void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($app)
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
}

# ---------------------------------------------------------------- Word
$w = New-Object -ComObject Word.Application
$w.Visible = $false; $w.DisplayAlerts = 0
function Add-Texto($s, $texto, [int]$estilo = -1) { $s.Style = $s.Document.Styles.Item($estilo); $s.TypeText($texto); $s.TypeParagraph() }
function Save-Word($d, $nombre) {
    if ($d.TablesOfContents.Count) { $d.TablesOfContents.Item(1).Update() }
    $d.SaveAs2("$Salida\$nombre.docx", 16)
    $d.ExportAsFixedFormat("$Salida\ref\$nombre.docx.pdf", 17)
}
try {
    # Memoria: índice, encabezado, listas, notas, imagen, celdas unidas, columnas y hoja apaisada.
    $d = $w.Documents.Add(); $s = $w.Selection
    Add-Texto $s 'Memoria descriptiva' -63
    [void]$d.TablesOfContents.Add($s.Range, $true, 1, 2); [void]$s.EndKey(6); $s.InsertBreak(7)
    $sec = $d.Sections.Item(1)
    $sec.Headers.Item(1).Range.Text = "Reforma de vivienda`tExpediente 2026-114"
    [void]$sec.Footers.Item(1).PageNumbers.Add(1)
    foreach ($k in 1..4) {
        Add-Texto $s "$k. Capítulo de prueba" -2
        Add-Texto $s "$k.1 Antecedentes" -3
        Add-Texto $s (Get-Parrafo 5)
        $nota = $d.Footnotes.Add($s.Paragraphs.Item(1).Previous(1).Range.Sentences.Item(1)); $nota.Range.Text = "Nota $k al pie, con una aclaración breve."
        Add-Texto $s "$k.2 Condiciones" -3
        foreach ($i in 1..4) { Add-Texto $s (Get-Parrafo 1) -49 }
        foreach ($i in 1..3) { Add-Texto $s (Get-Parrafo 2) -50 }
        $s.Style = $d.Styles.Item(-1)
        if ($k -eq 2) { $p = $s.InlineShapes.AddPicture($img); $p.Width = 260; $p.Height = 156; $s.TypeParagraph() }
        if ($k -eq 3) {
            $t = $d.Tables.Add($s.Range, 6, 4); $t.Borders.Enable = 1
            foreach ($f in 1..6) { foreach ($c in 1..4) { $t.Cell($f, $c).Range.Text = if ($f -eq 1) { ('Partida', 'Unidad', 'Cantidad', 'Importe')[$c - 1] } else { "$($f * $c * 17),50" } } }
            $t.Rows.Item(1).Shading.BackgroundPatternColor = 0xE6D5C0; $t.Rows.Item(1).Range.Bold = 1
            $t.Cell(6, 1).Merge($t.Cell(6, 3)); $t.Cell(6, 1).Range.Text = 'Total'
            [void]$s.EndKey(6); $s.TypeParagraph()
        }
        Add-Texto $s (Get-Parrafo 6)
    }
    $s.InsertBreak(3); $s.PageSetup.TextColumns.SetCount(2)
    foreach ($i in 1..4) { Add-Texto $s (Get-Parrafo 6) }
    $s.InsertBreak(2); $s.PageSetup.TextColumns.SetCount(1); $s.PageSetup.Orientation = 1
    Add-Texto $s 'Anexo apaisado' -2; Add-Texto $s (Get-Parrafo 8)
    Save-Word $d 'memoria'
    $d.SaveAs2("$Salida\antiguo.doc", 0); $d.ExportAsFixedFormat("$Salida\ref\antiguo.doc.pdf", 17)
    $d.Close([ref]0)

    # Contrato: Times justificado, márgenes, tabuladores, sangrías, firma.
    $d = $w.Documents.Add(); $s = $w.Selection
    $n = $d.Styles.Item(-1); $n.Font.Name = 'Times New Roman'; $n.Font.Size = 11.5
    $n.ParagraphFormat.Alignment = 3; $n.ParagraphFormat.SpaceAfter = 7; $n.ParagraphFormat.LineSpacingRule = 1
    $d.PageSetup.LeftMargin = 85; $d.PageSetup.RightMargin = 70
    $s.ParagraphFormat.Alignment = 1; $s.Font.Bold = 1; $s.Font.Size = 15; $s.TypeText('CONTRATO DE EJECUCIÓN DE OBRA'); $s.TypeParagraph()
    $s.ParagraphFormat.Reset(); $s.Font.Reset()
    foreach ($k in 1..14) {
        $s.Font.Bold = 1; $s.TypeText("Cláusula ${k}ª.- "); $s.Font.Bold = 0; $s.TypeText((Get-Parrafo 4)); $s.TypeParagraph()
        if ($k % 4 -eq 0) {
            [void]$s.ParagraphFormat.TabStops.Add(380, 2, 1); $s.ParagraphFormat.LeftIndent = 30
            foreach ($i in 1..3) { $s.TypeText("Plazo $i`t$($i * 1250),00 EUR"); $s.TypeParagraph() }
            $s.ParagraphFormat.Reset()
        }
    }
    $t = $d.Tables.Add($s.Range, 2, 2); $t.Cell(1, 1).Range.Text = 'EL PROMOTOR'; $t.Cell(1, 2).Range.Text = 'EL CONTRATISTA'; $t.Rows.Item(2).Height = 60
    Save-Word $d 'contrato'; $d.Close([ref]0)

    # Currículum: tabla de maquetación con fondo, cuadro de texto, imagen flotante.
    $d = $w.Documents.Add(); $s = $w.Selection
    $n = $d.Styles.Item(-1); $n.Font.Name = 'Calibri'; $n.Font.Size = 10.5
    $t = $d.Tables.Add($s.Range, 1, 2); $t.AllowAutoFit = $false
    $t.Columns.Item(1).Width = 150; $t.Columns.Item(2).Width = 300
    $t.Cell(1, 1).Shading.BackgroundPatternColor = 0x5A3C1E; $t.Cell(1, 1).Range.Font.Color = 0xFFFFFF
    $t.Cell(1, 1).Range.Text = "Contacto`rCalle Mayor 12`rCiudad`r`rIdiomas`rEspañol`rInglés`r`rProgramas`rAutoCAD`rRevit"
    $t.Cell(1, 2).Range.Text = "Persona de Prueba`rArquitectura técnica`r" + ((1..5 | ForEach-Object { "Puesto $_ (20$($_ + 15))`r" + (Get-Parrafo 3) }) -join "`r")
    $t.Cell(1, 2).Range.Paragraphs.Item(1).Range.Font.Size = 24
    [void]$s.EndKey(6)
    $x = $d.Shapes.AddTextbox(1, 330, 560, 160, 60); $x.TextFrame.TextRange.Text = 'Cuadro de texto con borde y fondo'; $x.Fill.ForeColor.RGB = 0xCCF2FF
    $f = $d.Shapes.AddPicture($img); $f.WrapFormat.Type = 0; $f.Width = 120; $f.Height = 72; $f.Top = 470
    Add-Texto $s (Get-Parrafo 7)
    Save-Word $d 'curriculum'; $d.Close([ref]0)
}
finally { $w.Quit([ref]0); Close-Com $w }

# ---------------------------------------------------------------- Excel
$x = New-Object -ComObject Excel.Application
$x.Visible = $false; $x.DisplayAlerts = $false
try {
    $l = $x.Workbooks.Add(); $h = $l.Worksheets.Item(1); $h.Name = 'Presupuesto'
    $h.Range('A1').Value2 = 'Presupuesto de reforma'; $h.Range('A1:F1').Merge(); $h.Range('A1').Font.Size = 18; $h.Range('A1').HorizontalAlignment = -4108
    $i = 1; foreach ($c in 'Partida', 'Descripción', 'Ud.', 'Cantidad', 'Precio', 'Importe') { $h.Cells.Item(3, $i).Value2 = $c; $i++ }
    foreach ($f in 4..40) {
        $h.Cells.Item($f, 1).Value2 = "P-$f"; $h.Cells.Item($f, 2).Value2 = $frases[$f % 6].Substring(0, 34); $h.Cells.Item($f, 3).Value2 = 'm²'
        $h.Cells.Item($f, 4).Formula = [string]("=" + $f + "*3.5"); $h.Cells.Item($f, 5).Formula = [string]("=12.75+" + $f); $h.Cells.Item($f, 6).Formula = "=D$f*E$f"
    }
    $h.Range('F41').Formula = '=SUM(F4:F40)'; $h.Range('A41').Value2 = 'Total'; $h.Range('A41:F41').Font.Bold = $true
    $h.Range('D4:D40').NumberFormat = '#,##0.00'; $h.Range('E4:F41').NumberFormat = '#,##0.00 "€"'
    $h.Range('A3:F3').Interior.Color = 0x8B4A1F; $h.Range('A3:F3').Font.Color = 0xFFFFFF
    $h.Range('A3:F41').Borders.LineStyle = 1; [void]$h.Range('A3:F41').Columns.AutoFit()
    [void]$h.Range('F4:F40').FormatConditions.AddDatabar()
    $k = $h.Shapes.AddChart2(201, 51, 20, 660, 420, 220).Chart; $k.SetSourceData($h.Range('E3:F12'))
    $o = $l.Worksheets.Add([Type]::Missing, $h); $o.Name = 'Ancha'
    foreach ($f in 1..30) { foreach ($c in 1..16) { $o.Cells.Item($f, $c).Formula = [string]$(if ($f -eq 1) { "Mes $c" } else { $f * $c }) } }
    $l.SaveAs("$Salida\presupuesto.xlsx", 51); $l.ExportAsFixedFormat(0, "$Salida\ref\presupuesto.xlsx.pdf"); $l.Close($false)
}
finally { $x.Quit(); Close-Com $x }

# ---------------------------------------------------------------- PowerPoint
$antes = @(Get-Process POWERPNT -ErrorAction SilentlyContinue).Count
$p = New-Object -ComObject PowerPoint.Application
try {
    $d = $p.Presentations.Add(0)
    $a = $d.Slides.Add(1, 1); $a.Shapes.Item(1).TextFrame.TextRange.Text = 'Reforma integral'; $a.Shapes.Item(2).TextFrame.TextRange.Text = 'Presentación de prueba'
    $a.FollowMasterBackground = 0; $a.Background.Fill.TwoColorGradient(1, 1); $a.Background.Fill.ForeColor.RGB = 0xF0D9B5
    $a = $d.Slides.Add(2, 2); $a.Shapes.Item(1).TextFrame.TextRange.Text = 'Puntos principales'; $a.Shapes.Item(2).TextFrame.TextRange.Text = ($frases[0..3] -join "`r")
    $a = $d.Slides.Add(3, 11); $a.Shapes.Item(1).TextFrame.TextRange.Text = 'Formas e imagen'
    [void]$a.Shapes.AddPicture($img, 0, -1, 60, 150, 300, 180)
    $o = $a.Shapes.AddShape(5, 420, 150, 220, 90); $o.TextFrame.TextRange.Text = 'Rectángulo redondeado'; $o.Fill.ForeColor.RGB = 0x50A000; $o.Shadow.Visible = -1
    $o = $a.Shapes.AddShape(33, 420, 270, 220, 70); $o.TextFrame.TextRange.Text = 'Flecha'; $o.Rotation = 8
    $a = $d.Slides.Add(4, 11); $a.Shapes.Item(1).TextFrame.TextRange.Text = 'Tabla'
    $t = $a.Shapes.AddTable(5, 4, 60, 150, 780, 240).Table
    foreach ($f in 1..5) { foreach ($c in 1..4) { $t.Cell($f, $c).Shape.TextFrame.TextRange.Text = if ($f -eq 1) { "Columna $c" } else { "$($f * $c)" } } }
    $d.SaveAs("$Salida\presentacion.pptx", 24); $d.SaveAs("$Salida\ref\presentacion.pptx.pdf", 32); $d.Close()
}
finally { if ($antes -eq 0) { $p.Quit() }; Close-Com $p }
Get-ChildItem $Salida, "$Salida\ref" -File | Select-Object Name, Length
