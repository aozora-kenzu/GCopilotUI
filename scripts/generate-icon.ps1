<#
.SYNOPSIS
    Generates custom GCopilotUI application icons (appicon.png and multi-size icon.ico)
    in GitHub Dark visual style without external image dependencies.
#>
param(
    [string]$OutputDir = (Join-Path $PSScriptRoot '..\src\GCopilotUI.App\Assets')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]([Math]::Min($Radius * 2.0, [Math]::Min($Width, $Height)))
    if ($d -le 0.5) {
        $path.AddRectangle((New-Object System.Drawing.RectangleF($X, $Y, $Width, $Height)))
        return $path
    }
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc([float]($X + $Width - $d), $Y, $d, $d, 270, 90)
    $path.AddArc([float]($X + $Width - $d), [float]($Y + $Height - $d), $d, $d, 0, 90)
    $path.AddArc($X, [float]($Y + $Height - $d), $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-GCopilotBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [float]$Size
    $pad = [float]([Math]::Max(1.0, $s * 0.045))
    $rectSize = [float]($s - ($pad * 2.0))
    $radius = [float]($s * 0.22)

    # GitHub Dark rounded tile (#161b22 -> #0d1117)
    $pt1 = New-Object System.Drawing.PointF($pad, $pad)
    $pt2 = New-Object System.Drawing.PointF([float]($pad + $rectSize), [float]($pad + $rectSize))
    $cTop = [System.Drawing.Color]::FromArgb(255, 22, 27, 34)
    $cBot = [System.Drawing.Color]::FromArgb(255, 13, 17, 23)

    $bgPath = New-RoundedRectPath -X $pad -Y $pad -Width $rectSize -Height $rectSize -Radius $radius
    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($pt1, $pt2, $cTop, $cBot)
    $g.FillPath($bgBrush, $bgPath)

    # Subtle ambient radial glow top-left (#58a6ff) and bottom-right (#bc8cff)
    $g.SetClip($bgPath)
    $glow1 = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glow1.AddEllipse($pad, $pad, [float]($rectSize * 0.90), [float]($rectSize * 0.90))
    $glowBrush1 = New-Object System.Drawing.Drawing2D.PathGradientBrush($glow1)
    $glowBrush1.CenterColor = [System.Drawing.Color]::FromArgb(52, 88, 166, 255)
    $glowBrush1.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 88, 166, 255))
    $g.FillPath($glowBrush1, $glow1)

    $glow2 = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glow2.AddEllipse([float]($pad + $rectSize * 0.22), [float]($pad + $rectSize * 0.22), [float]($rectSize * 0.85), [float]($rectSize * 0.85))
    $glowBrush2 = New-Object System.Drawing.Drawing2D.PathGradientBrush($glow2)
    $glowBrush2.CenterColor = [System.Drawing.Color]::FromArgb(40, 188, 140, 255)
    $glowBrush2.SurroundColors = @([System.Drawing.Color]::FromArgb(0, 188, 140, 255))
    $g.FillPath($glowBrush2, $glow2)
    $g.ResetClip()

    # Outer border (#30363d)
    $borderWidth = [float]([Math]::Max(1.0, $s * 0.032))
    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 48, 54, 61), $borderWidth)
    $g.DrawPath($borderPen, $bgPath)

    # AI Copilot visor/chat frame (GitHub Blue #58a6ff)
    $stroke = [float]([Math]::Max(1.3, $s * 0.056))
    $bluePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 88, 166, 255), $stroke)
    $bluePen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $bluePen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $bluePen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $blueFill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(42, 47, 129, 247))
    $fgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 230, 237, 243))
    $greenBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 63, 185, 80))
    $purpleBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 188, 140, 255))

    $boxW = [float]($s * 0.62)
    $boxH = [float]($s * 0.44)
    $boxX = [float](($s - $boxW) / 2.0)
    $boxY = [float]($s * 0.29)
    $boxR = [float]($s * 0.13)

    $visorPath = New-RoundedRectPath -X $boxX -Y $boxY -Width $boxW -Height $boxH -Radius $boxR
    $g.FillPath($blueFill, $visorPath)
    $g.DrawPath($bluePen, $visorPath)

    # Top antenna/bridge arc symbolizing AI copilot headset
    $bridgeW = [float]($s * 0.30)
    $bridgeX = [float](($s - $bridgeW) / 2.0)
    $bridgeY = [float]($boxY - ($s * 0.085))
    $g.DrawLine($bluePen, $bridgeX, $bridgeY, [float]($bridgeX + $bridgeW), $bridgeY)

    # Dual lens visor pills (left chevron prompt '>' and right AI eye bar)
    $innerY = [float]($boxY + ($boxH * 0.50))
    $chevPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 230, 237, 243), [float]([Math]::Max(1.2, $stroke * 0.92)))
    $chevPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $chevPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $chevPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

    $cX1 = [float]($boxX + ($boxW * 0.24))
    $cX2 = [float]($boxX + ($boxW * 0.38))
    $cHalfH = [float]($boxH * 0.21)
    $g.DrawLine($chevPen, $cX1, [float]($innerY - $cHalfH), $cX2, $innerY)
    $g.DrawLine($chevPen, $cX2, $innerY, $cX1, [float]($innerY + $cHalfH))

    # Right visor pill (#58a6ff / #e6edf3)
    $pillW = [float]([Math]::Max(1.6, $s * 0.075))
    $pillH = [float]($boxH * 0.42)
    $pillX = [float]($boxX + ($boxW * 0.63))
    $pillY = [float]($innerY - ($pillH / 2.0))
    $pillPath = New-RoundedRectPath -X $pillX -Y $pillY -Width $pillW -Height $pillH -Radius ([float]($pillW / 2.0))
    $g.FillPath($fgBrush, $pillPath)

    # 4-point AI sparkle badge on bottom-right (#bc8cff)
    if ($Size -ge 20) {
        $spCx = [float]($boxX + $boxW - ($s * 0.02))
        $spCy = [float]($boxY + $boxH + ($s * 0.04))
        $spR = [float]($s * 0.135)
        $spIn = [float]($spR * 0.32)
        $spPts = @(
            (New-Object System.Drawing.PointF($spCx, [float]($spCy - $spR))),
            (New-Object System.Drawing.PointF([float]($spCx + $spIn), [float]($spCy - $spIn))),
            (New-Object System.Drawing.PointF([float]($spCx + $spR), $spCy)),
            (New-Object System.Drawing.PointF([float]($spCx + $spIn), [float]($spCy + $spIn))),
            (New-Object System.Drawing.PointF($spCx, [float]($spCy + $spR))),
            (New-Object System.Drawing.PointF([float]($spCx - $spIn), [float]($spCy + $spIn))),
            (New-Object System.Drawing.PointF([float]($spCx - $spR), $spCy)),
            (New-Object System.Drawing.PointF([float]($spCx - $spIn), [float]($spCy - $spIn)))
        )
        $g.FillPolygon($purpleBrush, $spPts)
    }

    # Subtle status green dot bottom-left (#3fb950)
    $dotR = [float]([Math]::Max(1.4, $s * 0.052))
    $dotX = [float]($boxX + ($s * 0.05))
    $dotY = [float]($boxY + $boxH + ($s * 0.06))
    $g.FillEllipse($greenBrush, [float]($dotX - $dotR), [float]($dotY - $dotR), [float]($dotR * 2.0), [float]($dotR * 2.0))

    $pillPath.Dispose()
    $chevPen.Dispose()
    $visorPath.Dispose()
    $purpleBrush.Dispose()
    $greenBrush.Dispose()
    $fgBrush.Dispose()
    $blueFill.Dispose()
    $bluePen.Dispose()
    $borderPen.Dispose()
    $glowBrush2.Dispose()
    $glow2.Dispose()
    $glowBrush1.Dispose()
    $glow1.Dispose()
    $bgBrush.Dispose()
    $bgPath.Dispose()
    $g.Dispose()

    return $bmp
}

