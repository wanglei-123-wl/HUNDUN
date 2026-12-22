[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidateSet('New','Build','Stage','Publish','Complete')][string]$Action,
    [ValidateSet('production','acceptance')][string]$Mode='production',
    [string]$TaskDirectory,
    [long]$Sequence,
    [ValidateSet('Auto','Baseline','Update','Reuse')][string]$ResourceMode='Auto',
    [string]$PreviousResourceReport,
    [string]$BaseClientProof,
    [string]$PublicBaseUrl
)

. (Join-Path $PSScriptRoot 'HotUpdate.Common.ps1')
$workspaceTool = Join-Path $PSScriptRoot 'release_workspace.py'
if ($Action -eq 'New') {
    Invoke-PythonJson @($workspaceTool,'new','--mode',$Mode)
    return
}
if (!$TaskDirectory) { throw 'Supply the task directory returned by New.' }
$task = Invoke-PythonJson @($workspaceTool,'check','--task',$TaskDirectory)
$root = $task.taskDirectory
$mutex = [Threading.Mutex]::new($false,'Local\QiDao-' + $task.taskId)
try {
    if (!$mutex.WaitOne(0)) { throw 'This task already has an operation in progress.' }
    try {
        if ($Action -eq 'Build') {
            if ($task.mode -ne 'production' -or $Sequence -le 0) { throw 'A real build requires a production-mode task and a positive release sequence.' }
            if (Test-Path -LiteralPath (Join-Path $root 'Release')) { throw 'Release output is immutable. Start a new task for a new build.' }
            $snapshot = Join-Path $root ('source-inputs-' + [Guid]::NewGuid().ToString('N') + '.json')
            $verifier = Join-Path (Split-Path -Parent $PSScriptRoot) 'ResourcePacking\Verify-ResourceInputs.ps1'
            & $verifier -ReportPath $snapshot | Out-Null
            & (Join-Path $PSScriptRoot 'Build-HotUpdateRelease.ps1') -TaskDirectory $root -Sequence $Sequence `
                -SourceVerificationReport $snapshot -ResourceMode $ResourceMode -PreviousResourceReport $PreviousResourceReport -BaseClientProof $BaseClientProof
        } elseif ($Action -eq 'Complete') {
            Invoke-PythonJson @($workspaceTool,'complete','--task',$root)
        } else {
            $parameters = @{ReleaseDirectory=(Join-Path $root 'Release');TaskId=$task.taskId;
                ProofDirectory=(Join-Path $root 'Proof');StageOnly=($Action -eq 'Stage')}
            if ($task.mode -eq 'acceptance') {
                if (!$PublicBaseUrl) { throw 'Supply the loopback channel URL for the local simulator.' }
                $parameters.Acceptance = $true
                $parameters.LocalStoreDirectory = Join-Path $root 'Simulator\Store'
                $parameters.TrustedConfigPath = Join-Path $root 'Simulator\trusted.json'
                $parameters.PublicBaseUrl = $PublicBaseUrl
            } elseif ($PublicBaseUrl) {
                throw 'The production task uses the configured production channel URL.'
            }
            & (Join-Path $PSScriptRoot 'Push-HotUpdateRelease.ps1') @parameters
        }
    } finally { $mutex.ReleaseMutex() }
} finally { $mutex.Dispose() }
