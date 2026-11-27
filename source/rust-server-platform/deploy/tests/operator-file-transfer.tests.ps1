# Runs without contacting a VM. Loads only the audited function definition;
# rust-clean.ps1's Main/Bootstrap entry point is never executed.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$operatorFile = Join-Path (Split-Path -Parent $PSScriptRoot) 'operator/rust-clean.ps1'
$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile(
    $operatorFile, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count -ne 0) {
    throw "Operator PowerShell syntax errors: $($parseErrors -join ', ')"
}

$functionAst = $ast.Find({
    param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -eq 'Send-InstallerScripts'
}, $true)
if ($null -eq $functionAst) {
    throw 'Send-InstallerScripts function was not found'
}
. ([scriptblock]::Create($functionAst.Extent.Text))

function Assert {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw $Message }
}

$script:sentFiles = [System.Collections.Generic.List[object]]::new()
$script:remoteCommands = [System.Collections.Generic.List[string]]::new()
function Send-SshFile {
    param($Connection, [string]$LocalPath, [string]$RemotePath)
    $script:sentFiles.Add([pscustomobject]@{
        LocalPath = $LocalPath
        RemotePath = $RemotePath
    })
}
function Invoke-SshCommand {
    param($Connection, [string]$Command)
    $script:remoteCommands.Add($Command)
}

$fixture = Join-Path ([IO.Path]::GetTempPath()) (
    'operator-transfer-test-' + [guid]::NewGuid().ToString('N'))
$remote = '/tmp/operator-installer-test'
try {
    $fixtureFiles = @(
        'deploy/install.sh',
        'deploy/bootstrap/steps/80-prepare-host.sh',
        'deploy/common/install-config.sh',
        'deploy/config/defaults.ini',
        'deploy/config/terminal-tools.tsv',
        'deploy/config/not-approved.json',
        'deploy/systemd/rustserver-control.service',
        'deploy/nginx/site.conf',
        'deploy/nginx/landing/index.html',
        'config/protected-paths.json',
        'config/not-approved.json',
        'docker/rust-server/compose.yml',
        'docker/rust-server/scripts/start-rust.sh',
        'docker/steamcmd/compose.yml',
        'docker/steamcmd/scripts/update-rust.sh',
        'docker/oxide/compose.yml',
        'docker/oxide/scripts/update-oxide.sh'
    )
    foreach ($relative in $fixtureFiles) {
        $path = Join-Path $fixture ($relative.Replace('/', [IO.Path]::DirectorySeparatorChar))
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $path) | Out-Null
        Set-Content -LiteralPath $path -Value $relative
    }

    $script:deployDirectory = Join-Path $fixture 'deploy'
    $connection = @{ Test = $true }
    Send-InstallerScripts -Connection $connection -RemoteDirectory $remote

    $expected = @(
        'install.sh',
        'bootstrap/steps/80-prepare-host.sh',
        'common/install-config.sh',
        'config/defaults.ini',
        'config/terminal-tools.tsv',
        'config/protected-paths.json',
        'systemd/rustserver-control.service',
        'nginx/site.conf',
        'nginx/landing/index.html',
        'docker/rust-server/compose.yml',
        'docker/rust-server/scripts/start-rust.sh',
        'docker/steamcmd/compose.yml',
        'docker/steamcmd/scripts/update-rust.sh',
        'docker/oxide/compose.yml',
        'docker/oxide/scripts/update-oxide.sh'
    )
    $actual = @($script:sentFiles |
        ForEach-Object { $_.RemotePath.Substring($remote.Length + 1) } |
        Sort-Object)
    $difference = @(Compare-Object ($expected | Sort-Object) $actual)
    Assert ($difference.Count -eq 0) "Unexpected Installer transfer set: $($difference | Out-String)"
    Assert ($actual.Count -eq $expected.Count) 'Installer transfer count differs'

    $policyTransfers = @($script:sentFiles |
        Where-Object { $_.RemotePath -eq "$remote/config/protected-paths.json" })
    Assert ($policyTransfers.Count -eq 1) 'Exactly one protected-paths.json must be transferred'
    $policyFile = Join-Path $fixture 'config/protected-paths.json'
    Assert ([string]::Equals($policyTransfers[0].LocalPath, $policyFile,
        [StringComparison]::OrdinalIgnoreCase)) 'The transferred policy must originate from repository config/'
    Assert ($script:remoteCommands.Count -eq $expected.Count) 'Expected one mkdir for each file'
    Assert (@($script:remoteCommands | Where-Object {
        $_ -ne "mkdir -p -- $remote" -and
            -not $_.StartsWith("mkdir -p -- $remote/", [StringComparison]::Ordinal)
    }).Count -eq 0) 'Unexpected remote staging command'

    # An absent required policy is a hard failure, not an incomplete Bootstrap.
    Remove-Item -LiteralPath $policyFile
    $missingRejected = $false
    try {
        Send-InstallerScripts -Connection $connection -RemoteDirectory $remote
    } catch {
        $missingRejected = $true
    }
    Assert $missingRejected 'Missing protected-paths.json was silently accepted'

    # The new file has the same no-symlink guarantee as Installer scripts.
    New-Item -ItemType SymbolicLink -Path $policyFile -Target (
        Join-Path $fixture 'config/not-approved.json') | Out-Null
    $linkRejected = $false
    try {
        Send-InstallerScripts -Connection $connection -RemoteDirectory $remote
    } catch {
        $linkRejected = $_.Exception.Message -like '*cannot contain symbolic links*'
    }
    Assert $linkRejected 'Symlinked protected-paths.json was accepted'

    Write-Host 'Operator Bootstrap file manifest, exact JSON allowlist, missing-file and symlink checks passed.'
} finally {
    Remove-Item -LiteralPath $fixture -Recurse -Force -ErrorAction SilentlyContinue
}
