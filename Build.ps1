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
    $flags += (Join-Path $PSScriptRoot 'Tests/Wilds25PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Wilds25bMudballPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Wilds25cCrackPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Wilds25dPickupPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Grotto26PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Grotto26bReloadPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Tarr26cEcologyProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Transform26ePairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Crop27PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/WildPhase27cPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/RuinsExchange27dPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Visual28Probe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Visual28bRenderProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Vacuum29PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Vacuum29bGuestChainProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley31MochiDeliveryPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley31bReworkPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Ruins32PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Ruins32aGatePairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Ruins32bSlotPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Market34PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Market35VacSpeedPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley36RealEntryPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley36bSameTrackPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley36cFullLoopPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley37Z35PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley37cStrictZ35PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Silo38V40PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Fx39BoomRadPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Tarr40MusicFxPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Gordo41BurstPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Profile42SettingsProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley43ReconnectPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Final45V05P31PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley46ColdSaveProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Options47RealUiProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Market48V05PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley50Z11PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley51QsPullPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley52Slot2PairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley53DeathIsoPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley53dCrossProcProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley53fEpochBoundaryProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Vacuum54SweepPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Vacuum54bSixRoundProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Vacuum54cLatencyPairProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Vacuum54dPullTraceProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Effects55RefineryExtractorProbe.cs')
    $flags += (Join-Path $PSScriptRoot 'Tests/Valley56FullRunPairProbe.cs')
}
& $compiler @flags
if ($LASTEXITCODE -ne 0) { throw "Mod compilation failed ($LASTEXITCODE)." }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'modinfo.json') -Destination $target -Force
Write-Output $dll
