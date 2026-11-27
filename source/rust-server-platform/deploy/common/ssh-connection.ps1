# Shared SSH connection for Windows Operator scripts.
# Import from deploy/common; relative SSH_KEY still uses deploy/operator.

$script:SshOperatorDirectory = Join-Path (Split-Path -Parent $PSScriptRoot) 'operator'

# Read an AWS SSM parameter without printing its contents or AWS errors.
function Get-OperatorSsmValue {
    param([Parameter(Mandatory)][string]$Name)

    $aws = (Get-Command aws -CommandType Application -ErrorAction Stop).Source
    $lines = @(& $aws ssm get-parameter --name $Name --with-decryption `
        --profile rustserver-installer --region eu-central-1 `
        --query 'Parameter.Value' --output text 2>$null)

    if ($LASTEXITCODE -ne 0 -or $lines.Count -eq 0) {
        throw "Could not read AWS SSM parameter: $Name"
    }

    $value = $lines -join "`n"
    if ([string]::IsNullOrWhiteSpace($value)) {
        throw "AWS SSM parameter is empty: $Name"
    }
    return $value
}

# Read connection-env; only SSH settings belong to this module.
function Read-SshSettings {
    $content = Get-OperatorSsmValue '/rustserver/operator/connection-env'
    $settings = @{}

    foreach ($line in ($content -split "`r?`n")) {
        if ($line -match '^\s*(#|$)') {
            continue
        }
        if ($line -notmatch '^([A-Z][A-Z0-9_]*)=(.*)$') {
            throw 'Invalid connection-env line'
        }

        $name = $Matches[1]
        if ($settings.ContainsKey($name) -or -not $Matches[2]) {
            throw "Duplicate or empty connection setting: $name"
        }
        $settings[$name] = $Matches[2]
    }

    foreach ($name in @('SSH_HOST', 'SSH_USER', 'SSH_PORT', 'SSH_KEY')) {
        if (-not $settings.ContainsKey($name)) {
            throw "Missing connection setting: $name"
        }
    }

    if ($settings.SSH_HOST -notmatch '^[A-Za-z0-9][A-Za-z0-9.:-]*$' -or
        $settings.SSH_USER -notmatch '^[a-z_][a-z0-9_-]*$') {
        throw 'Invalid SSH host or username'
    }

    $port = 0
    if (-not [int]::TryParse($settings.SSH_PORT, [ref]$port) -or
        $port -lt 1 -or $port -gt 65535) {
        throw 'Invalid SSH port'
    }
    $settings.SSH_PORT = $port
    return $settings
}

# Resolve SSH_KEY as before: ~, absolute, or relative to deploy/operator.
function Resolve-SshKeyPath {
    param([Parameter(Mandatory)][string]$ConfiguredPath)

    if ($ConfiguredPath -match '^~[/\\]') {
        return Join-Path $env:USERPROFILE $ConfiguredPath.Substring(2)
    }
    if ([IO.Path]::IsPathRooted($ConfiguredPath)) {
        return $ConfiguredPath
    }
    return Join-Path $script:SshOperatorDirectory $ConfiguredPath
}

# Remove the local staging file even when key creation fails.
function Clear-SshTemporaryFile {
    param([string]$Path)

    if ($Path -and (Test-Path -LiteralPath $Path)) {
        Remove-Item -LiteralPath $Path -Force
    }
}

