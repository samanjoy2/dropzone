# Builds both downloads into dist\, side by side. Usage: tools\publish.ps1 [-Dotnet path] [-Version 1.0.0]
param([string]$Dotnet = 'dotnet', [string]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$variants = [ordered]@{
    # Everything included; nothing to install.
    'standalone' = @('-p:SelfContained=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true')
    # Small; needs the .NET 10 Desktop Runtime.
    'needs-dotnet10' = @('-p:SelfContained=false')
}
$jobs = foreach ($name in $variants.Keys) {
    Start-Job -Name $name -ArgumentList $Dotnet, $root, $name, $Version, $variants[$name] -ScriptBlock {
        param($dotnet, $root, $name, $version, $extra)
        # Each variant has its own work folder, so the two builds cannot disturb each other.
        $work = Join-Path $root "artifacts\$name"
        $log = & $dotnet publish (Join-Path $root 'src\Dropzone\Dropzone.csproj') -c Release -r win-x64 "-p:Version=$version" -p:PublishSingleFile=true -p:PublishReadyToRun=true $extra --artifacts-path $work -o "$work\out" -v quiet --nologo --disable-build-servers
        if ($LASTEXITCODE) { throw "publish $name failed`n$($log -join "`n")" }
        Copy-Item "$work\out\Dropzone.exe" (Join-Path $root "dist\Dropzone-$version-$name.exe") -Force
    }
}
$jobs | Receive-Job -Wait -AutoRemoveJob
Get-ChildItem $dist -File -Filter "Dropzone-$Version-*.exe" | ForEach-Object { '{0}  {1:0.0} MB' -f $_.Name, ($_.Length / 1MB) }
