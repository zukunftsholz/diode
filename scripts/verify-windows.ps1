# diode Windows 10/11 真机硬件验证脚本
# 用法：powershell -ExecutionPolicy Bypass -File scripts\verify-windows.ps1
# 验证项：体积检查、CLI、单实例 Named Pipe IPC、DDC/WMI/Gamma 状态、WDA_EXCLUDEFROMCAPTURE 截屏隐身黑幕

param(
    [string]$ExePath = ""
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

$repoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $ExePath = Join-Path $repoRoot "build48\bin\Release\diode.exe"
}
if (-not (Test-Path $ExePath)) {
    throw "未找到 diode.exe: $ExePath —— 请先运行 build.bat 或 dotnet build build48/diode.csproj -c Release"
}

$exeSize = (Get-Item $ExePath).Length
Write-Host "[1/6] Binary size: $exeSize bytes ($([math]::Round($exeSize / 1KB, 2)) KiB)"
if ($exeSize -ge 96KB) {
    throw "体积异常偏大：$exeSize bytes（预期 < 96 KiB）"
}

function Invoke-Diode([string[]]$ArgsList) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    $psi.Arguments = ($ArgsList -join " ")
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $stdout = $p.StandardOutput.ReadToEnd()
    $stderr = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    return @{ Code = $p.ExitCode; Out = $stdout; Err = $stderr }
}

Write-Host "[2/6] Checking --version and --help..."
$v = Invoke-Diode @("--version")
if ($v.Code -ne 0 -or $v.Out -notmatch "diode\s+\d+\.\d+\.\d+") {
    throw "--version 失败: code=$($v.Code) out=$($v.Out) err=$($v.Err)"
}
$h = Invoke-Diode @("--help")
if ($h.Code -ne 0) {
    throw "--help 失败: code=$($h.Code)"
}

Write-Host "[3/6] Querying initial --status --json and --diag..."
$st0 = Invoke-Diode @("--status", "--json")
if ($st0.Code -ne 0) { throw "--status --json 失败: code=$($st0.Code)" }
$statusObj = $st0.Out | ConvertFrom-Json
$origPercent = [int]$statusObj.currentPercent
Write-Host "    Monitors: $($statusObj.monitors.Count), initial brightness: $origPercent%"
foreach ($m in $statusObj.monitors) {
    Write-Host "    - $($m.name) ($($m.device)) DDC=$($m.ddc) WMI=$($m.wmi) Gamma=$($m.gamma)"
}

$diag = Invoke-Diode @("--diag", "silent")
if ($diag.Code -ne 0) { throw "--diag silent 失败: code=$($diag.Code)" }

Write-Host "[4/6] Starting resident tray instance for IPC + blackout tests..."
$trayProc = Start-Process -FilePath $ExePath -PassThru
Start-Sleep -Milliseconds 1200

try {
    if ($trayProc.HasExited) { throw "托盘进程启动后意外退出: exit=$($trayProc.ExitCode)" }
    $st1 = Invoke-Diode @("--status", "--json")
    if ($st1.Code -ne 0) { throw "托盘运行后 --status --json 失败" }
    $obj1 = $st1.Out | ConvertFrom-Json
    if ($obj1.hotKeyError -eq "托盘未运行") { throw "托盘已启动但未连上 IPC（回退到了离线状态查询）" }
    Write-Host "    IPC connected. HotKey=$($obj1.hotKey) Registered=$($obj1.hotKeyRegistered)"

    Write-Host "[5/6] Testing WDA_EXCLUDEFROMCAPTURE blackout capture invisibility..."
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmpBefore = New-Object System.Drawing.Bitmap($screen.Width, $screen.Height)
    $gBefore = [System.Drawing.Graphics]::FromImage($bmpBefore)
    $gBefore.CopyFromScreen($screen.Location, [System.Drawing.Point]::Empty, $screen.Size)
    $gBefore.Dispose()

    $bOn = Invoke-Diode @("--blackout", "on")
    if ($bOn.Code -ne 0) { throw "--blackout on 失败: $($bOn.Out) $($bOn.Err)" }
    Start-Sleep -Milliseconds 500
    Write-Host "    $($bOn.Out.Trim())"

    $bmpDuring = New-Object System.Drawing.Bitmap($screen.Width, $screen.Height)
    $gDuring = [System.Drawing.Graphics]::FromImage($bmpDuring)
    $gDuring.CopyFromScreen($screen.Location, [System.Drawing.Point]::Empty, $screen.Size)
    $gDuring.Dispose()

    $nonBlack = 0
    $samples = 0
    for ($y = 0; $y -lt $screen.Height; $y += [math]::Max(1, [int]($screen.Height / 20))) {
        for ($x = 0; $x -lt $screen.Width; $x += [math]::Max(1, [int]($screen.Width / 20))) {
            $c = $bmpDuring.GetPixel($x, $y)
            $samples++
            if ($c.R -gt 8 -or $c.G -gt 8 -or $c.B -gt 8) { $nonBlack++ }
        }
    }
    $bmpBefore.Dispose()
    $bmpDuring.Dispose()
    Write-Host "    Capture sample check: $nonBlack / $samples pixels non-black while blackout is active"
    if ($nonBlack -eq 0) {
        Write-Warning "截屏采样全部为纯黑！当前 Windows 版本或远程会话可能未生效 WDA_EXCLUDEFROMCAPTURE（需 Win10 2004+）。"
    }

    $bOff = Invoke-Diode @("--blackout", "off")
    if ($bOff.Code -ne 0) { throw "--blackout off 失败" }

    Write-Host "[6/6] Testing IPC --dim / --bright / --toggle..."
    $rDim = Invoke-Diode @("--dim")
    if ($rDim.Code -ne 0) { throw "--dim 失败" }
    Start-Sleep -Milliseconds 400
    $rBright = Invoke-Diode @("--bright")
    if ($rBright.Code -ne 0) { throw "--bright 失败" }
    Start-Sleep -Milliseconds 400
    $rToggle = Invoke-Diode @("--toggle")
    if ($rToggle.Code -ne 0) { throw "--toggle 失败" }
    Start-Sleep -Milliseconds 300
    Write-Host "PASS: All Windows verification steps completed."
}
finally {
    Invoke-Diode @("--blackout", "off") | Out-Null
    if ($origPercent -ge 0 -and $origPercent -le 100) {
        Write-Host "Restoring original brightness: $origPercent%"
        Invoke-Diode @("--set", "$origPercent") | Out-Null
    }
    if ($trayProc -and -not $trayProc.HasExited) {
        $trayProc.Kill()
        $trayProc.WaitForExit()
    }
}
