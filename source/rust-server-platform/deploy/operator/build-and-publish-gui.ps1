[CmdletBinding()]
param([string]$RepositoriesRoot)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()

if ([string]::IsNullOrWhiteSpace($RepositoriesRoot)) {
    $RepositoriesRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
} else {
    $RepositoriesRoot = [IO.Path]::GetFullPath($RepositoriesRoot)
}

# One service at a time. Existing per-service publish profiles own all release checks.
$script:services = @(
    [pscustomobject]@{ Name='Control';       Repo='RustServer.Control';       Project='src/RustServer.Control.Launcher/RustServer.Control.Launcher.csproj' }
    [pscustomobject]@{ Name='Plugins';       Repo='RustServer.Plugins';       Project='src/RustServer.Plugins.Launcher/RustServer.Plugins.Launcher.csproj' }
    [pscustomobject]@{ Name='Web';           Repo='RustServer.Web';           Project=$null }
    [pscustomobject]@{ Name='Snapshots';     Repo='RustServer.Snapshots';     Project='src/RustServer.Snapshots.Launcher/RustServer.Snapshots.Launcher.csproj' }
    [pscustomobject]@{ Name='Versions';      Repo='RustServer.Versions';      Project='src/RustServer.Versions.Launcher/RustServer.Versions.Launcher.csproj' }
    [pscustomobject]@{ Name='Rcon';          Repo='RustServer.Rcon';          Project='src/RustServer.Rcon.Launcher/RustServer.Rcon.Launcher.csproj' }
    [pscustomobject]@{ Name='PluginCatalog'; Repo='RustServer.PluginCatalog'; Project='src/RustServer.PluginCatalog.Launcher/RustServer.PluginCatalog.Launcher.csproj' }
    [pscustomobject]@{ Name='Auth';          Repo='RustServer.Auth';          Project='RustServer.Auth.Launcher/RustServer.Auth.Launcher.csproj' }
    [pscustomobject]@{ Name='Updater';       Repo='RustServer.Updater';       Project='src/RustServer.Updater.Launcher/RustServer.Updater.Launcher.csproj' }
)
$script:busy = $false
$script:process = $null
$script:stdoutReader = $null
$script:stderrReader = $null
$script:logPath = $null
$script:stdoutPath = $null
$script:stderrPath = $null
$script:exitTicks = 0
$script:logReadFailed = $false
$script:utf8 = [Text.UTF8Encoding]::new($false)

