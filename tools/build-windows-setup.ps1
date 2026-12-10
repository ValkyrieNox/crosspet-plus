param(
    [string]$Iscc = 'ISCC.exe',
    [string]$Payload = (Join-Path $PSScriptRoot '..\build\windows\CrossPet'),
    [string]$Output = (Join-Path $PSScriptRoot '..\build\windows-setup')
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$payloadDir = (Resolve-Path -LiteralPath $Payload).ProviderPath
$version = [IO.File]::ReadAllText((Join-Path $repo 'VERSION')).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+-plus\.\d+$') { throw 'Unexpected Plus version' }
foreach ($file in 'CrossPet.exe','runtime\CrossPet Plus.exe','python\python.exe','uninstall.ps1','uninstall-upstream.ps1','VERSION') {
    if (-not (Test-Path -LiteralPath (Join-Path $payloadDir $file) -PathType Leaf)) { throw "Missing Plus payload file: $file" }
}
if ([IO.File]::ReadAllText((Join-Path $payloadDir 'VERSION')).Trim() -ne $version) { throw 'Build the current Plus payload first' }

$compiler = Get-Command $Iscc -CommandType Application -ErrorAction SilentlyContinue
$isccExe = if ($compiler) { $compiler.Source } else { Join-Path "${env:ProgramFiles(x86)}" 'Inno Setup 6\ISCC.exe' }
if (-not (Test-Path -LiteralPath $isccExe -PathType Leaf)) { throw 'Inno Setup compiler (ISCC.exe) was not found' }
$outputDir = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Path $outputDir -Force | Out-Null
& $isccExe "/DPayload=$payloadDir" "/DOutputFolder=$outputDir" "/DAppVersion=$version" (Join-Path $repo 'app\windows\setup.iss')
if ($LASTEXITCODE -ne 0) { throw 'Setup compilation failed' }
Get-Item -LiteralPath (Join-Path $outputDir 'CrossPet-Windows-Setup.exe')
