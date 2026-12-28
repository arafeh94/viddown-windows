# Builds dist\VidDown, the finished app, with the C# compiler that ships with Windows (.NET Framework 4.8).
# yt-dlp, FFmpeg and QuickJS come from their release pages the first time (engine.json: fixed versions, checked against their published SHA-256).
#   powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
$root = $PSScriptRoot; $src = "$root\src"; $cache = "$root\cache"; $dist = "$root\dist\VidDown"
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $wpf = "$fw\WPF"
if (Test-Path "$root\dist") { Remove-Item "$root\dist" -Recurse -Force }
New-Item -ItemType Directory -Force $cache, "$dist\engine" | Out-Null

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

$csc = @('-nologo', '-codepage:65001', '-target:winexe', '-platform:anycpu', '-optimize+', '-langversion:5', '-warnaserror+', "-out:$dist\VidDown.exe", "-win32manifest:$src\app.manifest", "-win32icon:$src\VidDown.ico",
    "-r:$wpf\PresentationCore.dll", "-r:$wpf\PresentationFramework.dll", "-r:$wpf\WindowsBase.dll", "-r:$fw\System.Xaml.dll", '-r:System.dll', '-r:System.Core.dll', '-r:System.Web.Extensions.dll', '-r:System.Security.dll', '-r:Microsoft.VisualBasic.dll',
    "-resource:$src\Window.xaml,Window.xaml", "-resource:$src\Styles.xaml,Styles.xaml", "-resource:$src\Icon.png,Icon.png") + (Get-ChildItem "$src\*.cs" | ForEach-Object FullName)
& "$fw\csc.exe" @csc; if ($LASTEXITCODE) { throw 'Build failed' }
Copy-Item "$root\LICENSE", "$root\COMPONENTS.txt" $dist
Write-Host ("Built $dist, {0:N0} MB" -f ((Get-ChildItem $dist -Recurse -File | Measure-Object Length -Sum).Sum / 1MB))
