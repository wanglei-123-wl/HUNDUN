[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$ReleaseDirectory,
      [string]$SshTarget='qidao-release@qidao-hotupdate',
      [string]$PublicBaseUrl='http://47.93.78.106:18761/client-hotupdate/windows-mono-v1',
      [string]$LocalStoreDirectory,[string]$TrustedConfigPath,
      [string]$ProofDirectory,[string]$TaskId,[switch]$Acceptance,[switch]$StageOnly)

. (Join-Path $PSScriptRoot 'HotUpdate.Common.ps1')
if ($Acceptance -or $LocalStoreDirectory -or $TrustedConfigPath) {
    if (!$Acceptance -or !$LocalStoreDirectory -or !$TrustedConfigPath -or !$ProofDirectory) {
        throw 'Local test publication requires an acceptance store, its trust configuration and a proof directory.'
    }
    $uri = [uri]$PublicBaseUrl
    $store = Read-Utf8Json (Join-Path $LocalStoreDirectory 'store.json')
    if ($uri.Scheme -ne 'http' -or $uri.Host -ne '127.0.0.1' -or $uri.UserInfo -or !$store.acceptanceOnly) {
        throw 'Acceptance publication may use only a loopback URL and an acceptance-only store.'
    }
}
$package = Join-Path $ReleaseDirectory 'Package'
if (!(Test-Path -LiteralPath $package -PathType Container)) { $package = $ReleaseDirectory }
$candidate = Get-Content -Raw -LiteralPath (Join-Path $package 'package.json') | ConvertFrom-Json
$pointer = Join-Path $package 'current.json'
$expectedHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $pointer).Hash

$connection = @{SshTarget=$SshTarget;LocalStoreDirectory=$LocalStoreDirectory}
& (Join-Path $PSScriptRoot 'Get-HotUpdateServerState.ps1') @connection | Out-Null
$upload = & (Join-Path $PSScriptRoot 'Upload-HotUpdateRelease.ps1') @connection -ReleaseDirectory $ReleaseDirectory `
    -Acceptance:$Acceptance -TrustedConfigPath $TrustedConfigPath
if ($upload.releaseId -ne $candidate.releaseId -or $upload.status -notin 'staged','already-current') {
    throw 'The resource server did not confirm the expected signed release.'
}
if ($StageOnly) { $upload | ConvertTo-Json -Depth 12; return }
if ($upload.status -eq 'staged') {
    $result = & (Join-Path $PSScriptRoot 'Publish-HotUpdateRelease.ps1') @connection -ReleaseId $upload.releaseId -PublicBaseUrl $PublicBaseUrl
    if ($result.status -ne 'published') { throw 'The resource server did not confirm publication.' }
} else {
    $result = [pscustomobject]@{status='already-current'; releaseId=$upload.releaseId; sequence=$candidate.sequence}
}

$public = $PublicBaseUrl.TrimEnd('/') + '/current.json'
if (!$ProofDirectory) {
    $root = [IO.Path]::GetFullPath($ReleaseDirectory)
    $ProofDirectory = if ((Split-Path -Leaf $root) -eq 'Package' -or $package -eq $ReleaseDirectory) {
        Join-Path (Split-Path -Parent $root) ('PublicationProof-' + $candidate.releaseId)
    } else { Join-Path $root 'PublicationProof' }
}
[IO.Directory]::CreateDirectory($ProofDirectory) | Out-Null
$received = Join-Path $ProofDirectory ('.pointer-' + [Guid]::NewGuid().ToString('N') + '.tmp')
try {
    & curl.exe --noproxy '*' --fail --silent --show-error --connect-timeout 15 --max-time 60 `
        --header 'Cache-Control: no-cache' --output $received "$($public)?verify=$([guid]::NewGuid().ToString('N'))"
    if ($LASTEXITCODE -ne 0 -or (Get-FileHash -Algorithm SHA256 -LiteralPath $received).Hash -ne $expectedHash) {
        $result | ConvertTo-Json -Depth 12 | Write-Host
        throw 'Player download verification did not return the expected signed pointer.'
    }
    Move-Item -LiteralPath $received -Destination (Join-Path $ProofDirectory 'public-current.json') -Force
} finally { if (Test-Path -LiteralPath $received) { Remove-Item -LiteralPath $received } }

$result | Add-Member -NotePropertyMembers @{
    publicPointerVerified=$true; publicPointerSha256=$expectedHash.ToLowerInvariant(); taskId=$TaskId;
    mode=$(if ($Acceptance) {'acceptance'} else {'production'}); verifiedAtUtc=[DateTimeOffset]::UtcNow.ToString('o')
} -Force
Write-Utf8Json (Join-Path $ProofDirectory 'publication.json') $result
$result | ConvertTo-Json -Depth 12
