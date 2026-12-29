# Draws the app icon with WPF and writes a multi-size .ico. Run again after changing the artwork.
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$out = Join-Path $PSScriptRoot '..\src\Dropzone\Assets\Dropzone.ico'
function Brush($hex) { [Windows.Media.SolidColorBrush][Windows.Media.ColorConverter]::ConvertFromString($hex) }
function Render($size) {
    $v = New-Object Windows.Media.DrawingVisual
    $dc = $v.RenderOpen()
    $dc.PushTransform((New-Object Windows.Media.ScaleTransform ($size / 64), ($size / 64)))
    $dc.DrawRoundedRectangle((New-Object Windows.Media.LinearGradientBrush ([Windows.Media.ColorConverter]::ConvertFromString('#FF26262A')), ([Windows.Media.ColorConverter]::ConvertFromString('#FF050506')), 90), (New-Object Windows.Media.Pen (Brush '#33FFFFFF'), 1), (New-Object Windows.Rect 2, 2, 60, 60), 15, 15)
    # Two cards dropping into a tray.
    $dc.PushTransform((New-Object Windows.Media.RotateTransform -9, 26, 26))
    $dc.DrawRoundedRectangle((Brush '#FF4ADEA8'), $null, (New-Object Windows.Rect 16, 13, 20, 26), 4, 4)
    $dc.Pop()
    $dc.PushTransform((New-Object Windows.Media.RotateTransform 8, 38, 28))
    $dc.DrawRoundedRectangle((Brush '#FF6CB6FF'), $null, (New-Object Windows.Rect 28, 14, 20, 26), 4, 4)
    $dc.Pop()
    $tray = [Windows.Media.Geometry]::Parse('M10,35 L22,35 C24,35 24,41 27,41 L37,41 C40,41 40,35 42,35 L54,35 L54,46 C54,51 51,54 46,54 L18,54 C13,54 10,51 10,46 Z')
    $dc.DrawGeometry((Brush '#FFF4F1EA'), $null, $tray)
    $dc.Pop(); $dc.Close()
    $rtb = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $rtb.Render($v)
    $enc = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($rtb))
    $ms = New-Object IO.MemoryStream; $enc.Save($ms); , $ms.ToArray()
}
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = $sizes | ForEach-Object { , (Render $_) }
$fs = [IO.File]::Create($out); $w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $b = [byte]($sizes[$i] % 256)
    $w.Write($b); $w.Write($b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
$images | ForEach-Object { $w.Write([byte[]]$_) }
$w.Dispose()
"Wrote $out"
