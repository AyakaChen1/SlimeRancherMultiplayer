param(
    [Parameter(Mandatory = $true)][string]$GamePath,
    [string]$SrmlReferencePath,
    [switch]$PairTest,
    [string]$OutputPath = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GamePath).Path
$managed = Join-Path $game 'SlimeRancher_Data/Managed'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The Windows .NET Framework C# compiler is required.'
}
if (-not $SrmlReferencePath) { $SrmlReferencePath = $managed }
$srml = Join-Path $SrmlReferencePath 'SRML.dll'

$managedReferences = @(
    'mscorlib.dll', 'System.dll', 'System.Core.dll',
    'Assembly-CSharp.dll', 'Assembly-CSharp-firstpass.dll', 'InControl.dll',
    'UnityEngine.AudioModule.dll', 'UnityEngine.UI.dll', 'UnityEngine.UIModule.dll', 'Unity.TextMeshPro.dll', 'UnityEngine.ParticleSystemModule.dll', 'UnityEngine.CoreModule.dll', 'UnityEngine.AnimationModule.dll', 'UnityEngine.IMGUIModule.dll', 'UnityEngine.InputLegacyModule.dll',
    'UnityEngine.ImageConversionModule.dll', 'UnityEngine.PhysicsModule.dll', 'UnityEngine.TextRenderingModule.dll', 'UnityEngine.ScreenCaptureModule.dll'
)
$references = @($managedReferences | ForEach-Object { Join-Path $managed $_ })
$references += $srml
$harmony = Join-Path $SrmlReferencePath '0Harmony.dll'
if (-not (Test-Path -LiteralPath $harmony -PathType Leaf)) { $harmony = Join-Path $game 'SRML/Libs/0Harmony.dll' }
$references += $harmony
foreach ($reference in $references) {
    if (-not (Test-Path -LiteralPath $reference -PathType Leaf)) { throw "Missing build reference: $reference" }
}

$sources = @(Get-ChildItem -LiteralPath @((Join-Path $PSScriptRoot 'Core'),
    (Join-Path $PSScriptRoot 'Networking'),
    (Join-Path $PSScriptRoot 'Players'), (Join-Path $PSScriptRoot 'SaveSystem'),
    (Join-Path $PSScriptRoot 'SteamLobby'), (Join-Path $PSScriptRoot 'SteamTransport'),
    (Join-Path $PSScriptRoot 'UI')) -Filter '*.cs' -File)
$target = Join-Path $OutputPath 'SlimeRancherMultiplayer'
New-Item -ItemType Directory -Path $target -Force | Out-Null
$dll = Join-Path $target 'SlimeRancherMultiplayer.dll'
$flags = @('/nologo', '/target:library', '/nostdlib+', '/noconfig', '/optimize+', '/warnaserror+', '/utf8output', '/codepage:65001', "/out:$dll")
$flags += @($references | ForEach-Object { "/reference:$_" })
$flags += @($sources | ForEach-Object { $_.FullName })
if ($PairTest) {
    $flags += '/define:SRMP_PAIR_TEST'
    $flags += (Join-Path $PSScriptRoot 'Tests/PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/SystemsProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/EconomyProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/DoorProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/DroneProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Science07Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/ExtractorE2EProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/DepotSnareE2EProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/ToyE2EProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/SpecialQuest08Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Ecology08Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Zone08Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Decorizer08Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/DepotSnare08PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Adventure08Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/PlayerSafety08Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/TempAmmo08Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/SaveReliability08Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/World09Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley09bProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Vacuum10Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Vacuum13Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Eco14Final15Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Rework15cProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Batch16Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Batch19_20Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Batch20CollectorPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Batch21_23Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley24Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley24bPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/ValleyFullPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley24dPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley24eCollectorPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley24fDeliveryPairProbe.cs')
}
& $compiler @flags
if ($LASTEXITCODE -ne 0) { throw "Mod compilation failed ($LASTEXITCODE)." }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'modinfo.json') -Destination $target -Force
Write-Output $dll
