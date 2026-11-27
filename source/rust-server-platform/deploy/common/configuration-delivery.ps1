# Deliver files declared in custom.ini using the shared SSH module.
. "$PSScriptRoot/ssh-connection.ps1"
$script:ConfigurationDeliveryDirectory = $PSScriptRoot

# Read optional custom.ini into file declarations; do not parse app contents.
function Read-CustomFiles {
    param([string]$Directory)

    $path = Join-Path $Directory 'custom.ini'
    if (-not (Test-Path -LiteralPath $path)) {
        return
    }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw 'custom.ini must be a regular file'
    }

    $files = [Collections.Generic.List[object]]::new()
    $file = $null
    foreach ($raw in [IO.File]::ReadAllLines($path)) {
        $line = $raw.TrimStart()
        if (-not $line -or $line.StartsWith('#') -or
            $line.StartsWith(';')) {
            continue
        }

        if ($line -match '^\[File:(/[^]]+)\]\s*$') {
            $file = @{ Target = $Matches[1]; Fields = @{} }
            $files.Add($file)
            continue
        }

        if ($null -eq $file -or $line -notmatch '^([^=]+)=(.*)$') {
            throw 'Malformed custom.ini'
        }

        $name = $Matches[1].Trim()
        $value = $Matches[2]
        if (-not $name -or [string]::IsNullOrWhiteSpace($value) -or
            $file.Fields.ContainsKey($name)) {
            throw 'Empty or duplicate custom.ini field'
        }
        $file.Fields[$name] = $value
    }
    return $files.ToArray()
}

# Read one source. Only metadata, never the source value, appears in errors.
function Get-ConfigurationSource {
    param([string]$Source, [string]$Directory)

    if ($Source.StartsWith('SSM:')) {
        return Get-OperatorSsmValue $Source.Substring(4)
    }
    if ($Source.StartsWith('local:')) {
        $path = $Source.Substring(6)
        if (-not [IO.Path]::IsPathRooted($path)) {
            $path = Join-Path $Directory $path
        }
        return [IO.File]::ReadAllText($path)
    }
    if ($Source.StartsWith('literal:')) {
        return $Source.Substring(8)
    }
    throw 'Unknown configuration source'
}

# Prepare a complete file: raw Source or KEY=VALUE lines from separate sources.
function Build-ConfigurationContent {
    param($File, [string]$Directory)

    $fields = $File.Fields
    if ($fields.ContainsKey('Source')) {
        if ($fields.Count -ne 4) {
            throw 'Source cannot be mixed with individual values'
        }
        return Get-ConfigurationSource $fields.Source $Directory
    }

    $lines = [Collections.Generic.List[string]]::new()
    foreach ($name in @($fields.Keys | Sort-Object -CaseSensitive)) {
        if ($name -in @('Owner', 'Group', 'Mode')) {
            continue
        }
        if ($name -notmatch '^[A-Z][A-Z0-9_]*$') {
            throw 'Invalid custom.ini variable name'
        }

        $value = Get-ConfigurationSource $fields[$name] $Directory
        $lines.Add("$name=$value")
    }
    if ($lines.Count -eq 0) {
        throw 'No configuration source declared'
    }
    return (($lines -join "`n") + "`n")
}

# Ensure remote file paths and account identifiers are safe as shell arguments.
function Assert-ConfigurationDestination {
    param($File)

    $path = $File.Target
    $fields = $File.Fields
    if ($path -notmatch '^/[A-Za-z0-9_./-]+$' -or
        $path -match '(^|/)\.\.?(/|$)' -or $path.Contains('//')) {
        throw 'Invalid target path in custom.ini'
    }

    foreach ($name in @('Owner', 'Group')) {
        if (-not $fields.ContainsKey($name) -or
            $fields[$name] -notmatch '^[a-z_][a-z0-9_-]*$') {
            throw "Invalid $name in custom.ini"
        }
    }
    if ($fields.Mode -notmatch '^0[0-7]{3}$') {
        throw 'Invalid Mode in custom.ini'
    }
}

# Create a local temporary directory whose contents inherit private ACLs.
function New-PrivateConfigurationDirectory {
    $path = Join-Path ([IO.Path]::GetTempPath()) (
        'rustserver-config-' + [IO.Path]::GetRandomFileName())
    [IO.Directory]::CreateDirectory($path) | Out-Null

    try {
        $user = [Security.Principal.WindowsIdentity]::GetCurrent().User
        $acl = New-Object Security.AccessControl.DirectorySecurity
        $acl.SetOwner($user)
        $acl.SetAccessRuleProtection($true, $false)
        $rule = [Security.AccessControl.FileSystemAccessRule]::new(
            $user, 'FullControl', 'ContainerInherit, ObjectInherit',
            'None', 'Allow')
        $acl.AddAccessRule($rule)
        [IO.Directory]::SetAccessControl($path, $acl)
    } catch {
        Remove-Item -LiteralPath $path -Recurse -Force
        throw
    }

    return $path
}

# SCP stages data in a private remote directory; sudo installs by file path.
# Neither file contents nor credentials are passed as command arguments.
function Install-RemoteConfiguration {
    param($Connection, [string]$LocalFile, $File)

    $remote = Invoke-SshCommand -Connection $Connection -Command (
        'umask 077; mktemp -d /tmp/rustserver-config.XXXXXXXX')
    if ($remote -notmatch '^/tmp/rustserver-config\.[A-Za-z0-9]{8}$') {
        throw 'Could not create remote temporary directory'
    }

    try {
        $helper = Join-Path $script:ConfigurationDeliveryDirectory 'install-config.sh'
        Send-SshFile -Connection $Connection -LocalPath $helper `
            -RemotePath "$remote/install.sh"
        Send-SshFile -Connection $Connection `
            -LocalPath (Join-Path $script:ConfigurationDeliveryDirectory 'ensure-metadata.sh') `
            -RemotePath "$remote/ensure-metadata.sh"
        Send-SshFile -Connection $Connection `
            -LocalPath (Join-Path $script:ConfigurationDeliveryDirectory 'logging.sh') `
            -RemotePath "$remote/logging.sh"
        Send-SshFile -Connection $Connection -LocalPath $LocalFile `
            -RemotePath "$remote/payload"

        $fields = $File.Fields
        $command = "sudo -n bash $remote/install.sh " +
            "$remote/payload $($File.Target) " +
            "$($fields.Owner) $($fields.Group) $($fields.Mode) preserve"
        Invoke-SshCommand -Connection $Connection -Command $command
    } finally {
        $cleanup = "rm -f -- $remote/payload $remote/install.sh $remote/ensure-metadata.sh $remote/logging.sh; " +
            "rmdir -- $remote"
        Invoke-SshCommand -Connection $Connection -Command $cleanup
    }
}

# Sequentially deliver all declarations with one already-open SSH connection.
function Publish-ApplicationConfiguration {
    param([Parameter(Mandatory)][string]$Directory,
          [Parameter(Mandatory)]$Connection)

    foreach ($file in @(Read-CustomFiles -Directory $Directory)) {
        Assert-ConfigurationDestination $file
        $content = Build-ConfigurationContent $file $Directory

        $temporary = New-PrivateConfigurationDirectory
        try {
            $localFile = Join-Path $temporary 'payload'
            [IO.File]::WriteAllText(
                $localFile, $content, [Text.UTF8Encoding]::new($false))
            Install-RemoteConfiguration $Connection $localFile $file
        } finally {
            Remove-Item -LiteralPath $temporary -Recurse -Force
        }
    }
}
