param([switch]$Interactive, [string]$Target, [switch]$CleanupOnly)
$ErrorActionPreference = 'Stop'
$exitCode = 0
$transcribing = $false
$destination = if ($Target) { [IO.Path]::GetFullPath($Target) } else { Join-Path $env:LOCALAPPDATA 'Programs\CrossPet' }
if ($Target -and -not $CleanupOnly) { throw '自定义目录请使用 Windows 设置中的卸载入口。' }
$data = Join-Path $env:LOCALAPPDATA 'CrossPet'
$log = Join-Path $data 'uninstall.log'
try {
    New-Item -ItemType Directory -Path $data -Force | Out-Null
    Start-Transcript -Path $log -Append -Force | Out-Null
    $transcribing = $true
    # Double-clicking starts in the install directory; release our own directory handle.
    Set-Location -LiteralPath ([IO.Path]::GetTempPath())
    [Environment]::CurrentDirectory = [IO.Path]::GetTempPath()
    if (!(Test-Path -LiteralPath $destination)) {
        Write-Host '没有找到已安装的 CrossPet。解压后直接运行的，退出后删掉那个文件夹就行。'
    } else {
        $exe = Join-Path $destination 'CrossPet.exe'
        $python = Join-Path $destination 'python\python.exe'
        $integrator = Join-Path $destination 'tools\integrate.py'
        if (!(Test-Path -LiteralPath $python) -or !(Test-Path -LiteralPath $integrator)) {
            throw '安装不完整：请先用完整的安装包运行 install.cmd，再卸载。'
        }
        $env:PYTHONUTF8 = '1'
        $env:CROSSPET_DATA_DIR = $data
        foreach ($target in @('claude-hooks', 'claude-mod', 'codex', 'deepseek', 'gemini', 'antigravity', 'workbuddy', 'zcode', 'hermes', 'qwen', 'qoder', 'kimi', 'cursor', 'grok', 'opencode', 'trae', 'ccgui', 'minimax')) {
            & $python $integrator uninstall $target
            if ($LASTEXITCODE -ne 0) { throw "撤销 $target 的接入失败，程序文件已保留。" }
        }
        # 只关掉这个位置的 CrossPet，等它释放文件
        $processes = @(Get-Process CrossPet -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
        if ($processes.Count -gt 0) { throw '请先从托盘退出 CrossPet，再卸载；不会强制结束正在运行的程序。' }
        $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
        if (Test-Path $run) {
            $key = Get-Item $run
            foreach ($name in $key.GetValueNames()) {
                $value = [string]$key.GetValue($name)
                if ($value.Contains($exe)) { Remove-ItemProperty -Path $run -Name $name }
            }
        }
        if ($CleanupOnly) { return }   # Setup.exe 的卸载器负责清理自己安装的文件和快捷方式
        # Missing/redirected Start Menu directories must not prevent application removal.
        $programs = [Environment]::GetFolderPath('Programs')
        if (![string]::IsNullOrWhiteSpace($programs)) {
            $shortcut = Join-Path $programs 'CrossPet.lnk'
            if (Test-Path -LiteralPath $shortcut) { Remove-Item -LiteralPath $shortcut }
        }
        for ($attempt = 0; $attempt -lt 5; $attempt++) {
            try { Remove-Item -LiteralPath $destination -Recurse -Force; break }
            catch { if ($attempt -eq 4) { throw }; Start-Sleep -Milliseconds 500 }
        }
        $cardFolder = $null
        try { $cardFolder = (Get-Content -LiteralPath (Join-Path $data 'settings.json') -Raw -Encoding UTF8 | ConvertFrom-Json).cardsFolder } catch { }
        if ($cardFolder) { Write-Host "卡册的卡图还在你选的文件夹里：$cardFolder，不需要的话可以手动删除。" }
        Write-Host 'CrossPet 已卸载：各 AI 的接入都已撤销。角色、设置和本地插件保留在 %LOCALAPPDATA%\CrossPet，不需要的话可以手动删除。' -ForegroundColor Green
    }
} catch {
    $exitCode = 1
    Write-Host "卸载失败：$($_.Exception.Message)" -ForegroundColor Red
    Write-Host "日志：$log"
} finally {
    if ($transcribing) { Stop-Transcript | Out-Null }
    # Keep errors visible for double-click users. CLI/tests remain non-interactive.
    if ($Interactive) { Read-Host '按回车关闭' | Out-Null }
}
exit $exitCode
