#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName='Test')]
param(
    [Parameter(Mandatory, ParameterSetName='Test')]
    [ValidatePattern('^[a-zA-Z0-9]+(-[a-zA-Z0-9]+)*$')]
    [string]$TestCode,

    [Parameter(Mandatory, ParameterSetName='Release')]
    [switch]$Release
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/DeliveryVersion.ps1"
if (!$Release -and !$TestCode) { throw 'Specify -TestCode or -Release' }
$kind = if ($Release) { 'Release' } else { 'Test' }
$folder = if ($Release) { 'Release' } else { "test-$TestCode" }
$project = Join-Path (Split-Path $PSScriptRoot) 'src/AgentDeck'
$bin = Join-Path $project 'bin' $folder
$record = Join-Path $env:LOCALAPPDATA 'AgentDeck/version.json'

$result = Invoke-DeckDelivery $record $bin $kind {
    param($version, $stage)
    dotnet build "$project/AgentDeck.csproj" -c Release -o $stage -v:minimal "-p:FileVersion=$($version.File)" "-p:InformationalVersion=$($version.Product)"
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
    foreach ($file in 'AgentDeck.exe','AgentDeck.dll') {
        $metadata = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $stage $file))
        if ($metadata.FileVersion -cne $version.File -or $metadata.ProductVersion -cne $version.Product -or
            $metadata.ProductName -cne 'AgentDeck') {
            throw "Unexpected version in $file - $($metadata.ProductName) $($metadata.FileVersion) $($metadata.ProductVersion)"
        }
    }
}
Write-Output "v$($result.Product)"
Write-Output (Join-Path $bin $result.Number 'AgentDeck.exe')
