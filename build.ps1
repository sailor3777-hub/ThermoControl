# Builds bin\ThermoControl.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$lib = Join-Path $root 'lib'
$bin = Join-Path $root 'bin'
$res = Join-Path $root 'res'

if (-not (Test-Path (Join-Path $lib 'LibreHardwareMonitorLib.dll'))) { & (Join-Path $root 'restore.ps1') }
New-Item -ItemType Directory -Force $bin | Out-Null

# ---- application icon (thermometer), generated once
$ico = Join-Path $res 'app.ico'
if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    function New-Art([int]$s) {
        $b = New-Object System.Drawing.Bitmap $s, $s
        $g = [System.Drawing.Graphics]::FromImage($b)
        $g.SmoothingMode = 'AntiAlias'
        $u = $s / 32.0
        $g.ScaleTransform($u, $u)
        $bg = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(30, 60, 110))
        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddArc(0, 0, 10, 10, 180, 90); $path.AddArc(22, 0, 10, 10, 270, 90)
        $path.AddArc(22, 22, 10, 10, 0, 90); $path.AddArc(0, 22, 10, 10, 90, 90); $path.CloseFigure()
        $g.FillPath($bg, $path)
        $white = [System.Drawing.Brushes]::White
        $red = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(235, 50, 40))
        $g.FillEllipse($white, 9.5, 18, 11, 11)       # bulb
        $g.FillRectangle($white, 12.5, 5.5, 5, 16)   # tube
        $g.FillEllipse($white, 12.5, 3, 5, 5)
        $g.FillEllipse($red, 11.5, 20, 7, 7)
        $g.FillRectangle($red, 14, 11, 2, 11)
        $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), 1.4
        foreach ($y in 8, 12, 16) { $g.DrawLine($pen, 20, $y, 24, $y) }
        $g.Dispose()
        return $b
    }
    $sizes = 16, 24, 32, 48, 256
    $images = @()
    foreach ($s in $sizes) {
        $bmp = New-Art $s
        $ms = New-Object System.IO.MemoryStream
        if ($s -ge 256) {
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        } else {
            $bw = New-Object System.IO.BinaryWriter $ms
            $bw.Write([int]40); $bw.Write([int]$s); $bw.Write([int]($s * 2)); $bw.Write([int16]1); $bw.Write([int16]32)
            $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
            for ($y = $s - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $s; $x++) { $bw.Write([int]$bmp.GetPixel($x, $y).ToArgb()) } }
            $maskRow = [int]([math]::Ceiling($s / 32.0) * 4)
            $bw.Write((New-Object byte[] ($maskRow * $s)))
            $bw.Flush()
        }
        $images += , $ms.ToArray()
        $bmp.Dispose()
    }
    $fs = [System.IO.File]::Create($ico)
    $w = New-Object System.IO.BinaryWriter $fs
    $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]
        $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$images[$i].Length); $w.Write([int]$offset)
        $offset += $images[$i].Length
    }
    foreach ($img in $images) { $w.Write($img) }
    $w.Close()
    Write-Host 'icon generated'
}

# ---- compile
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }
& $csc /nologo /target:winexe /platform:x64 /optimize+ /warn:3 `
    "/out:$bin\ThermoControl.exe" "/win32icon:$ico" "/win32manifest:$res\app.manifest" `
    "/r:$lib\LibreHardwareMonitorLib.dll" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    $src
if ($LASTEXITCODE -ne 0) { throw "compilation failed" }

# ---- libraries next to the exe + binding redirects
Copy-Item (Join-Path $lib '*.dll') $bin -Force
$redirects = ''
foreach ($dll in Get-ChildItem $lib -Filter *.dll) {
    try { $n = [System.Reflection.AssemblyName]::GetAssemblyName($dll.FullName) } catch { continue }
    $token = ($n.GetPublicKeyToken() | ForEach-Object { $_.ToString('x2') }) -join ''
    if (-not $token) { continue }
    $redirects += "      <dependentAssembly>`r`n        <assemblyIdentity name=`"$($n.Name)`" publicKeyToken=`"$token`" culture=`"neutral`" />`r`n        <bindingRedirect oldVersion=`"0.0.0.0-$($n.Version)`" newVersion=`"$($n.Version)`" />`r`n      </dependentAssembly>`r`n"
}
$config = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <startup>
    <supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.7.2" />
  </startup>
  <runtime>
    <assemblyBinding xmlns="urn:schemas-microsoft-com:asm.v1">
$redirects    </assemblyBinding>
  </runtime>
</configuration>
"@
Set-Content -Path (Join-Path $bin 'ThermoControl.exe.config') -Value $config -Encoding utf8
Write-Host "built $bin\ThermoControl.exe"
