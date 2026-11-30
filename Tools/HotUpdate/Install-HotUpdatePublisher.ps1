[CmdletBinding()]
param(
    [string]$ArchivePath = 'D:\QiDaoBuildOutputs\Deployment\qidao-hotupdate-publisher.tar',
    [switch]$PrepareOnly
)

. (Join-Path $PSScriptRoot 'HotUpdate.Common.ps1')
$sshDir = Join-Path $env:USERPROFILE '.ssh'
$key = Join-Path $sshDir 'qidao-hotupdate-publisher'
$config = Join-Path $sshDir 'config'
if (!(Test-Path -LiteralPath $key) -and !(Test-Path -LiteralPath "$key.pub")) {
    [IO.Directory]::CreateDirectory($sshDir) | Out-Null
    & ssh-keygen.exe -q -t ed25519 -N '' -C 'qidao-hotupdate-publisher' -f $key
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the release SSH key.' }
}
if (!(Test-Path -LiteralPath $key -PathType Leaf) -or !(Test-Path -LiteralPath "$key.pub" -PathType Leaf)) {
    throw 'The release SSH keypair is incomplete.'
}

$hostConfig = @'
Host qidao-hotupdate
    HostName 47.93.78.106
    HostKeyAlias 47.93.78.106
    User qidao-release
    IdentityFile ~/.ssh/qidao-hotupdate-publisher
    IdentitiesOnly yes
    BatchMode yes
    StrictHostKeyChecking yes
'@
$utf8 = [Text.UTF8Encoding]::new($false)
$configText = if (Test-Path -LiteralPath $config) { [IO.File]::ReadAllText($config) } else { '' }
if (!$configText.Replace("`r`n", "`n").Contains($hostConfig.Replace("`r`n", "`n"))) {
    if ($configText -match '(?im)^\s*Host\s+[^\r\n]*\bqidao-hotupdate\b') { throw 'SSH host alias already exists with different settings.' }
    if ($configText) { $hostConfig += "`n`nHost *`n$configText" }
    [IO.File]::WriteAllText($config, "$hostConfig`n", $utf8)
}

$archive = [IO.Path]::GetFullPath($ArchivePath)
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($archive)) | Out-Null
$bundle = Join-Path ([IO.Path]::GetTempPath()) ('qidao-publisher-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($bundle) | Out-Null
$tools = @('release_common.py','release_package.py','release_retention.py','release_store.py')
$normalized = @('install-publisher.sh','publisher_ssh.py','nginx-hotupdate.location.conf')
$hash = Get-HotUpdateToolchainHash
try {
    foreach ($file in $tools) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $bundle }
    foreach ($file in $normalized) {
        $source = [IO.File]::ReadAllText((Join-Path $PSScriptRoot $file)).Replace("`r`n", "`n")
        [IO.File]::WriteAllText((Join-Path $bundle $file), $source, $utf8)
    }
    $publicKey = [IO.File]::ReadAllText("$key.pub").Trim()
    [IO.File]::WriteAllText((Join-Path $bundle 'publisher.pub'), "$publicKey`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $bundle 'toolchain.sha256'), "$hash`n", $utf8)
    $requests = @{
        init = @{action='init'; publicRoot='/srv/hundun-resources/client-hotupdate/windows-mono-v1';
                 config=(Read-Utf8Json $script:TrustedConfig); acceptanceOnly=$false;
                 policy=(Read-Utf8Json (Join-Path $PSScriptRoot 'RetentionPolicy.json'))}
        state = @{action='state'}
    }
    foreach ($name in $requests.Keys) {
        $request = $requests[$name]
        $request['toolchainSha256'] = $hash
        $json = $request | ConvertTo-Json -Compress -Depth 80
        $encoded = [Convert]::ToBase64String($utf8.GetBytes($json))
        [IO.File]::WriteAllText((Join-Path $bundle "$name.b64"), "$encoded`n", $utf8)
    }
    & tar.exe -cf $archive -C $bundle @tools @normalized publisher.pub toolchain.sha256 init.b64 state.b64
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the server setup archive.' }
} finally {
    Get-ChildItem -LiteralPath $bundle -File | Remove-Item
    Remove-Item -LiteralPath $bundle
}
if ($PrepareOnly) { Get-Item -LiteralPath $archive; return }

$admin = 'root@47.93.78.106'
$adminKey = Join-Path $sshDir 'qidao-release-20261128'
$adminArgs = @('-i',$adminKey,'-o','BatchMode=yes','-o','IdentitiesOnly=yes','-o','StrictHostKeyChecking=yes','-o','ConnectTimeout=15')
$remote = & ssh.exe @adminArgs $admin 'mktemp -d /root/qidao-hotupdate-install.XXXXXXXX'
if ($LASTEXITCODE -ne 0 -or $remote -notmatch '^/root/qidao-hotupdate-install\.[A-Za-z0-9]{8}$') {
    throw "Administrator SSH unavailable. Use the root console with $archive."
}
& scp.exe @adminArgs $archive "${admin}:${remote}/publisher.tar"
if ($LASTEXITCODE -ne 0) { throw 'Could not upload the server setup archive.' }
& ssh.exe @adminArgs $admin "set -eu; tar -xf '$remote/publisher.tar' -C '$remote'; bash '$remote/install-publisher.sh'" | Write-Host
if ($LASTEXITCODE -ne 0) { throw 'Resource server setup failed. Check the output before publishing.' }

$connection = 'qidao-release@qidao-hotupdate'
$result = & (Join-Path $PSScriptRoot 'Get-HotUpdateServerState.ps1') -SshTarget $connection
if ($result.pendingRecovery) { throw 'The release store reports an interrupted transaction.' }
$rejection = & ssh.exe -o LogLevel=ERROR $connection 'true' 2>&1
if ($LASTEXITCODE -ne 1 -or ($rejection -join "`n") -notmatch 'Expected a hot-update store command') {
    throw 'The release account did not reject a shell command as expected.'
}
[pscustomobject]@{status='ready'; sshTarget=$connection; currentId=$result.state.currentId; highestSequence=$result.state.highestSequence}
