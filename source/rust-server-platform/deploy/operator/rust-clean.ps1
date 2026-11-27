[CmdletBinding()]
param(
    [ValidateSet('Bootstrap', 'Clean', 'Tunnel', 'CloseTunnel')]
    [string]$Action,
    [ValidateSet('Development', 'Production')]
    [string]$ReleaseChannel
)

$ErrorActionPreference = 'Stop'
$deployDirectory = Split-Path -Parent $PSScriptRoot
$stateDirectory = Join-Path $env:LOCALAPPDATA 'RustServer'
$stateFile = Join-Path $stateDirectory 'operator-tunnel.json'
$errorLog = Join-Path $stateDirectory 'operator-tunnel.stderr.log'

. "$deployDirectory/common/ssh-connection.ps1"
. "$deployDirectory/common/configuration-delivery.ps1"
. "$deployDirectory/common/updater-release.ps1"

# Keep the original operator choices, without running legacy scripts.
function Show-OperatorMenu {
    Write-Host '1 - Bootstrap' -ForegroundColor Green
    Write-Host '2 - Clean (deletes ALL Docker data)' -ForegroundColor Red
    Write-Host '3 - Open Tunnel' -ForegroundColor Cyan
    Write-Host '4 - Close Tunnel' -ForegroundColor Magenta
    Write-Host '5 - Exit'
}

# Turn the menu selection into the same -Action names as the old Operator.
function Read-OperatorAction {
    Show-OperatorMenu
    switch (Read-Host 'Select') {
        '1' { return 'Bootstrap' }
        '2' { return 'Clean' }
        '3' { return 'Tunnel' }
        '4' { return 'CloseTunnel' }
        '5' { return '' }
        default { throw 'Unknown menu item' }
    }
}

