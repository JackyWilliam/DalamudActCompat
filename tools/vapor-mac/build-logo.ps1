# Generates Assets/vapor-logo.png (256x256 crisp nearest-neighbor pixel art from 32x32 grid)
# Design: Mac OS 9 Platinum x Vaporwave re-imagining of DACT's stacked panels + 3-bar chart + sparkle stars
Add-Type -AssemblyName System.Drawing

$W = 32; $H = 32
$canvas = New-Object 'System.Drawing.Color[,]' $W, $H
for ($y = 0; $y -lt $H; $y++) {
    for ($x = 0; $x -lt $W; $x++) {
        $canvas[$x, $y] = [System.Drawing.Color]::Transparent
    }
}

$C_Outline  = [System.Drawing.Color]::FromArgb(255, 0x2B, 0x1D, 0x42) # #2B1D42 crisp dark plum outline
$C_White    = [System.Drawing.Color]::FromArgb(255, 0xFF, 0xFF, 0xFF) # #FFFFFF pure highlight
$C_Pearl    = [System.Drawing.Color]::FromArgb(255, 0xF7, 0xF3, 0xFC) # #F7F3FC pearl surface
$C_Lav      = [System.Drawing.Color]::FromArgb(255, 0xE6, 0xDE, 0xF0) # #E6DEF0 platinum lavender
$C_LavMid   = [System.Drawing.Color]::FromArgb(255, 0xC6, 0xB3, 0xE4) # #C6B3E4 mid lavender
$C_LavDark  = [System.Drawing.Color]::FromArgb(255, 0x98, 0x7E, 0xC2) # #987EC2 bevel shadow
$C_PinkHot  = [System.Drawing.Color]::FromArgb(255, 0xFF, 0x5E, 0xC4) # #FF5EC4 vaporwave magenta
$C_PinkSoft = [System.Drawing.Color]::FromArgb(255, 0xFF, 0x9E, 0xDC) # #FF9EDC sakura pink
$C_Cyan     = [System.Drawing.Color]::FromArgb(255, 0x36, 0xD6, 0xE7) # #36D6E7 mint cyan
$C_CyanGlow = [System.Drawing.Color]::FromArgb(255, 0x8F, 0xF2, 0xFF) # #8FF2FF sky cyan
$C_Gold     = [System.Drawing.Color]::FromArgb(255, 0xFF, 0xE0, 0x66) # #FFE066 starlight cream gold
$C_Shadow   = [System.Drawing.Color]::FromArgb(92,  0x2B, 0x1D, 0x42) # dither shadow

function Set-Px([int]$x, [int]$y, [System.Drawing.Color]$c) {
    if ($x -ge 0 -and $x -lt $W -and $y -ge 0 -and $y -lt $H) { $canvas[$x, $y] = $c }
}
function Fill-Rect([int]$x0, [int]$y0, [int]$x1, [int]$y1, [System.Drawing.Color]$c) {
    for ($y = $y0; $y -le $y1; $y++) { for ($x = $x0; $x -le $x1; $x++) { Set-Px $x $y $c } }
}
function Stroke-Rect([int]$x0, [int]$y0, [int]$x1, [int]$y1, [System.Drawing.Color]$c) {
    for ($x = $x0; $x -le $x1; $x++) { Set-Px $x $y0 $c; Set-Px $x $y1 $c }
    for ($y = $y0; $y -le $y1; $y++) { Set-Px $x0 $y $c; Set-Px $x1 $y $c }
}

# 0. Soft checkerboard drop shadow behind windows (bottom-right)
for ($y = 12; $y -le 30; $y++) {
    for ($x = 10; $x -le 30; $x++) {
        if ((($x + $y) % 2) -eq 0) { Set-Px $x $y $C_Shadow }
    }
}

# 1. Back-left Mac OS 9 Window (x: 2..20, y: 4..21) - Sky Cyan & Lavender
Fill-Rect 2 4 20 21 $C_Lav
for ($y = 5; $y -le 20; $y++) {
    for ($x = 3; $x -le 19; $x++) {
        $t = ($x - 3) / 16.0
        if ($y -le 7) {
            Set-Px $x $y ($(if ($t -lt 0.45) { $C_Cyan } else { $C_CyanGlow }))
        } else {
            $dither = (($x + $y) % 2) -eq 0
            Set-Px $x $y ($(if ($dither) { $C_Lav } else { $C_LavMid }))
        }
    }
}
for ($x = 3; $x -le 19; $x++) { Set-Px $x 5 $C_White; Set-Px $x 8 $C_Outline }
for ($y = 5; $y -le 20; $y++) { Set-Px 3 $y $C_White; Set-Px 19 $y $C_LavDark }
for ($x = 3; $x -le 19; $x++) { Set-Px $x 20 $C_LavDark }
# Back window close box
Set-Px 4 6 $C_White; Set-Px 5 6 $C_White
Stroke-Rect 2 4 20 21 $C_Outline

# 2. Front Mac OS 9 Vaporwave Window (x: 7..28, y: 9..28)
Fill-Rect 7 9 28 28 $C_Pearl

