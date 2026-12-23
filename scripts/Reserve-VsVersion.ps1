#requires -Version 7.2
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/DeliveryVersion.ps1"
$record = Join-Path $env:LOCALAPPDATA 'AgentDeck/version.json'
$bin = Join-Path $PSScriptRoot '../src/AgentDeck/bin/Release'
$version = Invoke-DeckDelivery $record $bin Release -ReserveOnly
"$($version.Product)|$($version.File)"