# Materialize the private key at SSH_KEY, restricted to the current user.
# The configured key is persistent; only the staging file is temporary.
function Write-SshPrivateKey {
    param([Parameter(Mandatory)][string]$Path,
          [Parameter(Mandatory)][string]$Content)

    $directory = Split-Path -Parent $Path
    [IO.Directory]::CreateDirectory($directory) | Out-Null

    if (Test-Path -LiteralPath $Path) {
        $item = Get-Item -LiteralPath $Path -Force
        if ($item.PSIsContainer -or
            ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Configured SSH key path is unsafe'
        }
    }

    $user = [Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl = New-Object Security.AccessControl.FileSecurity
    $acl.SetOwner($user)
    $acl.SetAccessRuleProtection($true, $false)
    $rule = [Security.AccessControl.FileSystemAccessRule]::new(
        $user, 'FullControl', 'Allow')
    $acl.AddAccessRule($rule)

    $temporary = Join-Path $directory (
        '.rustserver-key-' + [IO.Path]::GetRandomFileName())
    try {
        [IO.File]::WriteAllText(
            $temporary, $Content, (New-Object Text.UTF8Encoding($false)))
        [IO.File]::SetAccessControl($temporary, $acl)

        if (Test-Path -LiteralPath $Path) {
            [IO.File]::SetAccessControl($Path, $acl)
            [IO.File]::Copy($temporary, $Path, $true)
        } else {
            [IO.File]::Move($temporary, $Path)
        }
        [IO.File]::SetAccessControl($Path, $acl)
    } finally {
        Clear-SshTemporaryFile $temporary
    }
}

# Build arguments shared by ssh and scp; never disable host-key checks.
function New-SshConnectionOptions {
    param([Parameter(Mandatory)][string]$KeyPath)

    return @(
        '-o', 'BatchMode=yes',
        '-o', 'IdentitiesOnly=yes',
        '-o', 'StrictHostKeyChecking=yes',
        '-o', 'ConnectTimeout=10',
        '-i', $KeyPath
    )
}

# Check that the remote host accepts a noninteractive SSH session.
function Test-SshConnection {
    param([Parameter(Mandatory)]$Connection)

    $ssh = $Connection.Ssh
    $arguments = $Connection.Options + @(
        '-p', [string]$Connection.Port, $Connection.Target, 'true')

    & $ssh @arguments 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw 'SSH connection failed; check the host key and credentials'
    }
}

# Read SSM settings, prepare the key, and return a tested connection.
function Initialize-SshConnection {
    $settings = Read-SshSettings
    $key = Resolve-SshKeyPath $settings.SSH_KEY

    if ($key.Contains('"')) {
        throw 'Invalid SSH key path'
    }

    $content = Get-OperatorSsmValue '/rustserver/operator/ssh/private-key'
    Write-SshPrivateKey -Path $key -Content $content

    $connection = [pscustomobject]@{
        Ssh = (Get-Command ssh -CommandType Application -ErrorAction Stop).Source
        Scp = (Get-Command scp -CommandType Application -ErrorAction Stop).Source
        Target = "$($settings.SSH_USER)@$($settings.SSH_HOST)"
        Port = $settings.SSH_PORT
        KeyPath = $key
        Options = @(New-SshConnectionOptions -KeyPath $key)
    }
    Test-SshConnection -Connection $connection
    return $connection
}

# Run one remote command through the established SSH connection.
function Invoke-SshCommand {
    param([Parameter(Mandatory)]$Connection,
          [Parameter(Mandatory)][string]$Command,
          [switch]$Tty)

    $ssh = $Connection.Ssh
    $arguments = $Connection.Options + @(
        '-p', [string]$Connection.Port, $Connection.Target, $Command)

    # Allocate a remote terminal only when requested by an interactive caller.
    if ($Tty) {
        $arguments = @('-tt') + $arguments
    }

    & $ssh @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "SSH command failed (exit $LASTEXITCODE)"
    }
}

# Copy a local file through SCP, using the same connection parameters.
function Send-SshFile {
    param([Parameter(Mandatory)]$Connection,
          [Parameter(Mandatory)][string]$LocalPath,
          [Parameter(Mandatory)][string]$RemotePath)

    if (-not (Test-Path -LiteralPath $LocalPath -PathType Leaf)) {
        throw 'Local file does not exist'
    }
    if ($RemotePath -notmatch '^/[A-Za-z0-9_./-]+$') {
        throw 'Remote path must be a simple absolute Linux path'
    }
    if ([IO.Path]::GetFullPath($LocalPath) -eq
        [IO.Path]::GetFullPath($Connection.KeyPath)) {
        throw 'Refusing to transfer the SSH private key'
    }

    $scp = $Connection.Scp
    $destination = "$($Connection.Target):$RemotePath"
    $arguments = $Connection.Options + @(
        '-P', [string]$Connection.Port, $LocalPath, $destination)

    & $scp @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "SCP transfer failed (exit $LASTEXITCODE)"
    }
}
