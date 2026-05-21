param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$FfmpegPath,
    [string]$FfprobePath,
    [string]$YtDlpPath,
    [switch]$BundleTools,
    [switch]$IncludeSymbols
)

$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$msbuild = "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe"
$projectFile = Join-Path $projectRoot "AudioCompressor.csproj"
$outputRoot = Join-Path $projectRoot "dist\AudioCompressor"

if (-not (Test-Path $msbuild)) {
    throw "MSBuild was not found at $msbuild"
}

if (Test-Path $outputRoot) {
    Remove-Item -LiteralPath $outputRoot -Recurse -Force
}

& $msbuild $projectFile /t:Rebuild /p:Configuration=$Configuration /p:Platform=x86 /nologo /verbosity:minimal
if ($LASTEXITCODE -ne 0) {
    throw "Build failed."
}

$buildOutput = Join-Path $projectRoot "bin\$Configuration"
New-Item -ItemType Directory -Path $outputRoot | Out-Null

function Copy-FileIfPresent {
    param(
        [string]$SourcePath,
        [string]$DestinationPath
    )

    if (Test-Path $SourcePath) {
        Copy-Item -LiteralPath $SourcePath -Destination $DestinationPath -Force
    }
}

Copy-FileIfPresent -SourcePath (Join-Path $buildOutput "AudioCompressor.exe") -DestinationPath (Join-Path $outputRoot "AudioCompressor.exe")
Copy-FileIfPresent -SourcePath (Join-Path $buildOutput "AudioCompressor.exe.config") -DestinationPath (Join-Path $outputRoot "AudioCompressor.exe.config")
Copy-FileIfPresent -SourcePath (Join-Path $projectRoot "README.md") -DestinationPath (Join-Path $outputRoot "README.md")

if ($IncludeSymbols) {
    Copy-FileIfPresent -SourcePath (Join-Path $buildOutput "AudioCompressor.pdb") -DestinationPath (Join-Path $outputRoot "AudioCompressor.pdb")
}

function Resolve-ToolPath {
    param(
        [string]$ExplicitPath,
        [string]$ToolName
    )

    if ($ExplicitPath -and (Test-Path $ExplicitPath)) {
        return (Resolve-Path $ExplicitPath).Path
    }

    $command = Get-Command $ToolName -ErrorAction SilentlyContinue
    if ($command) {
        $resolved = $command.Source
        if ($resolved -like "*\scoop\shims\*") {
            $packageName = if ($ToolName -eq "ffprobe.exe" -or $ToolName -eq "ffplay.exe") { "ffmpeg" } else { $ToolName -replace '.exe$','' }
            $candidate = Join-Path $HOME "scoop\apps\$packageName\current\bin\$ToolName"
            if (Test-Path $candidate) {
                return $candidate
            }
        }

        if (Test-Path $resolved) {
            return (Resolve-Path $resolved).Path
        }
    }

    return $null
}

if ($BundleTools) {
    $resolvedFfmpeg = Resolve-ToolPath -ExplicitPath $FfmpegPath -ToolName "ffmpeg.exe"
    $resolvedFfprobe = Resolve-ToolPath -ExplicitPath $FfprobePath -ToolName "ffprobe.exe"
    $resolvedFfplay = Resolve-ToolPath -ToolName "ffplay.exe"
    $resolvedYtDlp = Resolve-ToolPath -ExplicitPath $YtDlpPath -ToolName "yt-dlp.exe"

    if (-not $resolvedFfmpeg) {
        throw "BundleTools was requested, but ffmpeg.exe was not found."
    }

    Copy-Item -LiteralPath $resolvedFfmpeg -Destination (Join-Path $outputRoot "ffmpeg.exe") -Force

    if ($resolvedFfprobe) {
        Copy-Item -LiteralPath $resolvedFfprobe -Destination (Join-Path $outputRoot "ffprobe.exe") -Force
    }

    if ($resolvedFfplay) {
        Copy-Item -LiteralPath $resolvedFfplay -Destination (Join-Path $outputRoot "ffplay.exe") -Force
    }

    if ($resolvedYtDlp) {
        Copy-Item -LiteralPath $resolvedYtDlp -Destination (Join-Path $outputRoot "yt-dlp.exe") -Force
    }
}

Write-Host ""
Write-Host "Build output:" -ForegroundColor Cyan
Write-Host "  $outputRoot"
Write-Host ""
Write-Host "Main executable:" -ForegroundColor Cyan
Write-Host "  $(Join-Path $outputRoot 'AudioCompressor.exe')"

if ($IncludeSymbols -and (Test-Path (Join-Path $outputRoot "AudioCompressor.pdb"))) {
    Write-Host ""
    Write-Host "Debug symbols:" -ForegroundColor Cyan
    Write-Host "  AudioCompressor.pdb"
}

if ($BundleTools) {
    Write-Host ""
    Write-Host "Bundled tools:" -ForegroundColor Cyan
    Write-Host "  ffmpeg.exe"
    if (Test-Path (Join-Path $outputRoot "ffprobe.exe")) {
        Write-Host "  ffprobe.exe"
    }
    if (Test-Path (Join-Path $outputRoot "ffplay.exe")) {
        Write-Host "  ffplay.exe"
    }
    if (Test-Path (Join-Path $outputRoot "yt-dlp.exe")) {
        Write-Host "  yt-dlp.exe"
    } else {
        Write-Host "  yt-dlp.exe (not bundled; YouTube import will require it separately)" -ForegroundColor Yellow
    }
}
