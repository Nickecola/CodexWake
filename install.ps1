param([switch] $AutoStart, [switch] $Uninstall)
$ErrorActionPreference = 'Stop'
$dest = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\CodexWake'
$exe = Join-Path $dest 'CodexWake.exe'
$label = 'Codex 语音唤醒'
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) "$label.lnk"
$startup = Join-Path ([Environment]::GetFolderPath('Startup')) "$label.lnk"
$files = @('CodexWake.exe', 'NAudio.Core.dll', 'NAudio.WinMM.dll', 'sherpa-onnx.dll',
    'sherpa-onnx-c-api.dll', 'onnxruntime.dll', 'keywords.txt', 'tokens.txt',
    'en.phone', 'zh.phone', 'pypinyin-LICENSE.txt',
    'silero_vad.onnx', 'dictation.onnx', 'dictation.tokens',
    'encoder-epoch-13-avg-2-chunk-16-left-64.int8.onnx',
    'decoder-epoch-13-avg-2-chunk-16-left-64.onnx', 'joiner-epoch-13-avg-2-chunk-16-left-64.int8.onnx')

function Stop-CodexWake {
    $running = Get-Process -Name CodexWake -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -eq $exe -or $_.Path -eq "$PSScriptRoot\out\CodexWake.exe" }
    foreach ($process in $running) {
        Start-Process -FilePath $process.Path -ArgumentList '--stop' -WindowStyle Hidden -Wait
        if (!$process.WaitForExit(6000)) { throw 'Cannot stop the running CodexWake instance' }
    }
}

function New-WakeShortcut($Path, $Arguments) {
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($Path)
    $link.TargetPath = $exe
    $link.Arguments = $Arguments
    $link.WorkingDirectory = $dest
    $link.Description = $label
    $link.IconLocation = "$exe,0"
    $link.Save()
}

if ($Uninstall) {
    Stop-CodexWake
    $paths = @($menu, $startup)
    foreach ($name in $files) { $paths += Join-Path $dest $name }
    foreach ($item in $paths) {
        if (Test-Path -LiteralPath $item -PathType Leaf) { Remove-Item -LiteralPath $item }
    }
    if ((Test-Path -LiteralPath $dest) -and !(Get-ChildItem -LiteralPath $dest -Force)) {
        [IO.Directory]::Delete($dest)
    }
    Write-Host 'CodexWake removed. Personal settings and diagnostic log retained.'
    return
}

& "$PSScriptRoot\build.ps1"
Stop-CodexWake
New-Item -ItemType Directory -Path $dest -Force | Out-Null
foreach ($name in $files) { Copy-Item -LiteralPath "$PSScriptRoot\out\$name" -Destination $dest -Force }
New-WakeShortcut $menu ''
if ($AutoStart -or (Test-Path -LiteralPath $startup)) { New-WakeShortcut $startup '--startup' }
$running = Start-Process -FilePath $exe -WorkingDirectory $dest -WindowStyle Hidden -PassThru
Start-Sleep -Seconds 3
if ($running.HasExited) { throw "Could not start $exe" }
Write-Host "Running $exe (PID $($running.Id))"
Write-Host "Start at login: $(Test-Path -LiteralPath $startup)"
