# Original ScreenDeck mark, rendered directly at each Windows icon size.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase
$sizes=16,20,24,32,40,48,64,128,256
$ico=[IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot/../src/ScreenDeck.App/ScreenDeck.ico"))
try {
    $ico.Write([uint16]0);$ico.Write([uint16]1);$ico.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    $images=[Collections.Generic.List[byte[]]]::new()
    foreach($size in $sizes){
        $visual=[Windows.Media.DrawingVisual]::new()
        $ctx=$visual.RenderOpen()
        $ctx.PushTransform([Windows.Media.ScaleTransform]::new($size/64,$size/64))
        function Paint-ScreenDeckShape($color,$path){
            $brush=[Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($color))
            $ctx.DrawGeometry($brush,$null,[Windows.Media.Geometry]::Parse($path))
        }
        Paint-ScreenDeckShape '#10213B' 'M15,1 H49 Q63,1 63,15 V49 Q63,63 49,63 H15 Q1,63 1,49 V15 Q1,1 15,1Z'
        Paint-ScreenDeckShape '#88D3FF' 'M12,13 H47 Q51,13 51,17 V22 H45 V19 H14 V39 H32 V45 H29 V49 H32 V54 H17 V49 H23 V45 H12 Q8,45 8,41 V17 Q8,13 12,13Z'
        Paint-ScreenDeckShape '#51E1BA' 'M40,25 H54 Q58,25 58,29 V51 Q58,55 54,55 H40 Q36,55 36,51 V29 Q36,25 40,25Z'
        Paint-ScreenDeckShape '#10213B' 'M41,30 H53 V47 H41Z'
        $ctx.Pop();$ctx.Close()
        $bitmap=[Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $bitmap.Render($visual)
        $encoder=[Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $mem=[IO.MemoryStream]::new();$encoder.Save($mem)
        $images.Add($mem.ToArray());if($size -eq 128){[IO.File]::WriteAllBytes("$PSScriptRoot/../src/ScreenDeck.App/Brand.png",$mem.ToArray())}
        $ico.Write([byte]($size%256));$ico.Write([byte]($size%256));$ico.Write([uint16]0)
        $ico.Write([uint16]1);$ico.Write([uint16]32);$ico.Write([uint32]$mem.Length);$ico.Write([uint32]$offset)
        $offset+=$mem.Length;$mem.Dispose()
    }
    foreach($bytes in $images){$ico.Write($bytes)}
} finally {$ico.Dispose()}

