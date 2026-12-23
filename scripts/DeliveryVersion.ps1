#requires -Version 7.2

function Get-DeckVersion([datetime]$Date, [int]$Sequence, [ValidateSet('Test','Release')]$Kind) {
    if ($Sequence -lt 1 -or $Sequence -gt 65534) { throw 'Sequence outside Windows file version range' }
    $year = $Date.Year % 100
    $number = '{0:D2}{1:D3}.{2:D2}' -f $year, $Date.DayOfYear, $Sequence
    [pscustomobject]@{
        Number = $number
        Product = if ($Kind -eq 'Test') { "$number-test" } else { $number }
        File = "$year.$($Date.DayOfYear).$Sequence.0"
    }
}

function Invoke-DeckDelivery {
    param(
        [string]$StatePath,
        [string]$OutputRoot,
        [ValidateSet('Test','Release')]$Kind,
        [scriptblock]$Build,
        [scriptblock]$Clock = { [datetimeoffset]::UtcNow },
        [switch]$ReserveOnly
    )
    $ErrorActionPreference = 'Stop'
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($StatePath))
    # Keep the lock separate: the JSON file is atomically replaced, never edited in place.
    $guard = [IO.File]::Open("$StatePath.lock", 'OpenOrCreate', 'ReadWrite', 'None')
    try {
        $now = [datetimeoffset](& $Clock)
        $today = $now.ToOffset([timespan]::FromHours(8)).Date
        $iso = $today.ToString('yyyy-MM-dd', [cultureinfo]::InvariantCulture)
        $sequence = 1
        if (Test-Path -LiteralPath $StatePath) {
            $last = [IO.File]::ReadAllText($StatePath) | ConvertFrom-Json -AsHashtable
            if ($last -isnot [Collections.IDictionary] -or $last.date -notmatch '^\d{4}-\d{2}-\d{2}$' -or
                $last.sequence -isnot [long] -or $last.sequence -lt 1 -or $last.sequence -gt 65534) {
                throw "Invalid version record: $StatePath"
            }
            $previous = [datetime]::ParseExact($last.date, 'yyyy-MM-dd', [cultureinfo]::InvariantCulture)
            if ($last.version -ne (Get-DeckVersion $previous $last.sequence $Kind).Number) {
                throw "Invalid version record: $StatePath"
            }
            if ($previous -gt $today) { throw 'Check the clock: version record is dated in the future' }
            if ($previous -eq $today) { $sequence = $last.sequence + 1 }
        }

        $info = Get-DeckVersion $today $sequence $Kind
        $destination = Join-Path $OutputRoot $info.Number
        if (Test-Path -LiteralPath $destination) { throw "Delivery already exists: $destination" }
        $id = [guid]::NewGuid().ToString('N')
        $temp = "$StatePath.$id.tmp"
        $stageDir = Join-Path $OutputRoot ".build-$id"
        try {
            if (!$ReserveOnly) {
                $null = [IO.Directory]::CreateDirectory($stageDir)
                & $Build $info $stageDir | Out-Host
            }
            $json = [ordered]@{ date = $iso; sequence = $sequence; version = $info.Number } | ConvertTo-Json
            [IO.File]::WriteAllText($temp, $json)
            # VS compiles after this process exits. Never reuse a reserved number.
            if ($ReserveOnly) {
                [IO.File]::Move($temp, $StatePath, $true)
                return $info
            }
            [IO.Directory]::Move($stageDir, $destination)
            try { [IO.File]::Move($temp, $StatePath, $true) }
            catch {
                [IO.Directory]::Move($destination, $stageDir)
                throw
            }
        } finally {
            [IO.File]::Delete($temp)
            if (!$ReserveOnly -and (Test-Path -LiteralPath $stageDir)) {
                Remove-Item -LiteralPath $stageDir -Recurse -Force
            }
        }
        return $info
    } finally { $guard.Dispose() }
}