# Title bar (y: 10..13) gradient Pink -> Cyan with classic white pinstripe
for ($y = 10; $y -le 13; $y++) {
    for ($x = 8; $x -le 27; $x++) {
        $t = ($x - 8) / 19.0
        $c = if ($t -lt 0.34) { $C_PinkHot }
             elseif ($t -lt 0.56) { if ((($x + $y) % 2) -eq 0) { $C_PinkSoft } else { $C_CyanGlow } }
             elseif ($t -lt 0.78) { $C_CyanGlow }
             else { $C_Cyan }
        if ($y -eq 11 -and $x -ge 13 -and $x -le 25) { $c = $C_White }
        Set-Px $x $y $c
    }
}
# Mini 3D Close Box on front title bar
Fill-Rect 9 10 11 12 $C_Pearl
Set-Px 9 10 $C_White; Set-Px 11 12 $C_LavDark; Set-Px 10 11 $C_Outline
# Title bar bottom divider
for ($x = 8; $x -le 27; $x++) { Set-Px $x 14 $C_Outline }

# Front window interior (x: 9..26, y: 15..26) - dreamy pink-to-cyan checkerboard gradient
for ($y = 15; $y -le 26; $y++) {
    for ($x = 9; $x -le 26; $x++) {
        $u = ($x - 9) / 17.0
        $v = ($y - 15) / 11.0
        $mix = $u * 0.65 + $v * 0.35
        $chk = (($x + $y) % 2) -eq 0
        $c = if ($mix -lt 0.25) { $C_PinkHot }
             elseif ($mix -lt 0.45) { if ($chk) { $C_PinkHot } else { $C_PinkSoft } }
             elseif ($mix -lt 0.60) { if ($chk) { $C_PinkSoft } else { $C_CyanGlow } }
             elseif ($mix -lt 0.80) { if ($chk) { $C_CyanGlow } else { $C_Cyan } }
             else { $C_Cyan }
        Set-Px $x $y $c
    }
}

# Inner Platinum 3D bevel around front window
for ($y = 15; $y -le 27; $y++) { Set-Px 8 $y $C_White; Set-Px 27 $y $C_LavDark }
for ($x = 8; $x -le 27; $x++) { Set-Px $x 27 $C_LavDark }
Stroke-Rect 7 9 28 28 $C_Outline

# 3. Three iconic ascending DACT DPS bars inside front window with breathing room
# Bar 1 (short): x 11..13, y 22..25
Fill-Rect 10 21 14 26 $C_Outline
Fill-Rect 11 22 13 25 $C_White
for ($y = 22; $y -le 25; $y++) { Set-Px 13 $y $C_Lav }

# Bar 2 (medium): x 16..18, y 19..25
Fill-Rect 15 18 19 26 $C_Outline
Fill-Rect 16 19 18 25 $C_White
for ($y = 19; $y -le 25; $y++) { Set-Px 18 $y $C_Lav }

# Bar 3 (tall): x 21..23, y 17..25
Fill-Rect 20 16 24 26 $C_Outline
Fill-Rect 21 17 23 25 $C_White
for ($y = 17; $y -le 25; $y++) { Set-Px 23 $y $C_Lav }

# 4. Crisp 4-point Vaporwave Pixel Sparkle Star at top-right (center 26, 5)
$star = @(
    "....O...."
    "...OWO..."
    "..OWYWO.."
    ".OWYYYWO."
    "OWYYWYYWO"
    ".OWYYYWO."
    "..OWYWO.."
    "...OWO..."
    "....O...."
)
for ($sy = 0; $sy -lt 9; $sy++) {
    for ($sx = 0; $sx -lt 9; $sx++) {
        $ch = $star[$sy][$sx]
        $px = 22 + $sx; $py = 1 + $sy
        if ($ch -eq 'O') { Set-Px $px $py $C_Outline }
        elseif ($ch -eq 'W') { Set-Px $px $py $C_White }
        elseif ($ch -eq 'Y') { Set-Px $px $py $C_Gold }
    }
}

# 5. Crisp secondary sakura-pink sparkle at bottom-left (center 3, 26)
$mini = @(
    "..O.."
    ".OPO."
    "OPWPO"
    ".OPO."
    "..O.."
)
for ($sy = 0; $sy -lt 5; $sy++) {
    for ($sx = 0; $sx -lt 5; $sx++) {
        $ch = $mini[$sy][$sx]
        $px = 1 + $sx; $py = 24 + $sy
        if ($ch -eq 'O') { Set-Px $px $py $C_Outline }
        elseif ($ch -eq 'W') { Set-Px $px $py $C_White }
        elseif ($ch -eq 'P') { Set-Px $px $py $C_PinkHot }
    }
}

# Render 32x32 -> 256x256 nearest-neighbor PNG
$scale = 8
$bmp = New-Object System.Drawing.Bitmap(($W * $scale), ($H * $scale), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::Transparent)
for ($y = 0; $y -lt $H; $y++) {
    for ($x = 0; $x -lt $W; $x++) {
        $col = $canvas[$x, $y]
        if ($col.A -gt 0) {
            $brush = New-Object System.Drawing.SolidBrush($col)
            $g.FillRectangle($brush, $x * $scale, $y * $scale, $scale, $scale)
            $brush.Dispose()
        }
    }
}

$outPath = Join-Path $PSScriptRoot "..\..\src\DalamudActCompat\Assets\vapor-logo.png"
$bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bmp.Dispose()
Write-Output "Saved $outPath ($($W * $scale)x$($H * $scale))"
