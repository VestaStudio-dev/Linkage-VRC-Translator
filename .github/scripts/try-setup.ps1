# Installs a packed setup into an empty folder, compares every file with the zip, and uninstalls it again.
# Touches no shortcuts, no registry and no installed copy. -Start also opens the program, which makes its data folder,
# so leave that out on a PC where somebody uses the program.
param([Parameter(Mandatory)][string]$Dist, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Work, [switch]$Signed, [switch]$Start)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Dist = (Resolve-Path $Dist).Path
$setup = Join-Path $Dist 'Linkage-VRC-Translator-Setup.exe'
if (Test-Path $Work) { throw "$Work is already there. Name a new folder." }
$app = Join-Path $Work 'app'

function Test-Program($path, $mustBeSigned) {
    $info = (Get-Item $path).VersionInfo
    if ($info.ProductName -ne 'Linkage VRC Translator' -or $info.ProductVersion -ne $Version) { throw "$path says it is $($info.ProductName) $($info.ProductVersion)" }
    $signature = Get-AuthenticodeSignature $path
    $signer = if ($signature.SignerCertificate) { $signature.SignerCertificate.Subject } else { 'nobody' }
    "$(Split-Path $path -Leaf): $($info.ProductVersion), signed by $signer ($($signature.Status))"
    if (-not $mustBeSigned) { return }
    if ($null -eq $signature.SignerCertificate -or $signature.Status -in 'NotSigned', 'HashMismatch') { throw "$path has no intact signature." }
    if ($signature.Status -ne 'Valid') { "::warning::Windows does not trust the signature of $(Split-Path $path -Leaf): $($signature.StatusMessage)" }
}

function Invoke-Quietly($file, [string[]]$arguments) {
    $process = Start-Process $file -ArgumentList $arguments -PassThru
    # Without this, the exit code is lost.
    $null = $process.Handle
    if (-not $process.WaitForExit(180000)) { $process.Kill(); throw "$file does not end." }
    if ($process.ExitCode) { throw "$file ended with $($process.ExitCode)." }
}

$latest = Get-Content (Join-Path $Dist 'latest.json') -Raw | ConvertFrom-Json
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
if ($latest.version -ne $Version -or $latest.size -ne (Get-Item $setup).Length -or $latest.sha256 -ne $hash) { throw 'latest.json does not fit the setup.' }

Test-Program $setup $Signed
Invoke-Quietly $setup '/S', '/NOSHORTCUTS', '/NOREGISTRY', "/D=$app"
Test-Program (Join-Path $app 'VrcTranslator.exe') $Signed
Test-Program (Join-Path $app 'uninstall.exe') $Signed

$zip = Join-Path $Work 'zip'
[IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $Dist 'Linkage-VRC-Translator-win-x64.zip'), $zip)
$files = @(Get-ChildItem $zip -Recurse -File)
foreach ($file in $files) {
    $installed = Join-Path $app $file.FullName.Substring($zip.Length + 1)
    if ((Get-FileHash $installed).Hash -ne (Get-FileHash $file.FullName).Hash) { throw "$installed is not the same as in the zip." }
}
"$($files.Count) files are installed as they are in the zip."

if ($Start) {
    $program = Start-Process (Join-Path $app 'VrcTranslator.exe') -PassThru
    $until = (Get-Date).AddSeconds(90)
    while (-not $program.HasExited -and $program.MainWindowHandle -eq 0 -and (Get-Date) -lt $until) { Start-Sleep -Milliseconds 500; $program.Refresh() }
    if ($program.HasExited) { throw "The program ended by itself with $($program.ExitCode)." }
    if ($program.MainWindowHandle -eq 0) { $program.Kill(); throw 'The program shows no window.' }
    "The program opens: $($program.MainWindowTitle)"
    $program.Kill()
    $program.WaitForExit()
}

Invoke-Quietly (Join-Path $app 'uninstall.exe') '/S', '/NOSHORTCUTS', '/NOREGISTRY'
# The uninstaller removes itself a moment after it has ended.
for ($i = 0; $i -lt 60 -and (Test-Path $app); $i++) { Start-Sleep -Milliseconds 500 }
if (Test-Path $app) { throw "Left behind: $((Get-ChildItem $app -Recurse -Name) -join ', ')" }
'Uninstalled without leaving anything behind.'