# Send all Installer shell files; new steps need no changes here.
function Send-InstallerScripts {
    param([Parameter(Mandatory)]$Connection,
          [Parameter(Mandatory)][string]$RemoteDirectory)

    $repositoryRoot = Split-Path -Parent $deployDirectory
    $bootstrapDirectory = Join-Path $deployDirectory 'bootstrap'
    $commonDirectory = Join-Path $deployDirectory 'common'
    $configDirectory = Join-Path $deployDirectory 'config'
    $protectedPathsFile = Join-Path $repositoryRoot 'config/protected-paths.json'
    $entryPoint = Join-Path $deployDirectory 'install.sh'
    if (-not (Test-Path -LiteralPath $entryPoint -PathType Leaf)) {
        throw 'Installer entry point is missing'
    }

    $files = @(
        Get-Item -LiteralPath $entryPoint
        Get-ChildItem -LiteralPath $bootstrapDirectory -Recurse -File `
            -Filter '*.sh' | Sort-Object FullName
        Get-ChildItem -LiteralPath $commonDirectory -File |
            Where-Object { $_.Extension -eq '.sh' -or $_.Name -eq 'tools' } |
            Sort-Object FullName
        Get-ChildItem -LiteralPath (Join-Path $deployDirectory 'systemd') -File -Filter '*.service' | Sort-Object FullName
        Get-ChildItem -LiteralPath (Join-Path $deployDirectory 'nginx') -File -Filter '*.conf' | Sort-Object FullName
        Get-Item -LiteralPath (Join-Path $deployDirectory 'nginx/landing/index.html')
        Get-Item -LiteralPath $protectedPathsFile
        foreach ($relative in @(
            'docker/rust-server/compose.yml',
            'docker/rust-server/scripts/start-rust.sh',
            'docker/steamcmd/compose.yml',
            'docker/steamcmd/scripts/update-rust.sh',
            'docker/oxide/compose.yml',
            'docker/oxide/scripts/update-oxide.sh'
        )) {
            Get-Item -LiteralPath (Join-Path $repositoryRoot $relative)
        }
        Get-ChildItem -LiteralPath $configDirectory -Recurse -File |
            Where-Object {
                $_.Name -in @(
                    'defaults.ini', 'application.ini', 'terminal-tools.tsv'
                )
            } | Sort-Object FullName
    )

    foreach ($file in $files) {
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'Installer cannot contain symbolic links'
        }

        $relativeRoot = $deployDirectory
        if ([string]::Equals($file.FullName, $protectedPathsFile,
            [StringComparison]::OrdinalIgnoreCase)) {
            $relativeRoot = $repositoryRoot
        }
        if ($file.FullName.StartsWith(
            (Join-Path $repositoryRoot 'docker') + [IO.Path]::DirectorySeparatorChar,
            [StringComparison]::OrdinalIgnoreCase)) {
            $relativeRoot = $repositoryRoot
        }
        $relative = $file.FullName.Substring(
            $relativeRoot.Length + 1).Replace('\', '/')
        if ($relative -notmatch '^(install\.sh|(?:bootstrap|common)/[A-Za-z0-9_./-]+\.sh|common/tools|config/[A-Za-z0-9_./-]+\.ini|config/terminal-tools\.tsv|config/protected-paths\.json|systemd/[A-Za-z0-9_.-]+\.service|nginx/[A-Za-z0-9_.-]+\.conf|nginx/landing/index\.html|docker/(?:rust-server|steamcmd|oxide)/(?:compose\.yml|scripts/[a-z-]+\.sh))$' -or
            $relative -match '(^|/)\.\.?(/|$)') {
            throw 'Invalid Installer script path'
        }

        $remotePath = "$RemoteDirectory/$relative"
        $parent = $remotePath.Substring(0, $remotePath.LastIndexOf('/'))
        Invoke-SshCommand -Connection $Connection `
            -Command "mkdir -p -- $parent"
        Send-SshFile -Connection $Connection -LocalPath $file.FullName `
            -RemotePath $remotePath
    }
}

# Stage Installer resources and run the Bootstrap phases in order.
function Invoke-Bootstrap {
    $connection = Initialize-SshConnection
    $remote = [string](Invoke-SshCommand -Connection $connection `
        -Command 'umask 077; mktemp -d /tmp/.operator-install.XXXXXXXX')
    if ($remote -notmatch '^/tmp/\.operator-install\.[A-Za-z0-9]{8}$') {
        throw 'Cannot create private Installer directory'
    }

    try {
        Send-InstallerScripts -Connection $connection -RemoteDirectory $remote
        InstallUpdater -Connection $connection -RemoteDirectory $remote
        ProvisionHost -Connection $connection -RemoteDirectory $remote
        VerifyBootstrap -Connection $connection -RemoteDirectory $remote
    } finally {
        try {
            Invoke-SshCommand -Connection $connection `
                -Command "rm -rf -- $remote"
        } catch {
            Write-Warning 'Cannot remove remote Installer staging directory'
        }
    }
}

# Prepare the host and install Updater only when it is missing.
function InstallUpdater {
    param([Parameter(Mandatory)]$Connection,
          [Parameter(Mandatory)][string]$RemoteDirectory)

    $prepare = "sudo -n bash $RemoteDirectory/install.sh prepare"
    if ($ReleaseChannel) {
        $prepare += " $ReleaseChannel"
    }
    Invoke-SshCommand -Connection $Connection -Command $prepare `
        -Tty:(-not [Console]::IsOutputRedirected)

    $state = Invoke-SshCommand -Connection $Connection `
        -Command "sudo -n bash $RemoteDirectory/install.sh status"
    if ($state -notin @('READY', 'MISSING')) {
        throw 'Unexpected Updater installation state'
    }

    Publish-ApplicationConfiguration `
        -Directory (Join-Path $deployDirectory 'config/RustServer.Updater') `
        -Connection $Connection

    if ($state -eq 'READY') {
        Invoke-SshCommand -Connection $Connection `
            -Command "sudo -n bash $RemoteDirectory/install.sh configure-updater refresh" `
            -Tty:(-not [Console]::IsOutputRedirected)
        return
    }

    $channel = Invoke-SshCommand -Connection $Connection `
        -Command 'sudo -n cat /etc/rustserver/updater-release-channel'
    if ($channel -notin @('Development', 'Production')) {
        throw 'Invalid Updater release channel'
    }

    $workspace = New-PrivateConfigurationDirectory
    try {
        $package = Get-UpdaterReleasePackage -Channel $channel `
            -Workspace $workspace
        Invoke-SshCommand -Connection $Connection `
            -Command "mkdir -p -- $RemoteDirectory/artifacts"
        Send-SshFile -Connection $Connection -LocalPath $package.Archive `
            -RemotePath "$RemoteDirectory/artifacts/$([IO.Path]::GetFileName($package.Archive))"
        Send-SshFile -Connection $Connection -LocalPath $package.Checksum `
            -RemotePath "$RemoteDirectory/artifacts/$([IO.Path]::GetFileName($package.Checksum))"
        Invoke-SshCommand -Connection $Connection `
            -Command "sudo -n bash $RemoteDirectory/install.sh install $($package.Tag)" `
            -Tty:(-not [Console]::IsOutputRedirected)
        Invoke-SshCommand -Connection $Connection `
            -Command "sudo -n bash $RemoteDirectory/install.sh configure-updater" `
            -Tty:(-not [Console]::IsOutputRedirected)
    } finally {
        Remove-Item -LiteralPath $workspace -Recurse -Force
    }
}

# Create application host resources and deliver their persistent configuration.
function ProvisionHost {
    param([Parameter(Mandatory)]$Connection,
          [Parameter(Mandatory)][string]$RemoteDirectory)

    Invoke-SshCommand -Connection $Connection `
        -Command "sudo -n bash $RemoteDirectory/install.sh host-prepare" `
        -Tty:(-not [Console]::IsOutputRedirected)
    foreach ($name in @('Platform', 'Rust', 'RustServer.Auth', 'RustServer.Control', 'DevelopmentTls')) {
        Publish-ApplicationConfiguration `
            -Directory (Join-Path $deployDirectory "config/$name") `
            -Connection $Connection
    }
    Invoke-SshCommand -Connection $Connection `
        -Command "sudo -n bash $RemoteDirectory/install.sh host-rust-directories" `
        -Tty:(-not [Console]::IsOutputRedirected)
    Invoke-SshCommand -Connection $Connection `
        -Command "sudo -n bash $RemoteDirectory/install.sh host-runtime" `
        -Tty:(-not [Console]::IsOutputRedirected)
    Invoke-SshCommand -Connection $Connection `
        -Command "sudo -n bash $RemoteDirectory/install.sh host-systemd" `
        -Tty:(-not [Console]::IsOutputRedirected)
    Invoke-SshCommand -Connection $Connection `
        -Command "sudo -n bash $RemoteDirectory/install.sh host-nginx" `
        -Tty:(-not [Console]::IsOutputRedirected)
}

# Verify the running Updater before opening its Emergency UI tunnel.
function VerifyBootstrap {
    param([Parameter(Mandatory)]$Connection,
          [Parameter(Mandatory)][string]$RemoteDirectory)

    Invoke-SshCommand -Connection $Connection `
        -Command "sudo -n bash $RemoteDirectory/install.sh verify" `
        -Tty:(-not [Console]::IsOutputRedirected)
    if ($null -eq (Get-OwnedTunnel (Read-TunnelState))) {
        Open-OperatorTunnel
    } else {
        Test-TunnelEmergency -Port (Read-TunnelPort (Read-SshSettings) 'TUNNEL_LOCAL_PORT')
    }
}

# Copy only the active Clean script to a private, non-RustServer temp path.
function Invoke-RemoteClean {
    param([Parameter(Mandatory)]$Connection)

    $script = Join-Path $deployDirectory 'cleanup.sh'
    if (-not (Test-Path -LiteralPath $script -PathType Leaf)) {
        throw 'Active deploy/cleanup.sh is missing'
    }

    # Clean removes /tmp/rustserver*, so its own script uses another prefix.
    $remote = Invoke-SshCommand -Connection $Connection `
        -Command 'umask 077; mktemp -d /tmp/.operator-clean.XXXXXXXX'
    $remote = [string]$remote
    if ($remote -notmatch '^/tmp/\.operator-clean\.[A-Za-z0-9]{8}$') {
        throw 'Could not create a private remote directory'
    }

    try {
        Send-SshFile -Connection $Connection -LocalPath $script `
            -RemotePath "$remote/cleanup.sh"
        Invoke-SshCommand -Connection $Connection `
            -Command "sudo -n bash $remote/cleanup.sh"
    } finally {
        try {
            Invoke-SshCommand -Connection $Connection `
                -Command "rm -f -- $remote/cleanup.sh; rmdir -- $remote"
        } catch {
            Write-Warning 'Could not remove remote Clean staging directory'
        }
    }
}

