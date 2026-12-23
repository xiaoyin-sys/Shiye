[CmdletBinding()]
param(
    [string]$Archive = (Join-Path $PSScriptRoot '..\artifacts\Shiye-win-x64.zip'),
    [string]$Output = (Join-Path $PSScriptRoot '..\dist\Shiye-Setup.exe')
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = Join-Path $PSScriptRoot 'Setup.cs'
$manifest = Join-Path $PSScriptRoot 'Setup.manifest'
$icon = Join-Path $PSScriptRoot '..\src\Shiye\Assets\Shiye.ico'
$Archive = (Resolve-Path -LiteralPath $Archive).ProviderPath
$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ([IO.Path]::GetExtension($Output) -ne '.exe') { throw 'Output must be an .exe file.' }

$tempDir = Join-Path ([IO.Path]::GetTempPath()) ('ShiyeBuild-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $tempDir
$uninstall = Join-Path $tempDir 'Uninstall.exe'
$installer = Join-Path $tempDir 'Shiye-Setup.exe'
$digest = Join-Path $tempDir 'payload.sha256'
try {
    $flags = @(
        '/nologo', '/codepage:65001', '/target:winexe', '/platform:x64', '/optimize+',
        '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll',
        '/reference:System.IO.Compression.dll', '/reference:Microsoft.CSharp.dll',
        "/win32icon:$icon", "/win32manifest:$manifest"
    )
    & $compiler @flags "/out:$uninstall" $source
    if ($LASTEXITCODE -ne 0) { throw 'Failed to compile uninstaller.' }

    (Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash | Set-Content -Encoding Ascii -LiteralPath $digest
    & $compiler @flags "/out:$installer" "/resource:$Archive,payload.zip" "/resource:$digest,payload.sha256" "/resource:$uninstall,remove.exe" $source
    if ($LASTEXITCODE -ne 0) { throw 'Failed to compile installer.' }

    $test = Start-Process -FilePath $installer -ArgumentList '--verify' -WindowStyle Hidden -PassThru -Wait
    if ($test.ExitCode -ne 0) { throw 'Installer verification failed. Check ZIP paths and required files.' }
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Output))
    Copy-Item -LiteralPath $installer -Destination $Output -Force
    Write-Output "Verified $Output"
}
finally {
    foreach ($file in @($digest, $uninstall, $installer)) {
        if (Test-Path -LiteralPath $file -PathType Leaf) { Remove-Item -LiteralPath $file }
    }
    [IO.Directory]::Delete($tempDir)
}
