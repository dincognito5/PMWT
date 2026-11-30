# Installs PMWT for the current Windows account. Run (hidden) by install.cmd from the folder the
# self-extracting setup unpacked to. Shows a small setup window: install folder, desktop shortcut, start when done.
# For testing: PMWT_INSTALL_DIR installs there without the window, PMWT_SHORTCUT_DIR redirects the
# shortcuts, PMWT_REGISTRY_KEY the Apps entry (PMWT_LEGACY_REGISTRY_KEY the old TickScope one); PMWT_NO_REGISTRY /
# PMWT_NO_LAUNCH skip them.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Namespace PMWTSetup -Name Native -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
[PMWTSetup.Native]::SetProcessDPIAware() | Out-Null
[System.Windows.Forms.Application]::EnableVisualStyles()

$src = $PSScriptRoot
$version = (Get-Content (Join-Path $src 'version.txt') -Raw).Trim()
$files = 'PMWT.exe', 'QuestPDF.Fonts.Lato.br', 'PMWT-Manual.pdf', 'uninstall.cmd', 'version.txt', 'LICENSE.md'
$title = "PMWT $version setup"
$key = if ($env:PMWT_REGISTRY_KEY) { $env:PMWT_REGISTRY_KEY } else { 'HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\PMWT' }
$psKey = 'Registry::' + ($key -replace '^HKCU\\', 'HKEY_CURRENT_USER\')
$menu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
$desktop = [Environment]::GetFolderPath('Desktop')
if ($env:PMWT_SHORTCUT_DIR) { $menu = $desktop = $env:PMWT_SHORTCUT_DIR }

$previous = (Get-ItemProperty $psKey -ErrorAction SilentlyContinue).InstallLocation
# Up to 1.10 the app was called TickScope, installed under its own name: it is replaced (program files, shortcuts and
# Apps entry; never the user's data, which PMWT moves to its own folder when it first starts).
$legacyKey = if ($env:PMWT_LEGACY_REGISTRY_KEY) { $env:PMWT_LEGACY_REGISTRY_KEY } else { 'HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\TickScope' }
$psLegacyKey = 'Registry::' + ($legacyKey -replace '^HKCU\\', 'HKEY_CURRENT_USER\')
$legacy = (Get-ItemProperty $psLegacyKey -ErrorAction SilentlyContinue).InstallLocation
$legacyFiles = 'TickScope.exe', 'QuestPDF.Fonts.Lato.br', 'TickScope-Manual.pdf', 'uninstall.cmd', 'version.txt', 'LICENSE.md'
$defaultDir = if ($previous) { $previous }
    elseif ($legacy -and (Split-Path $legacy -Leaf) -ieq 'TickScope') { Join-Path (Split-Path $legacy -Parent) 'PMWT' }
    elseif ($legacy) { $legacy }
    else { Join-Path $env:LOCALAPPDATA 'Programs\PMWT' }

function Show-Message([string]$text, [string]$icon = 'Information', [string]$buttons = 'OK') {
    [System.Windows.Forms.MessageBox]::Show($text, $title, $buttons, $icon)
}

# A folder the user can write to (Program Files needs administrator rights).
function Test-Writable([string]$dir) {
    try {
        New-Item -ItemType Directory -Force $dir | Out-Null
        $probe = Join-Path $dir ".pmwt-setup-$PID"
        Set-Content $probe 'x'
        Remove-Item $probe
        return $true
    } catch { return $false }
}

# ------------------------------------------------------------------ setup window
function Show-SetupWindow {
    # Fonts scale with the display by themselves; sizes in pixels need scaling too.
    $g = [System.Drawing.Graphics]::FromHwnd([IntPtr]::Zero); $script:scale = $g.DpiX / 96; $g.Dispose()
    function Px([double]$v) { [int]($v * $script:scale) }
    $form = New-Object System.Windows.Forms.Form -Property @{
        Text = $title; FormBorderStyle = 'FixedDialog'; MaximizeBox = $false; MinimizeBox = $false
        StartPosition = 'CenterScreen'; AutoSize = $true; AutoSizeMode = 'GrowAndShrink'
        AutoScaleMode = 'None'; Font = New-Object System.Drawing.Font('Segoe UI', 9.5)
    }
    $form.Padding = New-Object System.Windows.Forms.Padding((Px 16), (Px 12), (Px 16), (Px 12))
    $layout = New-Object System.Windows.Forms.TableLayoutPanel -Property @{ ColumnCount = 2; AutoSize = $true; Dock = 'Fill' }
    $form.Controls.Add($layout)

    $heading = New-Object System.Windows.Forms.Label -Property @{
        Text = "PMWT $version — watch timegrapher"; AutoSize = $true; Margin = '0,0,0,10'
        Font = New-Object System.Drawing.Font('Segoe UI', 12, [System.Drawing.FontStyle]::Bold)
    }
    $layout.Controls.Add($heading, 0, 0); $layout.SetColumnSpan($heading, 2)

    $label = New-Object System.Windows.Forms.Label -Property @{ Text = 'Install to:'; AutoSize = $true; Margin = '0,0,0,4' }
    $layout.Controls.Add($label, 0, 1); $layout.SetColumnSpan($label, 2)
    $folder = New-Object System.Windows.Forms.TextBox -Property @{ Text = $defaultDir; Width = (Px 560); Margin = '0,0,6,0' }
    $layout.Controls.Add($folder, 0, 2)
    $browse = New-Object System.Windows.Forms.Button -Property @{ Text = 'Browse…'; AutoSize = $true; Margin = '0,0,0,0' }
    $layout.Controls.Add($browse, 1, 2)
    $browse.Add_Click({
        $dialog = New-Object System.Windows.Forms.FolderBrowserDialog -Property @{
            Description = 'Choose where to install PMWT. A PMWT folder is created inside the folder you choose.'
            ShowNewFolderButton = $true
        }
        $start = $folder.Text
        while ($start -and -not (Test-Path $start)) { $start = Split-Path $start -Parent }
        if ($start) { $dialog.SelectedPath = $start }
        if ($dialog.ShowDialog($form) -eq 'OK') {
            $chosen = $dialog.SelectedPath
            $folder.Text = if ((Split-Path $chosen -Leaf) -ieq 'PMWT') { $chosen } else { Join-Path $chosen 'PMWT' }
        }
    })

    $shortcut = New-Object System.Windows.Forms.CheckBox -Property @{ Text = 'Create a desktop shortcut'; Checked = $true; AutoSize = $true; Margin = '0,12,0,0' }
    $layout.Controls.Add($shortcut, 0, 3); $layout.SetColumnSpan($shortcut, 2)
    $launch = New-Object System.Windows.Forms.CheckBox -Property @{ Text = 'Start PMWT when done'; Checked = $true; AutoSize = $true; Margin = '0,4,0,0' }
    $layout.Controls.Add($launch, 0, 4); $layout.SetColumnSpan($launch, 2)

    $note = New-Object System.Windows.Forms.Label -Property @{
        AutoSize = $true; MaximumSize = (New-Object System.Drawing.Size((Px 650), 0)); Margin = '0,12,0,0'; ForeColor = [System.Drawing.Color]::DimGray
        Text = "Installs for your Windows account only. A Start menu entry is always added. Your watches and measurements are " +
               "kept separately (in %LOCALAPPDATA%\PMWT; an earlier TickScope's are moved there when PMWT first starts) and " +
               "are not touched by installing or uninstalling."
    }
    $layout.Controls.Add($note, 0, 5); $layout.SetColumnSpan($note, 2)

    $buttons = New-Object System.Windows.Forms.FlowLayoutPanel -Property @{ FlowDirection = 'RightToLeft'; AutoSize = $true; Dock = 'Fill'; Margin = '0,14,0,0' }
    $cancel = New-Object System.Windows.Forms.Button -Property @{ Text = 'Cancel'; AutoSize = $true; DialogResult = 'Cancel' }
    $install = New-Object System.Windows.Forms.Button -Property @{ Text = 'Install'; AutoSize = $true; DialogResult = 'OK' }
    $buttons.Controls.Add($cancel); $buttons.Controls.Add($install)
    $layout.Controls.Add($buttons, 0, 6); $layout.SetColumnSpan($buttons, 2)
    $form.AcceptButton = $install; $form.CancelButton = $cancel

    while ($true) {
        if ($form.ShowDialog() -ne 'OK') { return $null }
        $dir = $folder.Text.Trim().Trim('"')
        if (-not $dir -or -not [IO.Path]::IsPathRooted($dir)) {
            Show-Message 'Enter a full folder path, for example C:\Programs\PMWT, or use Browse.' 'Warning' | Out-Null
            continue
        }
        $dir = [IO.Path]::GetFullPath($dir)
        if (-not (Test-Writable $dir)) {
            Show-Message ("PMWT can't write to:`n$dir`n`nChoose a folder you have permission to write to (for example in your user folder " +
                "or on another drive), or run the setup as administrator to install under Program Files.") 'Warning' | Out-Null
            continue
        }
        return [pscustomobject]@{ Dir = $dir; Desktop = $shortcut.Checked; Launch = $launch.Checked }
    }
}

if ($env:PMWT_INSTALL_DIR) {
    $choice = [pscustomobject]@{ Dir = [IO.Path]::GetFullPath($env:PMWT_INSTALL_DIR); Desktop = $true; Launch = -not $env:PMWT_NO_LAUNCH }
    New-Item -ItemType Directory -Force $choice.Dir | Out-Null
} else {
    $choice = Show-SetupWindow
    if (-not $choice) { exit 1 }
}
$dest = $choice.Dir

# ------------------------------------------------------------------ install
while (Get-Process PMWT, TickScope -ErrorAction SilentlyContinue) {
    if ((Show-Message 'PMWT (or TickScope, as it was called before) is running. Close it, then click Retry.' 'Warning' 'RetryCancel') -ne 'Retry') { exit 1 }
}

try {
    foreach ($f in $files) { Copy-Item (Join-Path $src $f) $dest -Force }

    $shell = New-Object -ComObject WScript.Shell
    function New-Shortcut([string]$path, [string]$target) {
        $s = $shell.CreateShortcut($path)
        $s.TargetPath = $target
        $s.WorkingDirectory = $dest
        $s.Save()
    }
    $exe = Join-Path $dest 'PMWT.exe'
    New-Shortcut (Join-Path $menu 'PMWT.lnk') $exe
    New-Shortcut (Join-Path $menu 'PMWT Manual.lnk') (Join-Path $dest 'PMWT-Manual.pdf')
    $desktopLink = Join-Path $desktop 'PMWT.lnk'
    if ($choice.Desktop) { New-Shortcut $desktopLink $exe }
    elseif ($desktop -ne $menu -and (Test-Path $desktopLink)) { Remove-Item $desktopLink }

    if (-not $env:PMWT_NO_REGISTRY) {
        New-Item $psKey -Force | Out-Null
        $values = @{
            DisplayName = 'PMWT'; DisplayVersion = $version; Publisher = 'PMWT'; DisplayIcon = $exe
            InstallLocation = $dest; UninstallString = "cmd.exe /c `"`"$(Join-Path $dest 'uninstall.cmd')`"`""
        }
        foreach ($v in $values.GetEnumerator()) { Set-ItemProperty $psKey $v.Key $v.Value }
        foreach ($v in @{ NoModify = 1; NoRepair = 1; EstimatedSize = [int]((Get-Item $exe).Length / 1KB) }.GetEnumerator()) {
            New-ItemProperty $psKey $v.Key -Value $v.Value -PropertyType DWord -Force | Out-Null
        }
    }

    # Installed somewhere else before: remove the old copy's program files (only ours; the folder only if empty).
    if ($previous -and (Test-Path $previous) -and ([IO.Path]::GetFullPath($previous).TrimEnd('\') -ine $dest.TrimEnd('\'))) {
        foreach ($f in $files) { Remove-Item (Join-Path $previous $f) -Force -ErrorAction SilentlyContinue }
        if (-not (Get-ChildItem $previous -Force -ErrorAction SilentlyContinue)) { Remove-Item $previous -ErrorAction SilentlyContinue }
    }

    # TickScope installed before the rename: remove its program files (only those PMWT did not just put there),
    # shortcuts and Apps entry.
    if ($legacy -and (Test-Path $legacy)) {
        $sameFolder = [IO.Path]::GetFullPath($legacy).TrimEnd('\') -ieq $dest.TrimEnd('\')
        foreach ($f in $legacyFiles) {
            if (-not ($sameFolder -and $files -contains $f)) { Remove-Item (Join-Path $legacy $f) -Force -ErrorAction SilentlyContinue }
        }
        if (-not $sameFolder -and -not (Get-ChildItem $legacy -Force -ErrorAction SilentlyContinue)) { Remove-Item $legacy -ErrorAction SilentlyContinue }
    }
    if ($legacy -or (Test-Path (Join-Path $menu 'TickScope.lnk'))) {
        foreach ($link in (Join-Path $menu 'TickScope.lnk'), (Join-Path $menu 'TickScope Manual.lnk'), (Join-Path $desktop 'TickScope.lnk')) {
            Remove-Item $link -Force -ErrorAction SilentlyContinue
        }
    }
    if ($legacy -and -not $env:PMWT_NO_REGISTRY) { Remove-Item $psLegacyKey -Force -ErrorAction SilentlyContinue }
} catch {
    Show-Message "Installation failed:`n$($_.Exception.Message)`n`nYou can run the setup again, or use the zip version of PMWT." 'Error' | Out-Null
    exit 1
}

if ($env:PMWT_INSTALL_DIR) { exit 0 }
if ($choice.Launch) { Start-Process (Join-Path $dest 'PMWT.exe') -WorkingDirectory $dest }
else { Show-Message "PMWT $version is installed in:`n$dest`n`nIt is in the Start menu$(if ($choice.Desktop) { ' and on the desktop' })." | Out-Null }
exit 0