# Validate the two tunnel ports provided by existing connection-env.
function Read-TunnelPort {
    param([hashtable]$Settings, [string]$Name)

    $number = 0
    if (-not $Settings.ContainsKey($Name) -or
        -not [int]::TryParse($Settings[$Name], [ref]$number) -or
        $number -lt 1 -or $number -gt 65535) {
        throw "Invalid $Name in connection-env"
    }
    return $number
}

# Read the local record created when this Operator started its SSH tunnel.
function Read-TunnelState {
    if (-not (Test-Path -LiteralPath $stateFile -PathType Leaf)) {
        return $null
    }
    return Get-Content -LiteralPath $stateFile -Raw | ConvertFrom-Json
}

# Only a process with the recorded PID, start time and executable is ours.
# An unrelated process occupying the same port must never be stopped.
function Get-OwnedTunnel {
    param($State)

    if ($null -eq $State) {
        return $null
    }

    $process = Get-Process -Id $State.Pid -ErrorAction SilentlyContinue
    if ($null -eq $process) {
        return $null
    }

    if ($process.StartTime.ToUniversalTime().Ticks -ne
        [long]$State.StartTicks) {
        return $null
    }

    if ($process.Path -ne [string]$State.Executable) {
        return $null
    }
    return $process
}

# Record process identity so a later Operator invocation can close only it.
function Save-TunnelState {
    param($Process, $Connection, [int]$LocalPort)

    New-Item -ItemType Directory -Force -Path $stateDirectory | Out-Null
    $record = @{
        Pid = $Process.Id
        StartTicks = $Process.StartTime.ToUniversalTime().Ticks
        Executable = $Connection.Ssh
        LocalPort = $LocalPort
    }
    $record | ConvertTo-Json | Set-Content -LiteralPath $stateFile
}