function Add-Log {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return }
    $script:log.AppendText($Text)
    if ($script:log.TextLength -gt 400000) {
        $script:log.Select(0, 100000)
        $script:log.SelectedText = ''
    }
    $script:log.SelectionStart = $script:log.TextLength
    $script:log.ScrollToCaret()
    if ($script:logPath) { [IO.File]::AppendAllText($script:logPath, $Text, $script:utf8) }
}
function Set-Status {
    param([string]$Text, [Drawing.Color]$Color)
    $script:status.Text = $Text
    $script:status.ForeColor = $Color
}
function Set-Busy {
    param([bool]$Value)
    $script:busy = $Value
    $script:serviceList.Enabled = -not $Value
    $hasSelection = $script:serviceList.SelectedIndex -ge 0
    foreach ($button in @($script:dry, $script:development, $script:production)) { $button.Enabled = (-not $Value) -and $hasSelection }
}
function Open-Reader {
    param([string]$Path)
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    return [IO.StreamReader]::new($stream, [Text.Encoding]::UTF8, $true)
}
function Pump-Logs {
    if ($script:stdoutReader) {
        $value = $script:stdoutReader.ReadToEnd()
        if ($value.Length -gt 0) { Add-Log $value }
    }
    if ($script:stderrReader) {
        $value = $script:stderrReader.ReadToEnd()
        if ($value.Length -gt 0) { Add-Log $value }
    }
}
function Close-Readers {
    if ($script:stdoutReader) { $script:stdoutReader.Dispose(); $script:stdoutReader = $null }
    if ($script:stderrReader) { $script:stderrReader.Dispose(); $script:stderrReader = $null }
}
function Get-PublishCommand {
    param($Service, [string]$Channel, [bool]$IsDryRun)
    $folder = Join-Path $RepositoriesRoot $Service.Repo
    if (-not (Test-Path -LiteralPath $folder -PathType Container)) { throw "Missing repository: $folder" }
    if ($Service.Name -eq 'Web') {
        $entry = Join-Path $folder 'scripts\publish.ps1'
        $exe = 'powershell.exe'
        $argsText = '-NoProfile -ExecutionPolicy Bypass -File "{0}" -Channel {1}' -f $entry, $Channel
        if ($IsDryRun) { $argsText += ' -DryRun' }
    } else {
        $entry = Join-Path $folder $Service.Project
        $exe = 'dotnet.exe'
        $argsText = 'publish "{0}" -p:PublishProfile={1}' -f $entry, $Channel
        if ($IsDryRun) { $argsText += ' -p:GitHubReleaseDryRun=true' }
    }
    if (-not (Test-Path -LiteralPath $entry -PathType Leaf)) { throw "Missing publisher entry point: $entry" }
    $command = Get-Command $exe -CommandType Application -ErrorAction Stop | Select-Object -First 1
    return [pscustomobject]@{ Folder=$folder; Executable=$command.Source; Arguments=$argsText }
}
function Finish-Publish {
    param([int]$ExitCode)
    $script:timer.Stop()
    Pump-Logs
    Close-Readers
    if ($script:process) { $script:process.Dispose(); $script:process = $null }
    if (-not $script:logReadFailed) {
        foreach ($temporaryPath in @($script:stdoutPath, $script:stderrPath)) {
            if ($temporaryPath) { Remove-Item -LiteralPath $temporaryPath -Force -ErrorAction SilentlyContinue }
        }
    }
    $script:stdoutPath = $null
    $script:stderrPath = $null
    Set-Busy $false
    $script:exitTicks = 0
    if ($ExitCode -eq 0) {
        Set-Status 'SUCCESS' ([Drawing.Color]::ForestGreen)
        Add-Log ([Environment]::NewLine + '=== SUCCESS ===' + [Environment]::NewLine)
    } else {
        Set-Status ("FAILED - exit code $ExitCode") ([Drawing.Color]::Firebrick)
        Add-Log ([Environment]::NewLine + "=== FAILED (exit code $ExitCode) ===" + [Environment]::NewLine)
    }
    Add-Log ("Saved log: $script:logPath" + [Environment]::NewLine)
}
function Start-Publish {
    param([string]$Channel, [bool]$IsDryRun)
    if ($script:busy -or $script:serviceList.SelectedIndex -lt 0) { return }
    $service = $script:services[$script:serviceList.SelectedIndex]
    $mode = if ($IsDryRun) { 'DryRun' } else { $Channel }
    $script:log.Clear()
    $script:logPath = $null
    $script:logReadFailed = $false
    try {
        $cmd = Get-PublishCommand -Service $service -Channel $Channel -IsDryRun $IsDryRun
        $logsFolder = Join-Path $env:LOCALAPPDATA 'RustServer\publisher-logs'
        [void][IO.Directory]::CreateDirectory($logsFolder)
        $id = '{0}-{1}-{2}-{3}' -f $service.Name,$mode,(Get-Date -Format 'yyyyMMdd-HHmmss'),[Guid]::NewGuid().ToString('N').Substring(0,8)
        $script:logPath = Join-Path $logsFolder ($id + '.log')
        $stdoutPath = Join-Path $logsFolder ($id + '.stdout.tmp')
        $stderrPath = Join-Path $logsFolder ($id + '.stderr.tmp')
        $script:stdoutPath = $stdoutPath
        $script:stderrPath = $stderrPath
        [IO.File]::WriteAllText($script:logPath, '', $script:utf8)
        Add-Log ("$($service.Repo) / $mode" + [Environment]::NewLine)
        Add-Log ("Command: $($cmd.Executable) $($cmd.Arguments)" + [Environment]::NewLine)
        Add-Log ("Folder: $($cmd.Folder)" + [Environment]::NewLine)
        Add-Log ('------------------------------------------------' + [Environment]::NewLine)
        Set-Busy $true
        Set-Status ("RUNNING - $($service.Name) / $mode") ([Drawing.Color]::RoyalBlue)

        # File redirection avoids deadlocks and PowerShell callbacks on worker threads.
        $script:process = Start-Process -FilePath $cmd.Executable -ArgumentList $cmd.Arguments -WorkingDirectory $cmd.Folder -RedirectStandardOutput $stdoutPath -RedirectStandardError $stderrPath -WindowStyle Hidden -PassThru
        $script:stdoutReader = Open-Reader $stdoutPath
        $script:stderrReader = Open-Reader $stderrPath
        $script:exitTicks = 0
        $script:timer.Start()
    } catch {
        $script:timer.Stop()
        Close-Readers
        if ($script:process) {
            # Start-Process succeeded, so publication might already be running.
            # Keep the run locked and poll its exit even if log attachment failed.
            $script:logReadFailed = $true
            Set-Status 'RUNNING - log capture unavailable; check raw output files' ([Drawing.Color]::Firebrick)
            $script:timer.Start()
        } else {
            Set-Busy $false
            Set-Status 'FAILED - cannot start publisher' ([Drawing.Color]::Firebrick)
        }
        Add-Log ("ERROR: $($_.Exception.Message)" + [Environment]::NewLine)
        [void][Windows.Forms.MessageBox]::Show($_.Exception.Message, 'RustServer Publisher', 'OK', 'Error')
    }
}

