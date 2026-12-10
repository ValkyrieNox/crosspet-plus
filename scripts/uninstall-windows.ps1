# SPDX-License-Identifier: AGPL-3.0-only
# Remove both integrations before delegating native resource removal.
param([switch]$Interactive, [string]$Target, [switch]$CleanupOnly)
$ErrorActionPreference='Stop'
try {
  if (Get-Process -Name 'CrossPet','CrossPet Plus','Clawd on Desk' -ErrorAction SilentlyContinue) {
    throw 'Quit CrossPet / CrossPet Plus / Clawd on Desk from their tray menus first.'
  }
  if ($Target -and -not $CleanupOnly) { throw 'Use Windows Settings to uninstall a custom installation.' }
  $root=if ($Target) { [IO.Path]::GetFullPath($Target) } else { Join-Path $env:LOCALAPPDATA 'Programs\CrossPet' }
  $runtime=Join-Path $root 'runtime\CrossPet Plus.exe'
  $cleanup=Join-Path $root 'runtime\resources\app.asar.unpacked\hooks\cleanup-integrations.js'
  if ((Test-Path -LiteralPath $runtime) -and (Test-Path -LiteralPath $cleanup)) {
    $previous=$env:ELECTRON_RUN_AS_NODE
    try {
      $env:ELECTRON_RUN_AS_NODE='1'
      & $runtime $cleanup --apply
      if ($LASTEXITCODE -ne 0) { throw 'Backend integration cleanup failed; installation retained.' }
    } finally {
      if ($null -eq $previous) { Remove-Item Env:ELECTRON_RUN_AS_NODE -ErrorAction SilentlyContinue }
      else { $env:ELECTRON_RUN_AS_NODE=$previous }
    }
  }
  $nativeUninstall=Join-Path $PSScriptRoot 'uninstall-upstream.ps1'
  if (-not (Test-Path -LiteralPath $nativeUninstall)) { throw 'Missing native uninstaller.' }
  $text=[IO.File]::ReadAllText($nativeUninstall)
  & ([scriptblock]::Create($text)) -Interactive:$Interactive -Target $Target -CleanupOnly:$CleanupOnly
} catch {
  Write-Error $_
  exit 1
}