# Build tunnel arguments from the shared SSH settings, not another SSH stack.
function New-TunnelArguments {
    param($Connection, [int]$LocalPort, [int]$RemotePort)

    $forward = "127.0.0.1:$($LocalPort):127.0.0.1:$RemotePort"
    $options = $Connection.Options + @(
        '-N', '-T',
        '-o', 'ExitOnForwardFailure=yes',
        '-o', 'ServerAliveInterval=15',
        '-o', 'ServerAliveCountMax=3',
        '-p', [string]$Connection.Port,
        '-L', $forward,
        $Connection.Target
    )

    # Windows PowerShell passes Start-Process a single command-line string.
    # The shared SSH module already rejects quotes in the private-key path.
    $quoted = foreach ($value in $options) {
        if ($value -match '\s') {
            '"' + $value + '"'
        } else {
            $value
        }
    }
    return $quoted -join ' '
}

# Check Updater through localhost before opening its emergency interface.
function Wait-TunnelHealth {
    param($Process, [int]$Port)

    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        if ($Process.HasExited) {
            break
        }

        try {
            $reply = Invoke-WebRequest "http://127.0.0.1:$Port/health" `
                -UseBasicParsing -TimeoutSec 2
            if ($reply.StatusCode -eq 200 -and
                $reply.Content -match 'Healthy') {
                return
            }
        } catch {
            # The tunnel may still be establishing its SSH forwarding.
        }
        Start-Sleep -Milliseconds 250
    }
    throw 'SSH tunnel could not reach Updater /health'
}

# Emergency UI must be reachable through the localhost SSH forwarding.
function Test-TunnelEmergency {
    param([int]$Port)

    try {
        $response = Invoke-WebRequest "http://127.0.0.1:$Port/emergency" `
            -UseBasicParsing -TimeoutSec 5
        if ($response.StatusCode -ne 200) {
            throw 'Unexpected HTTP status'
        }
    } catch {
        throw 'Updater Emergency UI is unavailable through SSH Tunnel'
    }
}

