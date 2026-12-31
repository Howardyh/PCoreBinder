param(
    [switch]$RunVerify,
    [string]$ScreenshotDir = ''
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpfDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'

if (-not (Test-Path $csc)) {
    throw "未找到 64 位 C# 编译器: $csc"
}

$assetsDir = Join-Path $root 'assets'
$toolsDir = Join-Path $root 'tools'
$srcDir = Join-Path $root 'src'

if (-not (Test-Path $assetsDir)) {
    New-Item -ItemType Directory -Path $assetsDir | Out-Null
}

# 1. 编译并运行原创芯片图标生成器
$iconGenExe = Join-Path $toolsDir 'IconGen.exe'
Write-Host '==> [1/2] 正在编译并生成原创芯片图标 (app.ico & logo.png)...' -ForegroundColor Cyan
try {
    & $csc /nologo /langversion:5 /target:exe /platform:x64 /optimize+ /utf8output /codepage:65001 `
        /r:System.dll /r:System.Drawing.dll /out:"$iconGenExe" (Join-Path $toolsDir 'IconGen.cs')
    if ($LASTEXITCODE -ne 0) { throw "IconGen 编译失败 (ExitCode=$LASTEXITCODE)" }
    & $iconGenExe "$assetsDir"
    if ($LASTEXITCODE -ne 0) { throw "IconGen 生成图标失败 (ExitCode=$LASTEXITCODE)" }
}
finally {
    Remove-Item -LiteralPath $iconGenExe -Force -ErrorAction SilentlyContinue
}

# 2. 编译辅助函数
$icoPath = Join-Path $assetsDir 'app.ico'
$logoPath = Join-Path $assetsDir 'logo.png'
$adminManifestPath = Join-Path $srcDir 'app.manifest'
$sources = @(
    (Join-Path $srcDir 'AssemblyInfo.cs'),
    (Join-Path $srcDir 'NativeMethods.cs'),
    (Join-Path $srcDir 'PowerPlanService.cs'),
    (Join-Path $srcDir 'CpuTopologyService.cs'),
    (Join-Path $srcDir 'AntiCheatGuard.cs'),
    (Join-Path $srcDir 'AppConfig.cs'),
    (Join-Path $srcDir 'ProcessMonitorService.cs'),
    (Join-Path $srcDir 'WinUiControls.cs'),
    (Join-Path $srcDir 'TrayHoverPopup.cs'),
    (Join-Path $srcDir 'TrayService.cs'),
    (Join-Path $srcDir 'MainWindow.cs'),
    (Join-Path $srcDir 'Program.cs')
)

function Invoke-BuildExe([string]$targetPath, [string]$manifestFile) {
    & $csc /nologo /langversion:5 /target:winexe /platform:x64 /optimize+ /utf8output /codepage:65001 `
        "/resource:$logoPath,PCoreBinder.logo.png" `
        /win32icon:"$icoPath" `
        /win32manifest:"$manifestFile" `
        /r:System.dll `
        /r:System.Core.dll `
        /r:System.Drawing.dll `
        /r:System.Windows.Forms.dll `
        /r:System.Runtime.Serialization.dll `
        /r:System.Xaml.dll `
        /r:"$wpfDir\WindowsBase.dll" `
        /r:"$wpfDir\PresentationCore.dll" `
        /r:"$wpfDir\PresentationFramework.dll" `
        /out:"$targetPath" `
        $sources
    if ($LASTEXITCODE -ne 0) { throw "PCoreBinder 编译失败 (ExitCode=$LASTEXITCODE)" }
}

function Invoke-Verification([string]$File, [string[]]$Options) {
    $process = Start-Process -FilePath $File -ArgumentList $Options -WorkingDirectory $root -WindowStyle Hidden -Wait -PassThru
    try {
        Write-Host "$($Options[0]) ExitCode=$($process.ExitCode)"
        return $process.ExitCode
    }
    finally {
        $process.Dispose()
    }
}

# 可选第一阶段：使用 asInvoker 清单编译临时验证包执行自检与渲染截图
if ($RunVerify) {
    $invokerManifest = Join-Path $root 'app.asinvoker.tmp.manifest'
    $verifyExe = Join-Path $root 'PCoreBinder.Verify.exe'
    [xml]$manifestXml = Get-Content -LiteralPath $adminManifestPath -Raw -Encoding UTF8
    $level = $manifestXml.SelectSingleNode("//*[local-name()='requestedExecutionLevel']")
    if (-not $level -or $level.GetAttribute('level') -ne 'requireAdministrator') { throw '正式清单权限声明异常。' }
    $level.SetAttribute('level', 'asInvoker')

    try {
        $manifestXml.Save($invokerManifest)
        Write-Host '==> [Verify] 正在编译标准权限测试包...' -ForegroundColor Cyan
        Invoke-BuildExe $verifyExe $invokerManifest
        Start-Sleep -Seconds 3
        if (-not (Test-Path $verifyExe)) {
            throw "验证包 $verifyExe 落盘 3 秒后未找到，已停止。"
        }

        $started = [DateTime]::UtcNow
        $code = Invoke-Verification $verifyExe @('--self-test')
        $resFile = Join-Path $root 'selftest_result.txt'
        if ((Get-Item -LiteralPath $resFile).LastWriteTimeUtc -lt $started) { throw '自检没有生成新报告。' }
        $report = @(Get-Content -LiteralPath $resFile -Encoding UTF8)
        $report | Write-Output
        if ($code -ne 0 -or $report.Count -lt 2 -or $report[-1] -cne '[RESULT] ALL_TESTS_PASSED' -or
            ($report[0..($report.Count - 2)] -cnotmatch '^\[PASS\] ')) { throw "自动化自检未通过 (ExitCode=$code)" }

        if (-not [string]::IsNullOrEmpty($ScreenshotDir)) {
            $dir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ScreenshotDir)
            $dir = [IO.Directory]::CreateDirectory($dir).FullName.TrimEnd('\')
            $started = [DateTime]::UtcNow
            $code = Invoke-Verification $verifyExe @('--screenshot', ('"{0}"' -f $dir))
            if ($code -ne 0) { throw "截图渲染失败 (ExitCode=$code)，请检查 $dir\screenshot_error.txt" }
            Add-Type -AssemblyName System.Drawing
            foreach ($name in '01_overview_presets.png','02_running_processes.png','03_background_ecore.png','04_security_settings.png','05_tray_hover_popup.png','06_titlebar_close_hover.png') {
                $file = Get-Item -LiteralPath (Join-Path $dir $name)
                if ($file.LastWriteTimeUtc -lt $started -or $file.Length -eq 0) { throw "未生成新截图 $name" }
                $image = [System.Drawing.Image]::FromFile($file.FullName)
                try {
                    $minWidth, $minHeight = 920, 610
                    if ($name -in '05_tray_hover_popup.png','06_titlebar_close_hover.png') { $minWidth, $minHeight = 280, 280 }
                    if ($image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or
                        $image.Width -lt $minWidth -or $image.Height -lt $minHeight) { throw "截图格式或尺寸异常 $name" }
                    Write-Host "$name $($image.Width)x$($image.Height) ($($file.Length) bytes)"
                }
                finally { $image.Dispose() }
            }
        }
    }
    finally {
        Remove-Item -Path $invokerManifest -Force -ErrorAction SilentlyContinue
        Remove-Item -Path $verifyExe -Force -ErrorAction SilentlyContinue
    }
}

# 最终阶段：使用官方 requireAdministrator 清单生成 PCoreBinder.exe
$outExe = Join-Path $root 'PCoreBinder.exe'
Write-Host '==> [2/2] 正在编译单文件程序 PCoreBinder.exe (requireAdministrator)...' -ForegroundColor Cyan
Invoke-BuildExe $outExe $adminManifestPath

Start-Sleep -Seconds 3
if (-not (Test-Path $outExe)) {
    throw "最终产物 $outExe 落盘 3 秒后未找到，已停止。"
}

$bytes = (Get-Item -LiteralPath $outExe).Length
$sizeKb = [Math]::Round($bytes / 1KB, 2)
if ($bytes -eq 0) { throw '最终产物为空文件。' }
Write-Host "==> 产物落盘 3 秒后仍存在 $outExe ($bytes bytes, $sizeKb KB)" -ForegroundColor Green