$form = New-Object Windows.Forms.Form
$form.Text = 'RustServer - Release Publisher'
$form.StartPosition = 'CenterScreen'
$form.Size = [Drawing.Size]::new(1020, 700)
$form.MinimumSize = [Drawing.Size]::new(850, 560)
$form.Font = [Drawing.Font]::new('Segoe UI', 10)
$form.BackColor = [Drawing.Color]::FromArgb(246, 248, 251)

$layout = New-Object Windows.Forms.TableLayoutPanel
$layout.Dock = 'Fill'
$layout.Padding = [Windows.Forms.Padding]::new(16)
$layout.ColumnCount = 1
$layout.RowCount = 4
[void]$layout.RowStyles.Add(([Windows.Forms.RowStyle]::new([Windows.Forms.SizeType]::Absolute, 64)))
[void]$layout.RowStyles.Add(([Windows.Forms.RowStyle]::new([Windows.Forms.SizeType]::Absolute, 206)))
[void]$layout.RowStyles.Add(([Windows.Forms.RowStyle]::new([Windows.Forms.SizeType]::Percent, 100)))
[void]$layout.RowStyles.Add(([Windows.Forms.RowStyle]::new([Windows.Forms.SizeType]::Absolute, 43)))
$form.Controls.Add($layout)

$header = New-Object Windows.Forms.Panel
$header.Dock = 'Fill'
$layout.Controls.Add($header, 0, 0)
$title = New-Object Windows.Forms.Label
$title.Text = 'RUSTSERVER - Release Publisher'
$title.Font = [Drawing.Font]::new('Segoe UI Semibold', 16)
$title.AutoSize = $true
$title.Location = [Drawing.Point]::new(0, 0)
$header.Controls.Add($title)
$pathLabel = New-Object Windows.Forms.Label
$pathLabel.Text = "Workspace: $RepositoriesRoot"
$pathLabel.Font = [Drawing.Font]::new('Segoe UI', 9)
$pathLabel.ForeColor = [Drawing.Color]::DimGray
$pathLabel.AutoSize = $true
$pathLabel.Location = [Drawing.Point]::new(2, 39)
$header.Controls.Add($pathLabel)

$actions = New-Object Windows.Forms.Panel
$actions.Dock = 'Fill'
$actions.BackColor = [Drawing.Color]::White
$layout.Controls.Add($actions, 0, 1)
$script:serviceList = New-Object Windows.Forms.ListBox
$script:serviceList.Location = [Drawing.Point]::new(16, 16)
$script:serviceList.Size = [Drawing.Size]::new(230, 177)
$script:serviceList.IntegralHeight = $false
$script:serviceList.SelectionMode = 'One'
[void]$script:serviceList.Items.AddRange([object[]]@($script:services | ForEach-Object { $_.Name }))
$script:serviceList.SelectedIndex = -1
$actions.Controls.Add($script:serviceList)

$right = New-Object Windows.Forms.Panel
$right.Location = [Drawing.Point]::new(262, 8)
$right.Size = [Drawing.Size]::new(650, 190)
$right.Anchor = 'Top,Bottom,Left,Right'
$actions.Controls.Add($right)
$actions.Add_Resize({ $right.Width = [Math]::Max(465, $actions.ClientSize.Width - 273) })
$choose = New-Object Windows.Forms.Label
$choose.Text = 'Select one service and click the action'
$choose.Font = [Drawing.Font]::new('Segoe UI Semibold', 11)
$choose.AutoSize = $true
$choose.Location = [Drawing.Point]::new(6, 13)
$right.Controls.Add($choose)

