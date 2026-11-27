[CmdletBinding()]
param(
    [string[]]$Services,
    [ValidateSet('Development', 'Production')]
    [string]$Channel = 'Development',
    [switch]$DryRun,
    [switch]$Publish,
    [switch]$PlanOnly,
    [string]$RepositoriesRoot
)

# With no CLI service selection, open the mouse-driven single-service GUI.
# Explicit -Services calls retain the previous automation/PlanOnly contract.
if (-not $PSBoundParameters.ContainsKey('Services') -and
    -not $PlanOnly -and -not $DryRun -and -not $Publish) {
    $gui = Join-Path $PSScriptRoot 'build-and-publish-gui.ps1'
    if ([string]::IsNullOrWhiteSpace($RepositoriesRoot)) {
        & $gui
    } else {
        & $gui -RepositoriesRoot $RepositoriesRoot
    }
    return
}

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($Publish -and $DryRun) {
    throw 'Choose either -Publish or -DryRun, not both.'
}

# The platform checkout is one of the sibling repositories in E:\Projects\rust.
# Resolving from the script location also supports a relocated workspace.
if ([string]::IsNullOrWhiteSpace($RepositoriesRoot)) {
    $RepositoriesRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
}
else {
    $RepositoriesRoot = [IO.Path]::GetFullPath($RepositoriesRoot)
}

$catalog = @(
    [pscustomobject]@{ Name = 'Control';       Repository = 'RustServer.Control';       Project = 'src/RustServer.Control.Launcher/RustServer.Control.Launcher.csproj' }
    [pscustomobject]@{ Name = 'Plugins';       Repository = 'RustServer.Plugins';       Project = 'src/RustServer.Plugins.Launcher/RustServer.Plugins.Launcher.csproj' }
    [pscustomobject]@{ Name = 'Web';           Repository = 'RustServer.Web';           Project = $null }
    [pscustomobject]@{ Name = 'Snapshots';     Repository = 'RustServer.Snapshots';     Project = 'src/RustServer.Snapshots.Launcher/RustServer.Snapshots.Launcher.csproj' }
    [pscustomobject]@{ Name = 'Versions';      Repository = 'RustServer.Versions';      Project = 'src/RustServer.Versions.Launcher/RustServer.Versions.Launcher.csproj' }
    [pscustomobject]@{ Name = 'Rcon';          Repository = 'RustServer.Rcon';          Project = 'src/RustServer.Rcon.Launcher/RustServer.Rcon.Launcher.csproj' }
    [pscustomobject]@{ Name = 'PluginCatalog'; Repository = 'RustServer.PluginCatalog'; Project = 'src/RustServer.PluginCatalog.Launcher/RustServer.PluginCatalog.Launcher.csproj' }
    [pscustomobject]@{ Name = 'Auth';          Repository = 'RustServer.Auth';          Project = 'RustServer.Auth.Launcher/RustServer.Auth.Launcher.csproj' }
    [pscustomobject]@{ Name = 'Updater';       Repository = 'RustServer.Updater';       Project = 'src/RustServer.Updater.Launcher/RustServer.Updater.Launcher.csproj' }
)

function Get-PublishPlan {
    param(
        [Parameter(Mandatory)] $Service,
        [Parameter(Mandatory)] [string]$SelectedChannel,
        [Parameter(Mandatory)] [bool]$IsDryRun
    )

    $directory = Join-Path $RepositoriesRoot $Service.Repository
    if ($Service.Name -eq 'Web') {
        $scriptPath = Join-Path $directory 'scripts/publish.ps1'
        $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $scriptPath, '-Channel', $SelectedChannel)
        if ($IsDryRun) { $arguments += '-DryRun' }
        return [pscustomobject]@{
            Directory = $directory; RequiredFile = $scriptPath
            Executable = 'powershell.exe'; Arguments = [string[]]$arguments
        }
    }

    $project = Join-Path $directory $Service.Project
    $arguments = @('publish', $project, "-p:PublishProfile=$SelectedChannel")
    if ($IsDryRun) { $arguments += '-p:GitHubReleaseDryRun=true' }
    return [pscustomobject]@{
        Directory = $directory; RequiredFile = $project
        Executable = 'dotnet'; Arguments = [string[]]$arguments
    }
}

