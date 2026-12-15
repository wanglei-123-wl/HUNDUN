$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$paths = @(
    'Assets/代码/Scripts/Cultivation/Protocol/RefiningMessages.cs'
    'Assets/代码/Scripts/Cultivation/Protocol/RefiningPreviewCalculator.cs'
    'Assets/代码/Scripts/Cultivation/Protocol/RefiningTaskClock.cs'
)
$source = ($paths | ForEach-Object {
    (Get-Content -LiteralPath (Join-Path $root $_) -Raw) -replace
        '(?m)^using [^;]+;\r?\n', ''
}) -join "`n"
$scene = Get-Content -LiteralPath (Join-Path $root 'Assets/美术/Scenes/WorldShell.unity') -Raw

$stubs = @'
using System;
using System.Globalization;
using Game.Inventory.Protocol.V2;
public class NetMessageBase { public string msgId; public string type; }
namespace Game.Inventory.Protocol.V2 {
    public class InventoryV2StackChangeDto { public int newCount; }
}

'@
Add-Type -TypeDefinition ($stubs + "`n" + $source) -IgnoreWarnings | Out-Null

function Assert-True($condition, [string]$message) {
    if (-not $condition) { throw $message }
}
function SceneBlock([int]$kind, [long]$id) {
    $pattern = "(?s)--- !u!$kind &$id`r?`n(?<body>.*?)(?=`r?`n--- !u!)"
    $matches = [regex]::Matches($scene, $pattern)
    Assert-True ($matches.Count -eq 1) "Missing or duplicate scene block $kind/$id."
    return $matches[0].Groups['body'].Value
}

$task = [Game.Cultivation.Protocol.RefiningTaskDto]::new()
$task.startedAtUnixMilliseconds = 1790500000000
$task.endsAtUnixMilliseconds = 1790500300000
$task.taskId = 'batch-1'
$clock = $null
Assert-True ([Game.Cultivation.Protocol.RefiningTaskClock]::TryCreate(
    $task, 1790500000000, 100.0, [ref]$clock) -and
    $clock.RemainingSeconds(100.0) -eq 300 -and
    [math]::Abs($clock.Progress(160.0) - 0.2) -lt 0.0001 -and
    $clock.RemainingSeconds(160.0) -eq 240 -and
    $clock.RemainingSeconds(400.0) -eq 0 -and
    $clock.Progress(400.0) -eq 1) `
    'The task clock must use server time and elapsed monotonic time for both displays.'
Assert-True ($clock.RemainingSeconds(100.0) -eq 300) `
    'Wall-time changes cannot affect a clock given unchanged monotonic time.'
$late = $null
Assert-True ([Game.Cultivation.Protocol.RefiningTaskClock]::TryCreate(
    $task, 1790500299500, 50.0, [ref]$late) -and
    $late.RemainingSeconds(50.0) -eq 1 -and
    $late.RemainingSeconds(50.5) -eq 0) `
    'A re-opened task must resume from the server absolute end, not restart.'
$invalid = $null
Assert-True (-not [Game.Cultivation.Protocol.RefiningTaskClock]::TryCreate(
    $task, 0, 100.0, [ref]$invalid)) `
    'Missing server time cannot silently use the local wall clock.'

$leftMeta = Get-Content -LiteralPath (
    Join-Path $root 'Assets/代码/Scripts/Cultivation/Presentation/RefiningTaskPresenter.cs.meta') -Raw
$rightMeta = Get-Content -LiteralPath (
    Join-Path $root 'Assets/代码/Scripts/Cultivation/Presentation/CultivationProgressPresenter.cs.meta') -Raw
$leftGuid = [regex]::Match($leftMeta, '(?m)^guid: ([0-9a-f]{32})\r?$').Groups[1].Value
$rightGuid = [regex]::Match($rightMeta, '(?m)^guid: ([0-9a-f]{32})\r?$').Groups[1].Value
Assert-True ($leftGuid -ne '' -and $rightGuid -ne '' -and
    (SceneBlock 1 1395841564) -match 'component: \{fileID: 2200000020\}' -and
    (SceneBlock 1 625551245) -match 'component: \{fileID: 2200000021\}' -and
    (SceneBlock 114 2200000020) -match
        "(?s)guid: $leftGuid.*?materialDropTarget: \{fileID: 1887203104\}.*?inventory: \{fileID: 390961493\}.*?countdownText: \{fileID: 1798083088\}.*?cultivationText: \{fileID: 267538611\}.*?taskFill: \{fileID: 1808865920\}.*?materialIcon: \{fileID: 1322811157\}" -and
    (SceneBlock 114 2200000021) -match
        "(?s)guid: $rightGuid.*?session: \{fileID: 2108349142\}.*?progressText: \{fileID: 1003707233\}.*?cultivationFill: \{fileID: 1974593791\}" -and
    $scene -notmatch '--- !u!114 &(1395841566|625551247)\r?\n') `
    'Task and cultivation progress must bind separate UI and have no health-driver conflict.'
Assert-True ((SceneBlock 224 1798083087) -match
    'm_SizeDelta: \{x: 125, y: 10\}' -and
    (SceneBlock 224 267538610) -match
    'm_SizeDelta: \{x: 145, y: 16\}') `
    'Time and reward text bounds must accommodate long task values.'
Write-Output 'PASS: server-calibrated task clock and separate refining and cultivation scene references.'
