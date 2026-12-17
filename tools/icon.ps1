# Draws the program's icon (CornerTill.Pos\Assets\app.ico): a shop front, in plain shapes.
param([string]$Out = "$PSScriptRoot\..\CornerTill.Pos\Assets\app.ico")
Add-Type -AssemblyName System.Drawing
function Round($x, $y, $w, $h, $r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, 2*$r, 2*$r, 180, 90); $p.AddArc($x+$w-2*$r, $y, 2*$r, 2*$r, 270, 90)
    $p.AddArc($x+$w-2*$r, $y+$h-2*$r, 2*$r, 2*$r, 0, 90); $p.AddArc($x, $y+$h-2*$r, 2*$r, 2*$r, 90, 90)
    $p.CloseFigure(); return ,$p
}
function Brush($hex) { New-Object Drawing.SolidBrush ([Drawing.ColorTranslator]::FromHtml($hex)) }
$pngs = foreach ($size in 16, 24, 32, 48, 64, 128, 256) {
    $b = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($size / 256, $size / 256)
    $g.FillPath((Brush '#0F6FA3'), (Round 4 4 248 248 52))
    $g.FillPath((Brush '#FFFFFF'), (Round 56 112 144 92 8))          # the shop
    $g.FillRectangle((Brush '#0F6FA3'), 76, 142, 46, 62)             # door
    $g.FillRectangle((Brush '#9BD0EA'), 136, 142, 46, 34)            # window
    $colours = '#FFB020', '#E4F1F8', '#FFB020', '#E4F1F8', '#FFB020'  # awning
    for ($i = 0; $i -lt 5; $i++) {
        $x = 43 + $i * 34
        $g.FillRectangle((Brush $colours[$i]), $x, 58, 34.5, 50)
        $g.FillPie((Brush $colours[$i]), $x, 88, 34, 36, 0, 180)
    }
    $m = New-Object IO.MemoryStream
    $b.Save($m, [Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $b.Dispose()
    [pscustomobject]@{ Size = $size; Data = $m.ToArray() }
}
$f = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $f
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$pngs.Count)
$at = 6 + 16 * $pngs.Count
foreach ($p in $pngs) {
    $w.Write([byte]($p.Size % 256)); $w.Write([byte]($p.Size % 256)); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$p.Data.Length); $w.Write([uint32]$at); $at += $p.Data.Length
}
foreach ($p in $pngs) { $w.Write([byte[]]$p.Data) }
[IO.File]::WriteAllBytes([IO.Path]::GetFullPath($Out), $f.ToArray())
[IO.File]::WriteAllBytes([IO.Path]::GetFullPath("$PSScriptRoot\..\docs\icon.png"), $pngs[-1].Data)