# Open only an Operator-owned SSH tunnel; never free a foreign local port.
function Open-OperatorTunnel {
    $settings = Read-SshSettings
    $localPort = Read-TunnelPort $settings 'TUNNEL_LOCAL_PORT'
    $remotePort = Read-TunnelPort $settings 'UPDATER_PORT'

    $previous = Read-TunnelState
    if ($null -ne (Get-OwnedTunnel $previous)) {
        throw 'An Operator-owned SSH tunnel is already running'
    }
    Remove-Item -LiteralPath $stateFile -Force -ErrorAction SilentlyContinue

    $connection = Initialize-SshConnection
    $arguments = New-TunnelArguments $connection $localPort $remotePort

    New-Item -ItemType Directory -Force -Path $stateDirectory | Out-Null
    $process = Start-Process -FilePath $connection.Ssh -ArgumentList $arguments `
        -WindowStyle Hidden -PassThru -RedirectStandardError $errorLog

    try {
        Save-TunnelState $process $connection $localPort
        Wait-TunnelHealth $process $localPort
        Test-TunnelEmergency -Port $localPort
    } catch {
        if (-not $process.HasExited) {
            Stop-Process -InputObject $process -Force
        }
        Remove-Item -LiteralPath $stateFile -Force -ErrorAction SilentlyContinue
        throw
    }

    $url = "http://127.0.0.1:$localPort/emergency"
    Write-Host "Emergency UI: $url"
    try {
        Start-Process $url
    } catch {
        Write-Warning 'Open the Emergency UI URL manually'
    }
}

# Stop only the SSH process recorded by this Operator, never a port owner.
function Close-OperatorTunnel {
    $state = Read-TunnelState
    $process = Get-OwnedTunnel $state

    if ($null -ne $process) {
        Stop-Process -InputObject $process -Force
        Write-Host 'Operator SSH tunnel closed'
    } else {
        Write-Host 'No running Operator-owned tunnel'
    }

    Remove-Item -LiteralPath $stateFile -Force -ErrorAction SilentlyContinue
}

# Clearly report completion; a failed operation must never print SUCCESS.
function Write-OperationSuccess {
    param([Parameter(Mandatory)][string]$Name)

    Write-Host ''
    Write-Host "========== $($Name.ToUpperInvariant()) SUCCESS ==========" -ForegroundColor Green
    Write-Host ''
}

# Execute one selected action and report failures with a nonzero exit code.
function Main {
    if (-not $Action) {
        $script:Action = Read-OperatorAction
    }
    if (-not $Action) {
        return
    }

    switch ($Action) {
        'Bootstrap' {
            Invoke-Bootstrap
            Write-OperationSuccess 'Bootstrap'
        }
        'Clean' {
            $connection = Initialize-SshConnection
            Write-Host "Cleaning $($connection.Target): RustServer data and ALL Docker data will be removed." -ForegroundColor Red
            Invoke-RemoteClean -Connection $connection
            Write-OperationSuccess 'Clean'
        }
        'Tunnel' {
            Open-OperatorTunnel
        }
        'CloseTunnel' {
            Close-OperatorTunnel
        }
    }
}

try {
    Main
} catch {
    $name = if ($Action) { $Action.ToUpperInvariant() } else { 'OPERATOR' }
    Write-Host ''
    Write-Host "========== $name FAILED ==========" -ForegroundColor Red
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
}
