[CmdletBinding(DefaultParameterSetName = 'List')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Record')]
    [Parameter(Mandatory, ParameterSetName = 'Inspect')]
    [ValidateSet('Render', 'Capture')]
    [string] $Flow,

    [Parameter(Mandatory, ParameterSetName = 'Record')]
    [Parameter(Mandatory, ParameterSetName = 'Control')]
    [Parameter(Mandatory, ParameterSetName = 'Inspect')]
    [string] $Endpoint,

    [Parameter(Mandatory, ParameterSetName = 'Record')]
    [Parameter(Mandatory, ParameterSetName = 'Control')]
    [string] $Output,

    [Parameter(ParameterSetName = 'Record')]
    [ValidateRange(1, 900)]
    [int] $Seconds = 12,

    [Parameter(Mandatory, ParameterSetName = 'Control')]
    [switch] $TestTone,

    [Parameter(Mandatory, ParameterSetName = 'Inspect')]
    [switch] $InspectOnly
)

$ErrorActionPreference = 'Stop'
if (-not ('DjStudio.WasapiProbe' -as [type])) {
    Add-Type -Path (Join-Path $PSScriptRoot 'WasapiProbe.cs')
}

if ($PSCmdlet.ParameterSetName -eq 'List') {
    [DjStudio.WasapiProbe]::ListEndpoints() | ConvertTo-Json -Depth 3
    return
}
if ($InspectOnly) {
    [DjStudio.WasapiProbe]::Inspect($Flow -eq 'Capture', $Endpoint) | ConvertTo-Json -Depth 3
    return
}

$wavePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
if ([IO.Path]::GetExtension($wavePath) -ine '.wav') { throw 'Output muss auf .wav enden.' }
if ([IO.File]::Exists($wavePath) -or [IO.File]::Exists([IO.Path]::ChangeExtension($wavePath, '.packets.csv'))) {
    throw 'WAV oder Paketprotokoll existiert bereits.'
}
if ($TestTone) {
    [DjStudio.WasapiProbe]::CheckWithTestTone($Endpoint, $wavePath) | ConvertTo-Json -Depth 3
    return
}
[DjStudio.WasapiProbe]::Record($Flow -eq 'Capture', $Endpoint, $wavePath, $Seconds) |
    ConvertTo-Json -Depth 3
