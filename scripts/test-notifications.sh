#!/usr/bin/env bash
# 在 awaex 终端里依次触发所有提示音与系统通知；用法：./scripts/test-notifications.sh [--delay 秒]
set -euo pipefail

DELAY="${NOTIFY_TEST_DELAY:-0.9}"
usage() {
  cat <<'USAGE'
Usage: ./scripts/test-notifications.sh [options]
  --delay SEC   每条之间等待的秒数（默认 0.9）
  -h, --help    Show this help
USAGE
}
while [ $# -gt 0 ]; do
  case "$1" in
    --delay) DELAY="${2:?--delay requires a value}"; shift 2 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "Unknown option: $1" >&2; usage; exit 1 ;;
  esac
done

pause() { sleep "$DELAY"; }

emit_bell() {
  printf '\a' > /dev/tty
}

emit_osc9() {
  local body="$1"
  printf '\033]9;%s\033\\' "$body" > /dev/tty
}

emit_osc777() {
  local title="$1" body="$2"
  printf '\033]777;notify;%s;%s\033\\' "$title" "$body" > /dev/tty
}

# OSC 7501 程序状态：state=...:msg=<base64>，终止符 ESC \
emit_program_status() {
  local state="$1" msg="$2"
  local encoded
  encoded=$(printf '%s' "$msg" | base64 | tr -d '\n')
  printf '\033]7501;state=%s:msg=%s\033\\' "$state" "$encoded" > /dev/tty
}

echo "按顺序触发 awaex 通知测试（间隔 ${DELAY}s）..."

# 1. 终端 BEL：对应 notifications.terminal_bell → 声音 "Bell"
echo "1/6 终端 BEL"
emit_bell
pause

# 2. OSC 9：系统通知 + 应用内 toast + 声音 "Attention"
echo "2/6 OSC 9 通知"
emit_osc9 "awaex · 系统通知测试 (OSC 9)"
pause

# 3. OSC 777：带标题与正文
echo "3/6 OSC 777 通知"
emit_osc777 "部署完成" "awaex · OSC 777 通知测试"
pause

# 4. OSC 7501 程序状态：由 Rex 解析后按 tone 触发各自的提示音
echo "4/6 提示音 Loading (OSC 7501 working)"
emit_program_status working "awaex · 提示音测试: Loading"
pause
echo "4/6 提示音 Attention (OSC 7501 blocked)"
emit_program_status blocked "awaex · 提示音测试: Attention"
pause
echo "4/6 提示音 Error (OSC 7501 error)"
emit_program_status error "awaex · 提示音测试: Error"
pause
echo "4/6 提示音 Success (OSC 7501 done)"
emit_program_status done "awaex · 提示音测试: Success"
pause

echo "完成。若无声，请检查：interface.disable_all_sounds=false、interface.sound_volume>0、notifications.terminal_bell=true、notifications.system=true、notifications.terminal_notifications=true。"
