# Builds the packages to send to testers, in dist\:
#   PMWT-<version>-Setup.exe     self-extracting installer (made with Windows' own IExpress)
#   PMWT-<version>-win-x64.zip   the same files to run from a folder ("portable")
#   PMWT-Manual.pdf              the manual, printed from docs\manual with Microsoft Edge
# Usage (from anywhere):  powershell -ExecutionPolicy Bypass -File tools\package\build-package.ps1 [-SkipPublish]
param([switch]$SkipPublish)
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$here = $PSScriptRoot
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$dist = Join-Path $root 'dist'
$files = Join-Path $dist 'files'
"PMWT $version"

if (-not $SkipPublish) {
    if (Get-Process PMWT -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$root\publish\*" }) {
        throw 'The published PMWT.exe is running; close it first.'
    }
    # A fresh folder: publishing over an earlier one can leave out files it considers up to date.
    # Its contents rather than the folder itself: a folder open in File Explorer or a terminal cannot be removed.
    if (Test-Path (Join-Path $root 'publish')) { Get-ChildItem (Join-Path $root 'publish') -Force | Remove-Item -Recurse -Force }
    dotnet publish (Join-Path $root 'src\TickScope.Desktop') -c Release -r win-x64 --self-contained `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o (Join-Path $root 'publish') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
}

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory $files | Out-Null

# Manual: print the HTML page to PDF with Edge (installed with Windows).
$edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw 'Microsoft Edge was not found; it is needed to print the manual.' }
$manualHtml = Join-Path $root 'docs\manual\PMWT-Manual.html'
$manualPdf = Join-Path $files 'PMWT-Manual.pdf'
$profileDir = Join-Path $env:TEMP "pmwt-edge-$PID"
& $edge --headless=new --disable-gpu --no-pdf-header-footer --user-data-dir="$profileDir" `
    --print-to-pdf="$manualPdf" ([Uri]$manualHtml).AbsoluteUri | Out-Null
for ($i = 0; $i -lt 60 -and -not (Test-Path $manualPdf); $i++) { Start-Sleep -Milliseconds 500 }
if (-not (Test-Path $manualPdf)) { throw 'Printing the manual failed.' }
Remove-Item $profileDir -Recurse -Force -ErrorAction SilentlyContinue

Copy-Item (Join-Path $root 'publish\PMWT.exe'), (Join-Path $root 'publish\QuestPDF.Fonts.Lato.br'), (Join-Path $root 'LICENSE.md') $files
Copy-Item (Join-Path $here 'install.cmd'), (Join-Path $here 'install.ps1'), (Join-Path $here 'uninstall.cmd') $files
Set-Content (Join-Path $files 'version.txt') $version -NoNewline -Encoding ascii
(Get-Content (Join-Path $here 'README.txt') -Raw).Replace('{VERSION}', $version) |
    Set-Content (Join-Path $files 'README.txt') -NoNewline -Encoding ascii

# Zip: the program, manual and read-me (the install scripts are only for the setup).
$zip = Join-Path $dist "PMWT-$version-win-x64.zip"
$zipDir = Join-Path $dist "PMWT-$version"
New-Item -ItemType Directory $zipDir | Out-Null
Copy-Item (Join-Path $files 'PMWT.exe'), (Join-Path $files 'QuestPDF.Fonts.Lato.br'), $manualPdf, (Join-Path $files 'README.txt'), (Join-Path $files 'LICENSE.md') $zipDir
Compress-Archive -Path $zipDir -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $zipDir -Recurse -Force

# Self-extracting setup: IExpress unpacks the files to a temporary folder and runs install.cmd there.
# The quiet commands are what it runs instead when started with /Q (a silent install), so they must be set too.
# The script is named on its own: wrapped in "cmd /c" it would run outside the folder it was unpacked to.
# Its window must not be hidden (ShowInstallProgramWindow=1): Windows passes that on to the first window the
# script opens, which would hide the setup form. install.cmd hides the console itself.
$setup = Join-Path $dist "PMWT-$version-Setup.exe"
$packaged = 'PMWT.exe', 'QuestPDF.Fonts.Lato.br', 'PMWT-Manual.pdf', 'install.cmd', 'install.ps1', 'uninstall.cmd', 'version.txt', 'LICENSE.md'
$sed = @"
[Version]
Class=IEXPRESS
SEDVersion=3
[Options]
PackagePurpose=InstallApp
ShowInstallProgramWindow=0
HideExtractAnimation=0
UseLongFileName=1
InsideCompressed=0
CAB_FixedSize=0
CAB_ResvCodeSigning=0
RebootMode=N
InstallPrompt=%InstallPrompt%
DisplayLicense=%DisplayLicense%
FinishMessage=%FinishMessage%
TargetName=%TargetName%
FriendlyName=%FriendlyName%
AppLaunched=%AppLaunched%
PostInstallCmd=%PostInstallCmd%
AdminQuietInstCmd=%AdminQuietInstCmd%
UserQuietInstCmd=%UserQuietInstCmd%
SourceFiles=SourceFiles
[Strings]
InstallPrompt=
DisplayLicense=
FinishMessage=
TargetName=$setup
FriendlyName=PMWT $version setup
AppLaunched=install.cmd
PostInstallCmd=<None>
AdminQuietInstCmd=install.cmd
UserQuietInstCmd=install.cmd
$(($packaged | ForEach-Object -Begin { $n = 0 } -Process { "FILE$n=`"$_`""; $n++ }) -join "`r`n")
[SourceFiles]
SourceFiles0=$files\
[SourceFiles0]
$(($packaged | ForEach-Object -Begin { $n = 0 } -Process { "%FILE$n%="; $n++ }) -join "`r`n")
"@
$sedPath = Join-Path $dist 'setup.sed'
Set-Content $sedPath $sed -Encoding ascii
& "$env:SystemRoot\System32\iexpress.exe" /N /Q $sedPath | Out-Null
for ($i = 0; $i -lt 600 -and -not (Test-Path $setup); $i++) { Start-Sleep -Milliseconds 500 }
if (-not (Test-Path $setup)) { throw 'IExpress did not produce the setup.' }
# IExpress keeps writing for a moment after the file appears: wait until its size settles.
do { $size = (Get-Item $setup).Length; Start-Sleep -Seconds 2 } while ((Get-Item $setup).Length -ne $size -or (Get-Process iexpress, makecab -ErrorAction SilentlyContinue))
Remove-Item $sedPath

Copy-Item $manualPdf $dist
Get-ChildItem $dist -File | ForEach-Object { '{0,-36} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) }
