# Runs only in the clean CI user profile. Exercise a real 0.7.2 -> 0.7.3 upgrade.
$ErrorActionPreference = 'Stop'
$app = Join-Path $env:LOCALAPPDATA 'Programs/ComprClip/app'
$data = Join-Path $env:LOCALAPPDATA 'ComprClip'
if (Test-Path $app) { throw 'Upgrade test needs a fresh install directory' }
$old = Join-Path $env:RUNNER_TEMP 'ComprClip-0.7.2.exe'
Invoke-WebRequest 'https://github.com/Infiresu/ComprClip/releases/download/v0.7.2/ComprClip-Setup.exe' -OutFile $old
if ((Get-FileHash $old).Hash -ne '8f95a51098948a75c34123ec51396fbdba09c214adf1e84d22d16f4f4155cdec') { throw 'Previous installer checksum mismatch' }
$zip = Join-Path $env:RUNNER_TEMP 'previous.zip'
$asm = [Reflection.Assembly]::LoadFile($old)
$stream = $asm.GetManifestResourceStream('payload')
if (-not $stream) { throw 'Missing old payload' }
$out = [IO.File]::Create($zip)
try { $stream.CopyTo($out) } finally { $out.Dispose(); $stream.Dispose() }
Expand-Archive $zip $app
Get-ChildItem $app -File -Recurse | ForEach-Object { $_.FullName.Substring($app.Length+1) } | Set-Content (Join-Path $app 'installed.txt') -Encoding utf8
$prefs = Join-Path $data 'settings.ini'
New-Item $data -ItemType Directory -Force | Out-Null
@('Infiresu/ComprClip','False','True','0','22','6','15','0','2','22','6','22','0','True','TestGame') | Set-Content $prefs -Encoding utf8
$beforePrefs = Get-Content $prefs -Raw
$sentinel = Join-Path $data 'upgrade-sentinel.txt'
Set-Content $sentinel 'Keep user data'
$p = Start-Process (Join-Path $app 'ComprClip.exe') -WorkingDirectory $app -PassThru
$installer = $null
try {
  for ($i=0; $i -lt 100; $i++) {
    $p.Refresh()
    if ($p.HasExited) { throw 'Old app exited early' }
    if ($p.MainWindowHandle -ne 0) { break }
    Start-Sleep -Milliseconds 100
  }
  if ($p.MainWindowHandle -eq 0) { throw 'Old app did not open' }
  $installer = Start-Process (Resolve-Path 'ComprClip-Setup.exe').Path -ArgumentList @('/update', $p.Id) -WorkingDirectory $app -PassThru
  Start-Sleep -Seconds 2
  if ($installer.HasExited) { throw 'Installer did not wait for old app' }
  if (-not $p.CloseMainWindow()) { throw 'Cannot close old app' }
  if (-not $p.WaitForExit(15000)) { throw 'Old app did not close' }
  if (-not $installer.WaitForExit(90000)) {
    if (Test-Path (Join-Path $data 'installer.log')) { Get-Content (Join-Path $data 'installer.log') }
    throw 'Upgrade did not finish'
  }
  $version = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $app 'ComprClip.exe')).Version.ToString()
  if ($version -ne '0.7.3.0') { throw "Unexpected installed version: $version" }
  if ((Get-Content $sentinel) -ne 'Keep user data' -or -not (Test-Path (Join-Path $data 'queue.json'))) { throw 'User data lost' }
  if ((Get-ItemProperty 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/ComprClip').DisplayVersion -ne '0.7.3') { throw 'Uninstall registration was not updated' }
  if ((Get-Content $prefs -Raw) -ne $beforePrefs) { throw 'Existing encoder settings changed during upgrade' }
  Write-Host 'Passed: actual v0.7.2 -> v0.7.3 upgrade, inherited old working directory, waiting for old GUI, preserving data'
} finally {
  if (-not $p.HasExited) { $p.Kill() }
  if ($installer -and -not $installer.HasExited) { $installer.Kill() }
  Get-Process ComprClip -ErrorAction SilentlyContinue | ForEach-Object { if ($_.Path -eq (Join-Path $app 'ComprClip.exe')) { $_.CloseMainWindow() | Out-Null } }
}
