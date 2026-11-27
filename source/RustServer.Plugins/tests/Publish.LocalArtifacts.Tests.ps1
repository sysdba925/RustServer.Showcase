Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '../scripts/publish.ps1')

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) {
        throw $Message
    }
}

$root = Join-Path ([System.IO.Path]::GetTempPath()) ("rustserver-plugins-publish-test-" + [Guid]::NewGuid().ToString('N'))
$publish = Join-Path $root 'publish'
$artifacts = Join-Path $root 'artifacts'
$version = 'v0.1.0-dev.18'
try {
    New-Item -ItemType Directory -Force -Path $publish, $artifacts | Out-Null
    foreach ($filename in @(
        'RustServer.Plugins.Launcher.dll',
        'RustServer.Plugins.Launcher.deps.json',
        'RustServer.Plugins.Launcher.runtimeconfig.json'
    )) {
        [System.IO.File]::WriteAllText((Join-Path $publish $filename), "initial-$filename")
    }

    New-Item -ItemType Directory -Force -Path (Join-Path $publish 'configuration') | Out-Null
    [System.IO.File]::WriteAllText(
        (Join-Path $publish 'configuration/plugins.schema.json'),
        '{"schemaVersion":1}')
    [System.IO.File]::WriteAllText(
        (Join-Path $publish 'configuration/plugins.example.env'),
        'RUSTSERVER_PLUGINS_URL=http://127.0.0.1:5114')

    # First local build creates the two artifacts.
    $first = New-PublishArchive -PublishDirectory $publish -ArchiveDirectory $artifacts -Version $version -KnownTags @('v0.1.0-dev.17')
    Assert-True (Test-Path -LiteralPath $first.ArchivePath -PathType Leaf) 'Archive was not created.'
    Assert-True (Test-Path -LiteralPath $first.ChecksumPath -PathType Leaf) 'SHA256 was not created.'

    # Simulate an unpublished GitHub release attempt. A retry must replace
    # ONLY this version's local output, never unrelated historical releases.
    $unrelated = Join-Path $artifacts 'RustServer.Plugins-v0.1.0-dev.17-linux-x64.tar.gz'
    [System.IO.File]::WriteAllText($unrelated, 'published-version-must-stay')
    [System.IO.File]::WriteAllText((Join-Path $publish 'RustServer.Plugins.Launcher.dll'), 'updated-and-different')
    $second = New-PublishArchive -PublishDirectory $publish -ArchiveDirectory $artifacts -Version $version -KnownTags @('v0.1.0-dev.17')
    Assert-True ($second.Sha256 -ne $first.Sha256) 'Retry did not repack the modified payload.'
    Assert-True (([System.IO.File]::ReadAllText($second.ChecksumPath)).Contains($second.Sha256)) 'Stale checksum was not replaced.'
    Assert-True (([System.IO.File]::ReadAllText($unrelated)) -eq 'published-version-must-stay') 'Retry modified an unrelated release.'

    # Once the selected tag exists on GitHub, even a direct archive helper
    # invocation must refuse replacement and preserve local bytes.
    $hashBefore = $second.Sha256
    $rejected = $false
    try {
        New-PublishArchive -PublishDirectory $publish -ArchiveDirectory $artifacts -Version $version -KnownTags @($version) | Out-Null
    }
    catch {
        $rejected = $_.Exception.Message -like '*existing GitHub tag*'
    }
    Assert-True $rejected 'Existing published GitHub tag was not protected.'
    $sha256 = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::OpenRead($second.ArchivePath)
        try {
            $digest = $sha256.ComputeHash($stream)
        }
        finally { $stream.Dispose() }
    }
    finally { $sha256.Dispose() }
    $hashAfter = [System.BitConverter]::ToString($digest).Replace('-', '').ToLowerInvariant()
    Assert-True ($hashAfter -eq $hashBefore) 'Published-tag safeguard modified the local archive.'

    # A failed attempt may leave only the checksum. The next attempt must
    # remove it and create a consistent pair, instead of failing 2nd publish.
    Remove-Item -LiteralPath $second.ArchivePath -Force
    $third = New-PublishArchive -PublishDirectory $publish -ArchiveDirectory $artifacts -Version $version -KnownTags @('v0.1.0-dev.17')
    Assert-True (Test-Path -LiteralPath $third.ArchivePath -PathType Leaf) 'Archive was not regenerated from a partial pair.'
    Assert-True (Test-Path -LiteralPath $third.ChecksumPath -PathType Leaf) 'Checksum was not regenerated from a partial pair.'

    Write-Host 'Publish.LocalArtifacts.Tests: PASS'
}
finally {
    if (Test-Path -LiteralPath $root) {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
