[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$ReleaseDirectory)

$ErrorActionPreference = 'Stop'
. 'C:\QiDaoBuild\Initialize-BuildEnvironment.ps1'
$target = 'qidao-release@qidao-hotupdate'
$package = Join-Path $ReleaseDirectory 'Package'
if (!(Test-Path -LiteralPath $package -PathType Container)) { $package = $ReleaseDirectory }
$candidate = Get-Content -Raw -LiteralPath (Join-Path $package 'package.json') | ConvertFrom-Json
$pointer = Join-Path $package 'current.json'
$expectedHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $pointer).Hash

& (Join-Path $PSScriptRoot 'Get-HotUpdateServerState.ps1') -SshTarget $target | Out-Null
$upload = & (Join-Path $PSScriptRoot 'Upload-HotUpdateRelease.ps1') -SshTarget $target -ReleaseDirectory $ReleaseDirectory
if ($upload.releaseId -ne $candidate.releaseId -or $upload.status -notin 'staged','already-current') {
    throw 'The resource server did not confirm the expected signed release.'
}
if ($upload.status -eq 'staged') {
    $result = & (Join-Path $PSScriptRoot 'Publish-HotUpdateRelease.ps1') -SshTarget $target -ReleaseId $upload.releaseId
    if ($result.status -ne 'published') { throw 'The resource server did not confirm publication.' }
} else {
    $result = [pscustomobject]@{status='already-current'; releaseId=$upload.releaseId; sequence=$candidate.sequence}
}

$public = 'http://47.93.78.106:18761/client-hotupdate/windows-mono-v1/current.json'
$received = [IO.Path]::GetTempFileName()
try {
    & curl.exe --noproxy '*' --fail --silent --show-error --connect-timeout 15 --max-time 60 `
        --header 'Cache-Control: no-cache' --output $received "$($public)?verify=$([guid]::NewGuid().ToString('N'))"
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash -Algorithm SHA256 -LiteralPath $received).Hash -ne $expectedHash) {
        $result | ConvertTo-Json -Depth 12 | Write-Host
        throw 'Player download verification did not return the expected signed pointer.'
    }
} finally { Remove-Item -LiteralPath $received }

$result | Add-Member -NotePropertyName publicPointerVerified -NotePropertyValue $true -PassThru | ConvertTo-Json -Depth 12
