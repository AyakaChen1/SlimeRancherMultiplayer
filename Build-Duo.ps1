param(
    [Parameter(Mandatory = $true)][string]$GamePath,
    [Parameter(Mandatory = $true)][string]$LoaderZip
)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$loader = (Resolve-Path -LiteralPath $LoaderZip).Path
if ((Get-FileHash -LiteralPath $loader).Hash -ne 'E3A832397920A03A682E554E9ACE3631A558894D1ACE32CB7942CD05FBBD308E') {
    throw 'Expected SRMLInstaller_0.2.1c.zip from SlimeRancherModding/SRML v0.2.1.'
}
& "$PSScriptRoot/Build.ps1" -GamePath $GamePath
$mod = "$PSScriptRoot/dist/SlimeRancherMultiplayer"
$output = "$PSScriptRoot/dist/SlimeRancher-Duo.exe"
$bundle = "$PSScriptRoot/dist/duo-mod.zip"
Compress-Archive -LiteralPath "$mod/SlimeRancherMultiplayer.dll","$mod/modinfo.json" -DestinationPath $bundle -Force
$sources = 'Duo','Launcher','Library','AssemblyInfo' | ForEach-Object { Join-Path $PSScriptRoot "Launcher/$_.cs" }
& $compiler /nologo /target:winexe /platform:x64 /optimize+ /warnaserror+ /define:DUO /codepage:65001 `
    /reference:System.Windows.Forms.dll,System.Drawing.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll `
    "/win32manifest:$PSScriptRoot/Launcher/app.manifest" "/out:$output" `
    "/resource:$bundle,modpack.zip" "/resource:$loader,srml.zip" @sources
if ($LASTEXITCODE -ne 0) { throw 'Duo launcher compilation failed.' }
Get-FileHash -LiteralPath $output
