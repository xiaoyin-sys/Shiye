[CmdletBinding()]
param([switch]$NoInstaller)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$stage = Join-Path $project ('artifacts\publish-' + [guid]::NewGuid().ToString('N'))
$archive = Join-Path $project 'artifacts\Shiye-win-x64.zip'
$null = [IO.Directory]::CreateDirectory($stage)
$flags = @('-c','Release','-r','win-x64','--self-contained','true','-p:DisableTransitiveFrameworkReferenceDownloads=true','-p:DebugType=None','-p:DebugSymbols=false','-p:SatelliteResourceLanguages=zh-Hans','-o',$stage)
foreach ($name in 'Shiye.Bridge','Shiye') {
    & dotnet publish (Join-Path $project "src\$name\$name.csproj") @flags
    if ($LASTEXITCODE -ne 0) { throw "Could not publish $name." }
}
foreach ($name in 'Shiye.exe','Shiye.Bridge.exe','Shiye.Bridge.dll','Shiye.dll','extension\manifest.json','coreclr.dll','PresentationFramework.dll','System.Windows.Forms.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll') {
    if (!(Test-Path -LiteralPath (Join-Path $stage $name) -PathType Leaf)) { throw "Missing $name" }
}
Copy-Item -LiteralPath (Join-Path $project 'README.md') -Destination $stage
Copy-Item -LiteralPath (Join-Path $project 'src\Shiye\Assets\Shiye.ico') -Destination $stage
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = "$stage.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
Move-Item -LiteralPath $zip -Destination $archive -Force
Write-Output "Published $archive (expanded in $stage)"
if (!$NoInstaller) {
    & (Join-Path $PSScriptRoot 'build-installer.ps1') -Archive $archive
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
}
