# Builds dist\VidDown, the finished app, with the C# compiler that ships with Windows (.NET Framework 4.8).
# yt-dlp, FFmpeg and QuickJS come from their release pages the first time (engine.json: fixed versions, checked against their published SHA-256).
#   powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
$root = $PSScriptRoot; $src = "$root\src"; $cache = "$root\cache"; $bin = "$root\bin"; $dist = "$root\dist\VidDown"
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $wpf = "$fw\WPF"
if (Test-Path "$root\dist") { Remove-Item "$root\dist" -Recurse -Force }
New-Item -ItemType Directory -Force $cache, $bin, "$dist\engine" | Out-Null

foreach ($e in (Get-Content "$root\engine.json" -Raw | ConvertFrom-Json)) {
    $file = Join-Path $cache ([IO.Path]::GetFileName($e.url))
    if (-not (Test-Path $file)) { [Net.ServicePointManager]::SecurityProtocol = 'Tls12'; Invoke-WebRequest $e.url -OutFile $file -UseBasicParsing }
    if ((Get-FileHash $file -Algorithm SHA256).Hash -ne $e.sha256) { throw "$($e.name): the file doesn't match its checksum. Delete $file and build again." }
    if ($e.take) {
        $out = "$cache\out-$($e.sha256.Substring(0, 8))"
        if (-not (Test-Path "$out\done")) { New-Item -ItemType Directory -Force $out | Out-Null; & "$env:WINDIR\System32\tar.exe" -xf $file -C $out $e.take; if ($LASTEXITCODE) { throw "Can't unpack $file" }; New-Item "$out\done" -ItemType File | Out-Null }
        $file = Join-Path $out $e.take
    }
    Copy-Item $file "$dist\engine\$($e.to)"
}

# The icon, with round corners as in the design
Add-Type -AssemblyName System.Drawing
$art = [Drawing.Image]::FromFile("$root\store\icon.png"); $sizes = 16, 20, 24, 32, 48, 64, 256
$pngs = foreach ($s in $sizes) {
    $b = New-Object Drawing.Bitmap $s, $s; $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $small = New-Object Drawing.Bitmap $s, $s; $h = [Drawing.Graphics]::FromImage($small); $h.InterpolationMode = 'HighQualityBicubic'; $h.PixelOffsetMode = 'HighQuality'
    $wrap = New-Object Drawing.Imaging.ImageAttributes; $wrap.SetWrapMode('TileFlipXY'); $h.DrawImage($art, (New-Object Drawing.Rectangle 0, 0, $s, $s), 0, 0, $art.Width, $art.Height, 'Pixel', $wrap)
    $d = [single]($s * 180 / 512); $p = New-Object Drawing.Drawing2D.GraphicsPath; $p.AddArc(0, 0, $d, $d, 180, 90); $p.AddArc($s - $d, 0, $d, $d, 270, 90); $p.AddArc($s - $d, $s - $d, $d, $d, 0, 90); $p.AddArc(0, $s - $d, $d, $d, 90, 90); $p.CloseFigure()
    $g.FillPath((New-Object Drawing.TextureBrush $small), $p); $m = New-Object IO.MemoryStream; $b.Save($m, 'Png'); , $m.ToArray()
}
[IO.File]::WriteAllBytes("$bin\Icon.png", $pngs[5])
$w = New-Object IO.BinaryWriter ([IO.File]::Create("$bin\VidDown.ico")); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count); $at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) { $d = $sizes[$i] % 256; $w.Write([byte]$d); $w.Write([byte]$d); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$at); $at += $pngs[$i].Length }
foreach ($p in $pngs) { $w.Write($p) }; $w.Close()

$csc = @('-nologo', '-codepage:65001', '-target:winexe', '-platform:anycpu', '-optimize+', '-langversion:5', '-warnaserror+', "-out:$dist\VidDown.exe", "-win32manifest:$src\app.manifest", "-win32icon:$bin\VidDown.ico",
    "-r:$wpf\PresentationCore.dll", "-r:$wpf\PresentationFramework.dll", "-r:$wpf\WindowsBase.dll", "-r:$fw\System.Xaml.dll", '-r:System.dll', '-r:System.Core.dll', '-r:System.Web.Extensions.dll', '-r:System.Security.dll', '-r:Microsoft.VisualBasic.dll',
    "-resource:$src\Window.xaml,Window.xaml", "-resource:$src\Styles.xaml,Styles.xaml", "-resource:$bin\Icon.png,Icon.png") + (Get-ChildItem "$src\*.cs" | ForEach-Object FullName)
& "$fw\csc.exe" @csc; if ($LASTEXITCODE) { throw 'Build failed' }
Copy-Item "$root\LICENSE", "$root\COMPONENTS.txt" $dist
Write-Host ("Built $dist, {0:N0} MB" -f ((Get-ChildItem $dist -Recurse -File | Measure-Object Length -Sum).Sum / 1MB))
