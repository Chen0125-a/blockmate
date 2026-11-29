# Deterministic, hand-authored pixels. No downloaded/game/AI-generated image is used.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$skin = [Drawing.Bitmap]::new(64, 64, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
function Paint([int]$X, [int]$Y, [int]$Width, [int]$Height, [string]$Hex) {
    $color = [Drawing.ColorTranslator]::FromHtml("#$Hex")
    for ($py = $Y; $py -lt ($Y + $Height); $py++) {
        for ($px = $X; $px -lt ($X + $Width); $px++) { $skin.SetPixel($px, $py, $color) }
    }
}
function BoxFaces([int]$X, [int]$Y, [int]$Width, [int]$Height, [int]$Depth, [string]$Base, [string]$Side, [string]$Top) {
    Paint ($X + $Depth) $Y $Width $Depth $Top
    Paint ($X + $Depth + $Width) $Y $Width $Depth $Side
    Paint $X ($Y + $Depth) $Depth $Height $Side
    Paint ($X + $Depth) ($Y + $Depth) $Width $Height $Base
    Paint ($X + $Depth + $Width) ($Y + $Depth) $Depth $Height $Side
    Paint ($X + 2 * $Depth + $Width) ($Y + $Depth) $Width $Height $Base
}
try {
    # Even unused pixels are opaque; stage 2.1 has no translucent overlay layer.
    Paint 0 0 64 64 '394B57'
    BoxFaces 0 0 8 8 8 'B98560' 'A97553' '4B3225'
    # Hair cap, back and two sideburns; the face is an original simple pixel design.
    Paint 8 8 8 2 '4B3225'
    Paint 0 8 8 3 '4B3225'
    Paint 16 8 8 3 '4B3225'
    Paint 24 8 8 8 '4B3225'
    Paint 0 11 2 3 '4B3225'
    Paint 22 11 2 3 '4B3225'
    Paint 9 1 2 5 '563A2B'
    Paint 13 3 2 4 '563A2B'
    Paint 25 10 2 4 '563A2B'
    Paint 29 9 2 5 '402B23'
    Paint 9 10 2 1 '67462F'
    Paint 13 10 2 1 '67462F'
    Paint 9 11 1 1 'E6DCC6'
    Paint 10 11 1 1 '34555C'
    Paint 13 11 1 1 '34555C'
    Paint 14 11 1 1 'E6DCC6'
    Paint 11 12 2 1 'A36B4C'
    Paint 10 14 4 1 '76513D'
    Paint 11 15 2 1 'A97553'

    # Teal shirt, open neck, a short chest seam and hand-placed fold accents.
    BoxFaces 16 16 8 12 4 '278E95' '227B84' '329BA1'
    Paint 22 20 4 1 'B98560'
    Paint 23 21 2 1 'B98560'
    Paint 23 23 1 5 '247F87'
    Paint 20 29 2 2 '237F86'
    Paint 26 27 2 3 '31979B'
    Paint 34 25 1 5 '247F87'
    Paint 38 23 1 6 '2D9499'

    # Both arms are classic 4px wide. Sleeve is four rows; forearm remains one block.
    foreach ($origin in @(@(40,16), @(32,48))) {
        $ox = [int]$origin[0]; $oy = [int]$origin[1]
        BoxFaces $ox $oy 4 12 4 'B98560' 'A97553' '329BA1'
        Paint $ox ($oy + 4) 16 4 '278E95'
        Paint $ox ($oy + 7) 16 1 '227B84'
        Paint ($ox + 5) ($oy + 11) 1 2 'C28E68'
        Paint ($ox + 13) ($oy + 13) 1 2 'AE7855'
    }

    # Indigo trousers and dark shoes; no painted knee joint or mesh subdivision.
    foreach ($origin in @(@(0,16), @(16,48))) {
        $ox = [int]$origin[0]; $oy = [int]$origin[1]
        BoxFaces $ox $oy 4 12 4 '48588D' '3D4C7B' '526399'
        Paint ($ox + 4) ($oy + 5) 1 6 '526399'
        Paint ($ox + 6) ($oy + 7) 1 5 '435381'
        Paint ($ox + 13) ($oy + 5) 1 7 '435381'
        Paint $ox ($oy + 14) 16 2 '3C4149'
        Paint ($ox + 4) ($oy + 14) 4 1 '4B5056'
        Paint ($ox + 8) $oy 4 4 '33383F'
    }
    $skin.Save((Join-Path $PSScriptRoot 'skin.png'), [Drawing.Imaging.ImageFormat]::Png)
}
finally { $skin.Dispose() }