function New-ActionButton {
    param([string]$Caption, [int]$X, [Drawing.Color]$Background, [Drawing.Color]$Foreground)
    $button = New-Object Windows.Forms.Button
    $button.Text = $Caption
    $button.Location = [Drawing.Point]::new($X, 59)
    $button.Size = [Drawing.Size]::new(143, 48)
    $button.FlatStyle = 'Flat'
    $button.BackColor = $Background
    $button.ForeColor = $Foreground
    $right.Controls.Add($button)
    return $button
}
$script:dry = New-ActionButton 'Dry Run' 6 ([Drawing.Color]::Gainsboro) ([Drawing.Color]::Black)
$script:development = New-ActionButton 'Development' 158 ([Drawing.Color]::SteelBlue) ([Drawing.Color]::White)
$script:production = New-ActionButton 'Production' 310 ([Drawing.Color]::Firebrick) ([Drawing.Color]::White)
foreach ($button in @($script:dry, $script:development, $script:production)) { $button.Enabled = $false }
$script:serviceList.Add_SelectedIndexChanged({
    if (-not $script:busy) {
        foreach ($button in @($script:dry, $script:development, $script:production)) {
            $button.Enabled = $script:serviceList.SelectedIndex -ge 0
        }
    }
})
$hint = New-Object Windows.Forms.Label
$hint.Text = 'Production confirmation stays inside the existing service publisher.'
$hint.Location = [Drawing.Point]::new(6, 127)
$hint.Size = [Drawing.Size]::new(560, 44)
$hint.ForeColor = [Drawing.Color]::DimGray
$right.Controls.Add($hint)

$script:log = New-Object Windows.Forms.RichTextBox
$script:log.Dock = 'Fill'
$script:log.Margin = [Windows.Forms.Padding]::new(0, 12, 0, 0)
$script:log.ReadOnly = $true
$script:log.WordWrap = $false
$script:log.ScrollBars = 'Both'
$script:log.Font = [Drawing.Font]::new('Consolas', 9.5)
$script:log.BackColor = [Drawing.Color]::FromArgb(23, 30, 41)
$script:log.ForeColor = [Drawing.Color]::FromArgb(224, 231, 239)
$layout.Controls.Add($script:log, 0, 2)

$bottom = New-Object Windows.Forms.Panel
$bottom.Dock = 'Fill'
$layout.Controls.Add($bottom, 0, 3)
$script:status = New-Object Windows.Forms.Label
$script:status.Text = 'READY'
$script:status.ForeColor = [Drawing.Color]::DimGray
$script:status.AutoSize = $true
$script:status.Location = [Drawing.Point]::new(2, 13)
$bottom.Controls.Add($script:status)
$openLog = New-Object Windows.Forms.Button
$openLog.Text = 'Open saved log'
$openLog.Dock = 'Right'
$openLog.Width = 150
$bottom.Controls.Add($openLog)

$script:timer = New-Object Windows.Forms.Timer
$script:timer.Interval = 250
$script:timer.Add_Tick({
    if (-not $script:busy -or -not $script:process) { return }
    try {
        Pump-Logs
        $script:process.Refresh()
        if ($script:process.HasExited) {
            $script:exitTicks++
            if ($script:exitTicks -ge 4) { Finish-Publish -ExitCode $script:process.ExitCode }
        }
    } catch {
        # Do not abandon a live publishing process or enable another publish.
        # The timer continues to poll exit status; keep raw stream files on failure.
        $script:logReadFailed = $true
        Close-Readers
        Set-Status 'RUNNING - log capture unavailable; check raw output files' ([Drawing.Color]::Firebrick)
        [void][Windows.Forms.MessageBox]::Show($_.Exception.Message, 'RustServer Publisher - Log error')
    }
})
$script:dry.Add_Click({ Start-Publish -Channel 'Development' -IsDryRun $true })
$script:development.Add_Click({ Start-Publish -Channel 'Development' -IsDryRun $false })
$script:production.Add_Click({ Start-Publish -Channel 'Production' -IsDryRun $false })
$openLog.Add_Click({
    if ($script:logPath -and (Test-Path -LiteralPath $script:logPath -PathType Leaf)) {
        Start-Process -FilePath 'notepad.exe' -ArgumentList ('"{0}"' -f $script:logPath) | Out-Null
    }
})
$form.Add_FormClosing({
    param($sender, $eventArgs)
    if ($script:busy) {
        $eventArgs.Cancel = $true
        [void][Windows.Forms.MessageBox]::Show('Publishing is still running. Wait for completion.', 'RustServer Publisher')
    }
})
$form.Add_FormClosed({
    $script:timer.Stop()
    Close-Readers
    $script:timer.Dispose()
})
[void]$form.ShowDialog()