function Write-MultiSizeIco {
    param(
        [string]$IcoPath,
        [int[]]$Sizes
    )

    $pngBuffers = New-Object System.Collections.ArrayList
    foreach ($sz in $Sizes) {
        $bmp = New-GCopilotBitmap -Size $sz
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        [void]$pngBuffers.Add(@($sz, $ms.ToArray()))
        $ms.Dispose()
        $bmp.Dispose()
    }

    $fs = [System.IO.File]::Open($IcoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    $bw = New-Object System.IO.BinaryWriter($fs)

    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$pngBuffers.Count)

    $offset = 6 + (16 * $pngBuffers.Count)
    foreach ($entry in $pngBuffers) {
        $sz = [int]$entry[0]
        $bytes = [byte[]]$entry[1]
        $dim = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
        $bw.Write($dim)
        $bw.Write($dim)
        $bw.Write([byte]0)
        $bw.Write([byte]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]32)
        $bw.Write([UInt32]$bytes.Length)
        $bw.Write([UInt32]$offset)
        $offset += $bytes.Length
    }

    foreach ($entry in $pngBuffers) {
        $bytes = [byte[]]$entry[1]
        $bw.Write($bytes)
    }

    $bw.Flush()
    $bw.Dispose()
    $fs.Dispose()
}

if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
}

$resolvedOut = (Resolve-Path $OutputDir).Path
$pngPath = Join-Path $resolvedOut 'appicon.png'
$icoPath = Join-Path $resolvedOut 'icon.ico'

$mainBmp = New-GCopilotBitmap -Size 256
$mainBmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$mainBmp.Dispose()

Write-MultiSizeIco -IcoPath $icoPath -Sizes @(16, 24, 32, 48, 64, 128, 256)

Write-Host "Generated PNG: $pngPath"
Write-Host "Generated ICO: $icoPath"