function Format-PublishPlan {
    param([Parameter(Mandatory)] $Plan)
    $words = @($Plan.Executable) + @($Plan.Arguments)
    $quoted = @($words | ForEach-Object {
        if ($_ -match '[\s''"]') { "'" + $_.Replace("'", "''") + "'" } else { $_ }
    })
    return "Push-Location -LiteralPath '$($Plan.Directory.Replace("'", "''"))'; & $($quoted -join ' '); Pop-Location"
}

function Show-PublishPlan {
    param([object[]]$ChosenServices, [string]$SelectedChannel, [bool]$IsDryRun)
    $lines = @()
    foreach ($service in $ChosenServices) {
        $plan = Get-PublishPlan -Service $service -SelectedChannel $SelectedChannel -IsDryRun $IsDryRun
        $lines += "# $($service.Name)"
        $lines += Format-PublishPlan -Plan $plan
    }
    return ($lines -join [Environment]::NewLine)
}

function Invoke-PublishBatch {
    param([object[]]$ChosenServices, [string]$SelectedChannel, [bool]$IsDryRun)

    $statuses = [ordered]@{}
    foreach ($service in $ChosenServices) { $statuses[$service.Name] = 'Not started' }

    foreach ($service in $ChosenServices) {
        Write-Host ''
        Write-Host ("--- {0} / {1} ---" -f $service.Name, $SelectedChannel) -ForegroundColor Cyan
        try {
            $plan = Get-PublishPlan -Service $service -SelectedChannel $SelectedChannel -IsDryRun $IsDryRun
            if (-not (Test-Path -LiteralPath $plan.Directory -PathType Container)) {
                throw "Local repository not found: $($plan.Directory)"
            }
            if (-not (Test-Path -LiteralPath $plan.RequiredFile -PathType Leaf)) {
                throw "Publish entry point not found: $($plan.RequiredFile)"
            }
            if (-not (Get-Command $plan.Executable -ErrorAction SilentlyContinue)) {
                throw "Command not found: $($plan.Executable)"
            }

            Push-Location -LiteralPath $plan.Directory
            try {
                $commandArguments = [string[]]$plan.Arguments
                & $plan.Executable @commandArguments
                $code = $LASTEXITCODE
            }
            finally {
                Pop-Location
            }

            if ($code -ne 0) { throw "Publisher exited with code $code." }
            $statuses[$service.Name] = 'Success'
            Write-Host "$($service.Name): Success" -ForegroundColor Green
        }
        catch {
            $statuses[$service.Name] = 'Failed'
            Write-Host "$($service.Name): Failed - $($_.Exception.Message)" -ForegroundColor Red
            break
        }
    }

    Write-Host ''
    Write-Host '=== Publish summary ===' -ForegroundColor Cyan
    foreach ($service in $ChosenServices) {
        $status = $statuses[$service.Name]
        $color = switch ($status) {
            'Success' { 'Green' }
            'Failed' { 'Red' }
            default { 'DarkYellow' }
        }
        Write-Host ("{0,-14} {1}" -f $service.Name, $status) -ForegroundColor $color
    }
    if (@($statuses.Values | Where-Object { $_ -eq 'Failed' }).Count -gt 0) { return 1 }
    return 0
}

function Resolve-ServiceSelection {
    param([string[]]$Names)
    if (@($Names).Count -eq 0) { throw 'At least one service must be selected.' }
    $lookup = @{}
    foreach ($name in $Names) {
        if ([string]::IsNullOrWhiteSpace($name)) { throw 'Service name cannot be empty.' }
        $lookup[$name.Trim()] = $true
    }
    if ($lookup.ContainsKey('All')) {
        if ($lookup.Count -ne 1) { throw 'Use All alone or specify individual services.' }
        return @($catalog)
    }
    foreach ($name in $lookup.Keys) {
        if (-not @($catalog | Where-Object { $_.Name -eq $name }).Count) {
            throw "Unknown service '$name'. Available: $($catalog.Name -join ', '), All."
        }
    }
    return @($catalog | Where-Object { $lookup.ContainsKey($_.Name) })
}

