# Builds every download into dist\. Usage: tools\publish.ps1 [-Version 1.0.0] [-Dotnet path] [-Makensis path]
# The setup program needs NSIS 3 (https://nsis.sourceforge.io).
param([string]$Version = '1.0.0', [string]$Dotnet = 'dotnet', [string]$Makensis = 'makensis')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$variants = [ordered]@{
    # Unpacked files for the setup program: the quickest to start and the lightest on memory.
    'setup' = @('-p:SelfContained=true')
    # One file with everything included; nothing to install.
    'standalone' = @('-p:SelfContained=true', '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true')
    # One small file; needs the .NET 10 Desktop Runtime.
    'needs-dotnet10' = @('-p:SelfContained=false', '-p:PublishSingleFile=true')
}
$jobs = foreach ($name in $variants.Keys) {
    Start-Job -Name $name -ArgumentList $Dotnet, $root, $name, $Version, $variants[$name], $Makensis -ScriptBlock {
        param($dotnet, $root, $name, $version, $extra, $makensis)
        # Each variant has its own work folder, so the builds cannot disturb each other.
        $work = Join-Path $root "artifacts\$name"
        $out = "$work\out"
        if (Test-Path $out) { Remove-Item $out -Recurse -Force }
        $log = & $dotnet publish (Join-Path $root 'src\Dropzone\Dropzone.csproj') -c Release -r win-x64 "-p:Version=$version" -p:PublishReadyToRun=true $extra --artifacts-path $work -o $out -v quiet --nologo --disable-build-servers
        if ($LASTEXITCODE) { throw "publish $name failed`n$($log -join "`n")" }
        if ($name -ne 'setup') { Copy-Item "$out\Dropzone.exe" (Join-Path $root "dist\Dropzone-$version-$name.exe") -Force; return }

        # The uninstaller deletes exactly these files, then the folders that are left empty.
        $relative = { $_.FullName.Substring($out.Length + 1) }
        $lines = @(Get-ChildItem $out -Recurse -File | ForEach-Object { 'Delete "$INSTDIR\{0}"' -f (& $relative) })
        $lines += Get-ChildItem $out -Recurse -Directory | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object { 'RMDir "$INSTDIR\{0}"' -f (& $relative) }
        $lines | Set-Content "$work\files.nsh" -Encoding utf8
        $log = & $makensis /V2 "/DVERSION=$version" "/DSOURCE=$out" "/DFILES=$work\files.nsh" "/DOUTPUT=$root\dist\Dropzone-$version-setup.exe" (Join-Path $root 'tools\setup\setup.nsi')
        if ($LASTEXITCODE) { throw "setup program failed`n$($log -join "`n")" }
        $log
    }
}
$jobs | Receive-Job -Wait -AutoRemoveJob
Get-ChildItem $dist -File -Filter "Dropzone-$Version-*.exe" | ForEach-Object { '{0}  {1:0.0} MB' -f $_.Name, ($_.Length / 1MB) }
