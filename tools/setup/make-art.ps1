# Draws side.bmp, the picture on the first and last page of the setup program.
Add-Type -AssemblyName PresentationCore, WindowsBase
function Color($hex) { [Windows.Media.ColorConverter]::ConvertFromString($hex) }
function Brush($hex) { New-Object Windows.Media.SolidColorBrush (Color $hex) }
$w = 492; $h = 942 # Three times the size on the page, so it stays sharp on dense displays.
$v = New-Object Windows.Media.DrawingVisual
$dc = $v.RenderOpen()
$dc.DrawRectangle((Brush '#070708'), $null, (New-Object Windows.Rect 0, 0, $w, $h))
$glow = New-Object Windows.Media.RadialGradientBrush (Color '#506CB6FF'), (Color '#006CB6FF')
$glow.Center = $glow.GradientOrigin = New-Object Windows.Point 0.5, 0; $glow.RadiusX = 1.1; $glow.RadiusY = 0.55
$dc.DrawRectangle($glow, $null, (New-Object Windows.Rect 0, 0, $w, $h))
$dc.PushTransform((New-Object Windows.Media.TranslateTransform 54, 300))
$dc.PushTransform((New-Object Windows.Media.ScaleTransform 6, 6))
$dc.PushTransform((New-Object Windows.Media.RotateTransform -9, 26, 26))
$dc.DrawRoundedRectangle((Brush '#4ADEA8'), $null, (New-Object Windows.Rect 16, 13, 20, 26), 4, 4); $dc.Pop()
$dc.PushTransform((New-Object Windows.Media.RotateTransform 8, 38, 28))
$dc.DrawRoundedRectangle((Brush '#6CB6FF'), $null, (New-Object Windows.Rect 28, 14, 20, 26), 4, 4); $dc.Pop()
$dc.DrawGeometry((Brush '#F4F1EA'), $null, [Windows.Media.Geometry]::Parse('M10,35 L22,35 C24,35 24,41 27,41 L37,41 C40,41 40,35 42,35 L54,35 L54,46 C54,51 51,54 46,54 L18,54 C13,54 10,51 10,46 Z'))
$dc.Pop(); $dc.Pop(); $dc.Close()
$rtb = New-Object Windows.Media.Imaging.RenderTargetBitmap $w, $h, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
$rtb.Render($v)
$enc = New-Object Windows.Media.Imaging.BmpBitmapEncoder
$enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create((New-Object Windows.Media.Imaging.FormatConvertedBitmap $rtb, ([Windows.Media.PixelFormats]::Bgr24), $null, 0)))
$file = [IO.File]::Create((Join-Path $PSScriptRoot 'side.bmp')); $enc.Save($file); $file.Close()
