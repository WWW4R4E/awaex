<#
.SYNOPSIS
    在 awaex 的终端里依次触发所有提示音与系统通知（需要 awaex 已启动且会话已连接）。
.EXAMPLE
    ./scripts/test-notifications.ps1
.EXAMPLE
    ./scripts/test-notifications.ps1 -Delay 1.5
#>
[CmdletBinding()]
param(
    [double]$Delay = 0.9
)

$ErrorActionPreference = 'Stop'
$esc = [char]27

function Send-Terminal([string]$text) {
    # 写到辅助输出而不是标准输出，避免命令结果被提示符吞掉；直接发到控制台。
    [Console]::Out.Write($text)
    [Console]::Out.Flush()
}
function Pause-Sequence { Start-Sleep -Seconds $Delay }

Write-Host "按顺序触发 awaex 通知测试（间隔 ${Delay}s）..."

# 1. 终端 BEL：对应 notifications.terminal_bell → 声音 "Bell"
Write-Host '1/6 终端 BEL'
Send-Terminal ([string][char]7)
Pause-Sequence

# 2. OSC 9：系统通知 + 应用内 toast + 声音 "Attention"（ST 终止，避免误触 BEL）
Write-Host '2/6 OSC 9 通知'
Send-Terminal "$esc]9;awaex · 系统通知测试 (OSC 9)$esc\"
Pause-Sequence

# 3. OSC 777：带标题与正文
Write-Host '3/6 OSC 777 通知'
Send-Terminal "$esc]777;notify;部署完成;awaex · OSC 777 通知测试$esc\"
Pause-Sequence

# 4. OSC 7501 程序状态：由 Rex 解析后按 tone 触发各自的提示音
foreach ($item in @(
    @{ State = 'working'; Sound = 'Loading'; Text = 'awaex · 提示音测试: Loading' },
    @{ State = 'blocked'; Sound = 'Attention'; Text = 'awaex · 提示音测试: Attention' },
    @{ State = 'error'; Sound = 'Error'; Text = 'awaex · 提示音测试: Error' },
    @{ State = 'done'; Sound = 'Success'; Text = 'awaex · 提示音测试: Success' }
)) {
    Write-Host "4/6 提示音 $($item.Sound) (OSC 7501 $($item.State))"
    $msg = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($item.Text))
    Send-Terminal "$esc]7501;state=$($item.State):msg=$msg$esc\"
    Pause-Sequence
}

Write-Host '完成。若无声，请检查：interface.disable_all_sounds=false、interface.sound_volume>0、notifications.terminal_bell=true、notifications.system=true、notifications.terminal_notifications=true。'
