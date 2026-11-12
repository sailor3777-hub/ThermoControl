# Downloads LibreHardwareMonitorLib and its dependencies from nuget.org into .\pkg
# and copies the .NET Framework 4.7.2-compatible DLLs into .\lib
param(
    [string]$Id = 'LibreHardwareMonitorLib',
    [string]$Version = '0.9.6'
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$pkg = Join-Path $root 'pkg'
$lib = Join-Path $root 'lib'
New-Item -ItemType Directory -Force $pkg, $lib | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem

$tfms = 'net472','net471','net47','net462','net461','net46','net45','netstandard2.0','netstandard1.3','netstandard1.1'
$done = @{}

function Get-Package([string]$id, [string]$version) {
    $key = $id.ToLower()
    if ($done.ContainsKey($key)) { return }
    $done[$key] = $version
    $dir = Join-Path $pkg "$key.$version"
    if (-not (Test-Path $dir)) {
        $zip = "$dir.zip"
        $url = "https://api.nuget.org/v3-flatcontainer/$key/$version/$key.$version.nupkg"
        Write-Host "download $id $version"
        Invoke-WebRequest $url -OutFile $zip
        [System.IO.Compression.ZipFile]::ExtractToDirectory($zip, $dir)
        Remove-Item $zip
    }
    # pick DLLs
    $picked = $false
    foreach ($base in @((Join-Path $dir 'runtimes\win-x64\lib'), (Join-Path $dir 'lib'))) {
        if ($picked) { break }
        foreach ($t in $tfms) {
            $p = Join-Path $base $t
            if (Test-Path $p) {
                $dlls = Get-ChildItem $p -Filter *.dll
                foreach ($d in $dlls) { Copy-Item $d.FullName $lib -Force }
                Write-Host "  $id -> $t ($($dlls.Count) dll)"
                $picked = $true
                break
            }
        }
    }
    # native runtime files, if any
    $native = Join-Path $dir 'runtimes\win-x64\native'
    if (Test-Path $native) { Copy-Item (Join-Path $native '*') $lib -Force }

    # dependencies
    $nuspec = Get-ChildItem $dir -Filter *.nuspec | Select-Object -First 1
    [xml]$x = Get-Content $nuspec.FullName
    $deps = $x.package.metadata.dependencies
    if (-not $deps) { return }
    $group = $null
    if ($deps.group) {
        $map = @{ '.NETFramework4.7.2'='net472'; '.NETFramework4.7.1'='net471'; '.NETFramework4.7'='net47';
                  '.NETFramework4.6.2'='net462'; '.NETFramework4.6.1'='net461'; '.NETFramework4.6'='net46';
                  '.NETFramework4.5'='net45'; '.NETStandard2.0'='netstandard2.0'; '.NETStandard1.3'='netstandard1.3';
                  '.NETStandard1.1'='netstandard1.1' }
        foreach ($t in $tfms) {
            $group = $deps.group | Where-Object { $map[$_.targetFramework] -eq $t -or $_.targetFramework -eq $t } | Select-Object -First 1
            if ($group) { break }
        }
        $list = if ($group) { $group.dependency } else { @() }
    } else {
        $list = $deps.dependency
    }
    foreach ($d in $list) {
        if (-not $d) { continue }
        $v = $d.version -replace '[\[\]\(\)]', '' -split ',' | Select-Object -First 1
        Get-Package $d.id $v
    }
}

Get-Package $Id $Version
Write-Host ''
Get-ChildItem $lib -Filter *.dll | ForEach-Object {
    $n = [System.Reflection.AssemblyName]::GetAssemblyName($_.FullName)
    '{0,-50} {1}' -f $n.Name, $n.Version
}
