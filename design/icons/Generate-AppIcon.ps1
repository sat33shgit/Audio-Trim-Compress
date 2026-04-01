param(
    [string]$SvgPath = (Join-Path $PSScriptRoot "icon.svg"),
    [string]$IcoPath = (Join-Path $PSScriptRoot "icon.ico")
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.Drawing

if (-not (Test-Path -LiteralPath $SvgPath)) {
    throw "SVG icon source was not found: $SvgPath"
}

function Get-FloatAttribute {
    param(
        [System.Xml.XmlElement]$Node,
        [string]$Name,
        [double]$Default = 0
    )

    $value = $Node.GetAttribute($Name)
    if ([string]::IsNullOrWhiteSpace($value)) {
        return [double]$Default
    }

    return [double]::Parse($value, [System.Globalization.CultureInfo]::InvariantCulture)
}

function Parse-Color {
    param([string]$Value)

    if ([string]::IsNullOrWhiteSpace($Value)) {
        throw "Rect fill attribute is required."
    }

    if ($Value -notmatch '^#([0-9A-Fa-f]{6})$') {
        throw "Unsupported color value: $Value"
    }

    $hex = $Matches[1]
    return [System.Drawing.Color]::FromArgb(
        255,
        [Convert]::ToInt32($hex.Substring(0, 2), 16),
        [Convert]::ToInt32($hex.Substring(2, 2), 16),
        [Convert]::ToInt32($hex.Substring(4, 2), 16)
    )
}

function New-RoundedRectanglePath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    if ($Radius -le 0) {
        $path.AddRectangle((New-Object System.Drawing.RectangleF($X, $Y, $Width, $Height)))
        return $path
    }

    $diameter = [Math]::Min($Radius * 2, [Math]::Min($Width, $Height))
    $arc = New-Object System.Drawing.RectangleF($X, $Y, $diameter, $diameter)
    $path.AddArc($arc, 180, 90)
    $arc.X = $X + $Width - $diameter
    $path.AddArc($arc, 270, 90)
    $arc.Y = $Y + $Height - $diameter
    $path.AddArc($arc, 0, 90)
    $arc.X = $X
    $path.AddArc($arc, 90, 90)
    $path.CloseFigure()
    return $path
}

[xml]$svg = Get-Content -LiteralPath $SvgPath
$namespaceManager = New-Object System.Xml.XmlNamespaceManager($svg.NameTable)
$namespaceManager.AddNamespace("svg", "http://www.w3.org/2000/svg")
$root = $svg.DocumentElement
if (-not $root) {
    throw "SVG root element was not found."
}

$viewBoxValue = $root.GetAttribute("viewBox")
if ([string]::IsNullOrWhiteSpace($viewBoxValue)) {
    throw "SVG viewBox is required."
}

$viewBoxParts = $viewBoxValue -split '\s+'
if ($viewBoxParts.Count -ne 4) {
    throw "SVG viewBox must have four numeric values."
}

$viewWidth = [double]::Parse($viewBoxParts[2], [System.Globalization.CultureInfo]::InvariantCulture)
$viewHeight = [double]::Parse($viewBoxParts[3], [System.Globalization.CultureInfo]::InvariantCulture)
$rectangles = $root.SelectNodes("//svg:rect", $namespaceManager)
if ($rectangles.Count -eq 0) {
    throw "The SVG does not contain any rect elements to render."
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngEntries = New-Object 'System.Collections.Generic.List[byte[]]'

foreach ($size in $sizes) {
    $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)

    try {
        $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $graphics.Clear([System.Drawing.Color]::Transparent)

        $scaleX = $size / $viewWidth
        $scaleY = $size / $viewHeight
        $radiusScale = [Math]::Min($scaleX, $scaleY)

        foreach ($rectangle in $rectangles) {
            $x = [float](Get-FloatAttribute -Node $rectangle -Name "x")
            $y = [float](Get-FloatAttribute -Node $rectangle -Name "y")
            $width = [float](Get-FloatAttribute -Node $rectangle -Name "width")
            $height = [float](Get-FloatAttribute -Node $rectangle -Name "height")
            $radius = [float](Get-FloatAttribute -Node $rectangle -Name "rx" -Default (Get-FloatAttribute -Node $rectangle -Name "ry"))
            $brush = New-Object System.Drawing.SolidBrush((Parse-Color -Value $rectangle.GetAttribute("fill")))

            try {
                if ($radius -gt 0) {
                    $path = New-RoundedRectanglePath -X ($x * $scaleX) -Y ($y * $scaleY) -Width ($width * $scaleX) -Height ($height * $scaleY) -Radius ($radius * $radiusScale)
                    try {
                        $graphics.FillPath($brush, $path)
                    }
                    finally {
                        $path.Dispose()
                    }
                }
                else {
                    $graphics.FillRectangle($brush, ($x * $scaleX), ($y * $scaleY), ($width * $scaleX), ($height * $scaleY))
                }
            }
            finally {
                $brush.Dispose()
            }
        }

        $memoryStream = New-Object System.IO.MemoryStream
        try {
            $bitmap.Save($memoryStream, [System.Drawing.Imaging.ImageFormat]::Png)
            $pngEntries.Add($memoryStream.ToArray())
        }
        finally {
            $memoryStream.Dispose()
        }
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

$iconDirectory = Split-Path -Parent $IcoPath
if ($iconDirectory -and -not (Test-Path $iconDirectory)) {
    New-Item -ItemType Directory -Path $iconDirectory | Out-Null
}

$fileStream = [System.IO.File]::Open($IcoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
try {
    $writer = New-Object System.IO.BinaryWriter($fileStream)
    try {
        $writer.Write([UInt16]0)
        $writer.Write([UInt16]1)
        $writer.Write([UInt16]$sizes.Count)

        $offset = 6 + (16 * $sizes.Count)
        for ($index = 0; $index -lt $sizes.Count; $index++) {
            $entrySize = $sizes[$index]
            $entryBytes = $pngEntries[$index]
            $dimensionByte = if ($entrySize -ge 256) { [byte]0 } else { [byte]$entrySize }

            $writer.Write($dimensionByte)
            $writer.Write($dimensionByte)
            $writer.Write([byte]0)
            $writer.Write([byte]0)
            $writer.Write([UInt16]1)
            $writer.Write([UInt16]32)
            $writer.Write([UInt32]$entryBytes.Length)
            $writer.Write([UInt32]$offset)
            $offset += $entryBytes.Length
        }

        foreach ($entryBytes in $pngEntries) {
            $writer.Write($entryBytes)
        }
    }
    finally {
        $writer.Dispose()
    }
}
finally {
    $fileStream.Dispose()
}
