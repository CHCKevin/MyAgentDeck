#requires -Version 7.2
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../scripts/DeliveryVersion.ps1"

function Assert-VersionCheck($ok, $name) { if (!$ok) { throw "Failed: $name" } }
function Assert-DeliveryFailure([scriptblock]$action, $expected) {
    try { & $action } catch {
        if ($_.Exception.Message -notlike "*$expected*") { throw }
        return
    }
    throw "Expected failure: $expected"
}

$root = Join-Path $PSScriptRoot 'AgentDeck.Smoke/bin/test-version' ([guid]::NewGuid().ToString('N'))
$state = Join-Path $root 'version.json'
$day = [datetimeoffset]'2026-12-20T16:00:00Z'
$fake = { param($version, $stage) [IO.File]::WriteAllText("$stage/build.txt", $version.Product) }
try {
    $first = Invoke-DeckDelivery $state "$root/test-a" Test $fake { $day }
    Assert-VersionCheck ($first.Product -eq '26355.01-test' -and $first.File -eq '26.355.1.0') 'Taipei midnight'
    Assert-VersionCheck ([IO.File]::ReadAllText("$root/test-a/26355.01/build.txt") -eq $first.Product) 'delivery directory'
    $before = [IO.File]::ReadAllText($state)
    Assert-DeliveryFailure { Invoke-DeckDelivery $state "$root/test-b" Test { throw 'build failed' } { $day } } 'build failed'
    Assert-VersionCheck ([IO.File]::ReadAllText($state) -eq $before) 'failed build changed state'
    $lock = [IO.File]::Open("$state.lock", 'OpenOrCreate', 'ReadWrite', 'None')
    try {
        Assert-DeliveryFailure { Invoke-DeckDelivery $state "$root/test-b" Test $fake { $day } } 'version.json.lock'
    } finally { $lock.Dispose() }
    $reserved = Invoke-DeckDelivery $state "$root/Release" Release -ReserveOnly -Clock { $day }
    Assert-VersionCheck ($reserved.Product -eq '26355.02') 'VS reservation'
    Assert-VersionCheck (!(Test-Path "$root/Release/26355.02")) 'VS keeps the normal output path'
    $second = Invoke-DeckDelivery $state "$root/Release" Release $fake { $day }
    Assert-VersionCheck ($second.Product -eq '26355.03') 'shared sequence'
    $third = Invoke-DeckDelivery $state "$root/test-c" Test $fake { $day.AddDays(1) }
    Assert-VersionCheck ($third.Product -eq '26356.01-test') 'next day'
    Assert-DeliveryFailure { Invoke-DeckDelivery $state "$root/test-a" Test $fake { $day } } 'clock'
    Assert-VersionCheck ((Get-DeckVersion ([datetime]'2024-12-31') 100 Test).Product -eq '24366.100-test') 'leap day and three digits'
    [IO.File]::WriteAllText($state, '{}')
    Assert-DeliveryFailure { Invoke-DeckDelivery $state "$root/test-d" Test $fake { $day } } 'Invalid'
    Assert-VersionCheck ([IO.File]::ReadAllText($state) -eq '{}') 'invalid record overwritten'
    'Version checks passed'
} finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