function Show-Menu {
    param([hashtable]$Selection, [string]$SelectedChannel, [bool]$IsDryRun)
    Clear-Host
    Write-Host 'RUSTSERVER - Release Publisher' -ForegroundColor Cyan
    Write-Host "Workspace: $RepositoriesRoot"
    Write-Host ''
    for ($i = 0; $i -lt $catalog.Count; $i++) {
        $service = $catalog[$i]
        $mark = if ($Selection.ContainsKey($service.Name)) { 'x' } else { ' ' }
        Write-Host ("{0}. [{1}] {2}" -f ($i + 1), $mark, $service.Name)
    }
    Write-Host ''
    Write-Host 'A - Select all    C - Clear'
    Write-Host "H - Channel: $SelectedChannel"
    Write-Host ("D - Dry run: {0}" -f $(if ($IsDryRun) { 'ON (no GitHub Release)' } else { 'OFF (publish)' })) -ForegroundColor $(if ($IsDryRun) { 'Yellow' } else { 'Red' })
    Write-Host 'P - Preview commands    K - Copy commands'
    Write-Host 'R - Run selected        0 - Exit'
    Write-Host ''
}

try {
    if ($PSBoundParameters.ContainsKey('Services')) {
        $chosen = @(Resolve-ServiceSelection -Names $Services)
        $isDryRun = -not $Publish.IsPresent
        if ($PlanOnly) {
            Write-Host (Show-PublishPlan -ChosenServices $chosen -SelectedChannel $Channel -IsDryRun $isDryRun)
            exit 0
        }
        exit (Invoke-PublishBatch -ChosenServices $chosen -SelectedChannel $Channel -IsDryRun $isDryRun)
    }
    if ($PlanOnly -or $Publish -or $DryRun) {
        throw 'For non-interactive options, also specify -Services (e.g. -Services Control,Web).'
    }

    $selection = @{}
    $selectedChannel = $Channel
    $isDryRun = $true
    while ($true) {
        Show-Menu -Selection $selection -SelectedChannel $selectedChannel -IsDryRun $isDryRun
        $action = (Read-Host 'Select').Trim().ToUpperInvariant()
        if ($action -eq '0') { exit 0 }
        if ($action -match '^[1-9]$') {
            $service = $catalog[[int]$action - 1]
            if ($selection.ContainsKey($service.Name)) { $selection.Remove($service.Name) }
            else { $selection[$service.Name] = $true }
            continue
        }
        switch ($action) {
            'A' { foreach ($service in $catalog) { $selection[$service.Name] = $true } }
            'C' { $selection.Clear() }
            'H' { $selectedChannel = if ($selectedChannel -eq 'Development') { 'Production' } else { 'Development' } }
            'D' { $isDryRun = -not $isDryRun }
            { $_ -in @('P', 'K', 'R') } {
                $chosen = @($catalog | Where-Object { $selection.ContainsKey($_.Name) })
                if ($chosen.Count -eq 0) {
                    Write-Host 'Select at least one service.' -ForegroundColor Yellow
                    [void](Read-Host 'Press Enter')
                    break
                }
                if ($action -eq 'P' -or $action -eq 'K') {
                    $commands = Show-PublishPlan -ChosenServices $chosen -SelectedChannel $selectedChannel -IsDryRun $isDryRun
                    Write-Host $commands
                    if ($action -eq 'K') {
                        if (Get-Command Set-Clipboard -ErrorAction SilentlyContinue) {
                            Set-Clipboard -Value $commands
                            Write-Host 'Commands copied to clipboard.' -ForegroundColor Green
                        }
                        else { Write-Host 'Clipboard is unavailable.' -ForegroundColor Yellow }
                    }
                    [void](Read-Host 'Press Enter')
                    break
                }
                Write-Host ("Selected: {0}" -f ($chosen.Name -join ', '))
                Write-Host ("Channel: {0}; Dry run: {1}" -f $selectedChannel, $isDryRun)
                if ((Read-Host 'Type YES to start') -cne 'YES') { break }
                $exitCode = Invoke-PublishBatch -ChosenServices $chosen -SelectedChannel $selectedChannel -IsDryRun $isDryRun
                [void](Read-Host 'Press Enter to return to menu')
                if ($exitCode -ne 0) { Write-Host 'Batch stopped after failure.' -ForegroundColor Red }
            }
            default {
                Write-Host 'Unknown action.' -ForegroundColor Yellow
                [void](Read-Host 'Press Enter')
            }
        }
    }
}
catch {
    Write-Host "Publisher error: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
