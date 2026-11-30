[CmdletBinding()]
param([string]$Compiler = 'C:\QiDaoBuild\Tools\InnoSetup\ISCC.exe',
      [Parameter(Mandatory=$true)][string]$WorkDirectory)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$root = Join-Path ([IO.Path]::GetFullPath($WorkDirectory)) ('installer-check-' + [guid]::NewGuid().ToString('N'))
$payload = Join-Path $root 'payload'
[void][IO.Directory]::CreateDirectory($payload)
function Invoke-Installer([string]$File, [string[]]$Options) {
    $result = Start-Process -FilePath $File -ArgumentList $Options -Wait -PassThru -WindowStyle Hidden
    if ($result.ExitCode -ne 0) { throw "$File returned $($result.ExitCode)" }
}
function Check([bool]$Test, [string]$Reason) { if (!$Test) { throw $Reason } }
function Seed([string]$Relative) {
    $path = Join-Path $root $Relative
    [void][IO.Directory]::CreateDirectory((Split-Path $path -Parent))
    [IO.File]::WriteAllText($path,'fixture')
    $path
}
$src = Join-Path $project 'Tools\HotUpdate'
$iss = [IO.File]::ReadAllText((Join-Path $src 'QiDao.iss'))
# Redirect only the two known folders after their production lookup has run.
$hook = '  LowData := LocalLowDirectory;'
Check ($iss.Contains($hook)) 'Cache-root fixture hook missing'
$iss = $iss.Replace($hook, $hook + "`r`n  LocalData := ExtractFileDir(ExpandConstant('{app}')) + '\Local';`r`n  LowData := ExtractFileDir(ExpandConstant('{app}')) + '\LocalLow';")

Copy-Item -LiteralPath (Join-Path $src 'ChineseSimplified.isl') -Destination $root
[void](Seed 'payload\齐道.exe')
$app = Join-Path $root 'app'
$guid = [guid]::NewGuid().ToString()
$icon = Join-Path (Split-Path $Compiler -Parent) 'SetupClassicIcon.ico'
$options = @('/Q',"/DClientSource=$payload","/DInstallerOutput=$root","/DGameIcon=$icon",'/DBuildStamp=test',
             "/DReleaseAppId={{$guid}","/DAppInstallDir=$app","/DDesktopFolder=$root\desktop",
             "/DProgramsFolder=$root\programs","$root\QiDao.iss")
$quiet = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-')
$installer = Join-Path $root '齐道安装程序_test.exe'
$uninstaller = Join-Path $app 'unins000.exe'
$cache = @('Local\QiDao\CodeExecution\hash1\old.dll','LocalLow\QianGuang\齐道\CodeUpdates\windows-mono-v1\v1\code.dll',
           'LocalLow\QianGuang\齐道\com.unity.addressables\catalog.hash','LocalLow\Unity\QianGuang_齐道\old\bundle') | ForEach-Object {Seed $_}
$keep = @('LocalLow\QianGuang\齐道\PrivateChat\history','LocalLow\QianGuang\齐道\settings',
          'LocalLow\Unity\OtherGame\bundle','Local\QiDao\other','outside\protected') | ForEach-Object {Seed $_}
$junction = Join-Path $root 'LocalLow\Unity\QianGuang_齐道\ref'
New-Item -ItemType Junction -Path $junction -Target (Join-Path $root 'outside') | Out-Null
foreach ($version in @('0.1.3','0.1.4')) {
    $template = $iss
    if ($version -eq '0.1.3') { $template = $iss.Substring(0,$iss.IndexOf('[Code]')) }
    [IO.File]::WriteAllText((Join-Path $root 'QiDao.iss'),$template,[Text.UTF8Encoding]::new($true))
    & $Compiler "/DAppVersionNumber=$version" @options
    Check ($LASTEXITCODE -eq 0) 'Compiler failed'
    Invoke-Installer $installer ($quiet + "/LOG=`"$root\install-$version.log`"")
    foreach ($path in $cache+$keep) { Check (Test-Path -LiteralPath $path) "Installation or upgrade removed $path" }
}
# A harmless process with the player's image name exercises the running-client guard.
$fakePlayerDir = Join-Path $root 'running-process'
[void][IO.Directory]::CreateDirectory($fakePlayerDir)
$fakePlayer = Join-Path $fakePlayerDir '齐道.exe'
Copy-Item -LiteralPath (Join-Path $env:SystemRoot 'System32\ping.exe') -Destination $fakePlayer
$running = Start-Process -FilePath $fakePlayer -ArgumentList '-t 127.0.0.1' -WindowStyle Hidden -PassThru
try {
    $blocked = Start-Process $uninstaller -ArgumentList ($quiet + "/LOG=`"$root\running.log`"") -Wait -PassThru -WindowStyle Hidden
    Check ($blocked.ExitCode -ne 0) 'Uninstall proceeded with an active player'
    foreach ($path in $cache) { Check (Test-Path -LiteralPath $path) "Active-player cache removed: $path" }
} finally {
    if (!$running.HasExited) { $running.Kill(); $running.WaitForExit() }
    $running.Dispose()
}
# Hold an actual cache file open to exercise a partial cleanup and retry.
$held = [IO.File]::Open($cache[-1], 'Open', 'Read', 'None')
try {
    $failed = Start-Process $uninstaller -ArgumentList ($quiet + "/LOG=`"$root\locked.log`"") -Wait -PassThru -WindowStyle Hidden
    Check ($failed.ExitCode -ne 0) 'Uninstall reported success despite a locked cache file'
    Check (Test-Path -LiteralPath $uninstaller) 'Uninstaller unavailable for retry'
    Check (Test-Path -LiteralPath $cache[-1]) 'Locked cache file unexpectedly removed'
} finally { $held.Dispose() }
Invoke-Installer $uninstaller ($quiet + "/LOG=`"$root\uninstall.log`"")
foreach ($path in $cache) { Check (!(Test-Path -LiteralPath $path)) "Cache survived: $path" }
foreach ($path in $keep) { Check (Test-Path -LiteralPath $path) "Uninstall removed protected file: $path" }
Check (!(Test-Path -LiteralPath $uninstaller)) 'Uninstaller did not finish'
# Reinstall and test an absent cache and a redirected parent.
Invoke-Installer $installer $quiet
$redirected = Join-Path $root 'Local\QiDao'
$sentinel = Seed 'outside-parent\CodeExecution\untouched'
Rename-Item -LiteralPath $redirected -NewName 'QiDao-original'
New-Item -ItemType Junction -Path $redirected -Target (Join-Path $root 'outside-parent') | Out-Null
Invoke-Installer $uninstaller ($quiet + "/LOG=`"$root\uninstall-reinstall.log`"")
Check (Test-Path -LiteralPath $sentinel) 'Followed a redirected parent'
"PASS: upgrade, uninstall, reinstall, absent cache, running player, locked-file retry, nested junction and redirected parent. Logs: $root"
