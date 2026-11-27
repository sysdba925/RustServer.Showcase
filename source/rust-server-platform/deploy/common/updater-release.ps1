# Select and download one paired Updater Release on Windows.

# HTTP authentication never enters URLs or native command arguments.
function New-GitHubHeaders {
    param([string]$Token, [string]$Accept)

    return @{
        Authorization = "Bearer $Token"
        Accept = $Accept
        'X-GitHub-Api-Version' = '2022-11-28'
        'User-Agent' = 'RustServer-Windows-Operator'
    }
}

# Match the Updater channel policy and sort releases by numeric SemVer.
function Find-UpdaterRelease {
    param([string]$Channel, [string]$Token)

    $candidates = [Collections.Generic.List[object]]::new()
    $pattern = if ($Channel -eq 'Development') {
        '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)-dev\.(0|[1-9][0-9]*)$'
    } else {
        '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$'
    }

    for ($page = 1; $page -le 100; $page++) {
        $url = "https://api.github.com/repos/sysdba925/" +
            "RustServer.Updater/releases?per_page=100&page=$page"
        try {
            $items = Invoke-RestMethod -Method Get -Uri $url `
                -Headers (New-GitHubHeaders $Token 'application/vnd.github+json')
        } catch {
            throw 'Unable to list Updater Releases'
        }
        foreach ($release in $items) {
            if ($release.draft -or !([string]$release.tag_name -cmatch $pattern)) {
                continue
            }
            if ([bool]$release.prerelease -ne ($Channel -eq 'Development')) {
                continue
            }
            try {
                $major = [long]$Matches[1]
                $minor = [long]$Matches[2]
                $patch = [long]$Matches[3]
                $revision = if ($Channel -eq 'Development') {
                    [long]$Matches[4]
                } else {
                    [long]0
                }
            } catch {
                continue
            }
            $candidates.Add([pscustomobject]@{
                Major = $major; Minor = $minor; Patch = $patch
                Revision = $revision; Release = $release
            })
        }
        if ($items.Count -lt 100) {
            break
        }
    }

    $winner = $candidates | Sort-Object -Property `
        @{Expression='Major';Descending=$true}, `
        @{Expression='Minor';Descending=$true}, `
        @{Expression='Patch';Descending=$true}, `
        @{Expression='Revision';Descending=$true} |
        Select-Object -First 1

    if ($null -eq $winner) {
        throw "No published Updater Release for $Channel"
    }
    return $winner.Release
}

# Download the exact authenticated API asset, never its browser URL.
function Save-UpdaterAsset {
    param($Asset, [string]$Path, [string]$Token)

    $uri = [uri]$Asset.url
    if ($uri.Scheme -ne 'https' -or $uri.Host -ne 'api.github.com' -or
        $uri.AbsolutePath -notmatch '^/repos/sysdba925/RustServer.Updater/releases/assets/[0-9]+$') {
        throw 'Invalid Release asset endpoint'
    }
    try {
        Invoke-WebRequest -Method Get -Uri $uri.AbsoluteUri `
            -Headers (New-GitHubHeaders $Token 'application/octet-stream') `
            -UseBasicParsing -OutFile $Path | Out-Null
    } catch {
        throw 'Cannot download Updater Release asset'
    }
}

# Verify the exact sidecar checksum before forwarding to Ubuntu.
function Assert-UpdaterChecksum {
    param([string]$Archive, [string]$Checksum)

    $line = [IO.File]::ReadAllText($Checksum).TrimEnd()
    $name = [IO.Path]::GetFileName($Archive)
    if ($line -notmatch '^([A-Fa-f0-9]{64})  (.+)$' -or
        $Matches[2] -cne $name) {
        throw 'Invalid Updater checksum file'
    }
    $expected = $Matches[1]
    $actual = (Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash
    if ($actual -ine $expected) {
        throw 'Updater Release SHA-256 mismatch'
    }
}

# SSM bootstrap token stays on Windows; only verified artifacts are returned.
function Get-UpdaterReleasePackage {
    param([string]$Channel, [string]$Workspace)

    $token = Get-OperatorSsmValue '/rustserver/secrets/github-bootstrap-token'
    $release = Find-UpdaterRelease -Channel $Channel -Token $token
    $tag = [string]$release.tag_name
    $filename = "RustServer.Updater-$tag-linux-x64.tar.gz"
    $checksumName = "$filename.sha256"
    $archiveAsset = @($release.assets | Where-Object { $_.name -ceq $filename })
    $checksumAsset = @($release.assets | Where-Object { $_.name -ceq $checksumName })
    if ($archiveAsset.Count -ne 1 -or $checksumAsset.Count -ne 1) {
        throw 'Updater Release assets are missing or duplicated'
    }

    $archive = Join-Path $Workspace $filename
    $checksum = Join-Path $Workspace $checksumName
    Save-UpdaterAsset $archiveAsset[0] $archive $token
    Save-UpdaterAsset $checksumAsset[0] $checksum $token
    Assert-UpdaterChecksum -Archive $archive -Checksum $checksum
    return [pscustomobject]@{
        Tag = $tag
        Archive = $archive
        Checksum = $checksum
    }
}
