#!/usr/bin/env bash
# adb-apk-batch.sh - 通过 USB ADB 批量安装 APK 到多台安卓设备
# 适用：个人设备（手机 / 盒子 / 掌机），插上 USB 后一次装完
# 支持：单个 APK 文件，或一个目录（目录下所有 .apk 全部装到每台设备）

set -uo pipefail

ADB="${ADB:-adb}"
AAPT="${AAPT:-}"
JOBS=1
SERIAL=""
DOWNGRADE=0
FORCE=0
NO_VERSION_CHECK=0
DRY_RUN=0
LAUNCH=0
WATCH_INTERVAL=3
TARGET_DEVICES=()      # 监听模式下单次安装的设备列表（非空时覆盖 get_devices）
PKG=""
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEFAULT_APK_DIR="$SCRIPT_DIR/apks"
APK_TARGET=""          # 用户给的 APK 路径或目录

# APK 元数据缓存：包名 / 版本码 / 版本名 / 启动 Activity，key 为 APK 绝对路径
declare -A APK_PKG APK_CODE APK_VER APK_LAUNCH NAME_TO_APK
HISTORY_FILE="$SCRIPT_DIR/install-history.csv"

# 自动探测 aapt：优先环境变量，其次 PATH，再扫常见 SDK 路径
find_aapt() {
  [ -n "$AAPT" ] && [ -x "$AAPT" ] && return 0
  if command -v aapt >/dev/null 2>&1; then AAPT=$(command -v aapt); return 0; fi
  local base
  for base in "$LOCALAPPDATA/Android/Sdk/build-tools" "$HOME/AppData/Local/Android/Sdk/build-tools" "/c/Users/whmzs/AppData/Local/Android/Sdk/build-tools"; do
    [ -d "$base" ] || continue
    local d
    for d in $(find "$base" -maxdepth 1 -mindepth 1 -type d 2>/dev/null | sort -r); do
      if [ -x "$d/aapt.exe" ]; then AAPT="$d/aapt.exe"; return 0; fi
      if [ -x "$d/aapt" ]; then AAPT="$d/aapt"; return 0; fi
    done
  done
  return 1
}

# 用 aapt 解析单个 APK，写入 APK_PKG/APK_CODE/APK_VER/APK_LAUNCH
read_apk_meta() {
  local apk="$1" line
  line=$("$AAPT" dump badging "$apk" 2>/dev/null | head -1)
  [ -z "$line" ] && return 1
  local p c v act
  p=$(printf '%s' "$line" | sed -n "s/^package: name='\([^']*\)'.*/\1/p")
  c=$(printf '%s' "$line" | sed -n "s/.*versionCode='\([^']*\)'.*/\1/p")
  v=$(printf '%s' "$line" | sed -n "s/.*versionName='\([^']*\)'.*/\1/p")
  [ -z "$p" ] || [ -z "$c" ] && return 1
  APK_PKG["$apk"]="$p"
  APK_CODE["$apk"]="$c"
  APK_VER["$apk"]="$v"
  # 提取 launchable-activity（自启用）
  act=$("$AAPT" dump badging "$apk" 2>/dev/null | grep -m1 'launchable-activity:' | sed -n "s/.*name='\([^']*\)'.*/\1/p")
  APK_LAUNCH["$apk"]="$act"
  return 0
}

# CSV 转义：字段内引号 doubled，整体加引号
csv_quote() {
  local s="${1//\"/\"\"}"
  printf '"%s"' "$s"
}

# 追加一条安装历史到 CSV
log_history() {
  local status="$1" serial="$2" name="$3" msg="$4" apk="$5"
  local pkg code ver
  pkg="${APK_PKG[$apk]:-}"; code="${APK_CODE[$apk]:-}"; ver="${APK_VER[$apk]:-}"
  local ts
  ts=$(date '+%Y-%m-%d %H:%M:%S')
  [ -f "$HISTORY_FILE" ] || printf '时间,结果,设备,包名,版本码,版本名,APK,详情\n' > "$HISTORY_FILE"
  printf '%s,%s,%s,%s,%s,%s,%s,%s\n' \
    "$(csv_quote "$ts")" "$(csv_quote "$status")" "$(csv_quote "$serial")" \
    "$(csv_quote "$pkg")" "$(csv_quote "$code")" "$(csv_quote "$ver")" \
    "$(csv_quote "$name")" "$(csv_quote "$msg")" >> "$HISTORY_FILE"
}

if [ -t 1 ]; then
  C_RED=$'\033[31m'; C_GREEN=$'\033[32m'; C_YELLOW=$'\033[33m'
  C_CYAN=$'\033[36m'; C_BOLD=$'\033[1m'; C_OFF=$'\033[0m'
else
  C_RED=''; C_GREEN=''; C_YELLOW=''; C_CYAN=''; C_BOLD=''; C_OFF=''
fi

ok()   { printf '%s✓%s %s\n' "$C_GREEN" "$C_OFF" "$*"; }
warn() { printf '%s!%s %s\n' "$C_YELLOW" "$C_OFF" "$*"; }
err()  { printf '%s×%s %s\n' "$C_RED" "$C_OFF" "$*"; }
info() { printf '%s\n' "$*"; }

usage() {
  cat <<'EOF'
用法: adb-apk-batch.sh [选项] [APK路径或目录]

模式:
  --list                      列出已连接的 USB 设备及其状态
  --check <包名>              查看各设备已安装的版本
  (默认) [APK路径或目录]      安装到所有在线设备
                              · 传目录：装该目录下所有 .apk
                              · 传文件：只装这一个
                              · 不传：默认装脚本同级 apks/ 目录
  --downgrade <包名> <APK>    回滚单个应用（先卸载，会丢失数据）
  --watch [APK路径或目录]     监听模式：插上设备自动安装（Ctrl+C 退出）

选项:
  -s, --serial <序列号>       只操作指定设备
  -j, --jobs <N>              并发安装数，默认 1（串行，最稳）
      --interval <秒>         监听模式轮询间隔，默认 3
      --force                 同版本也强制重装（默认会跳过）
      --no-version-check      跳过版本检测，不做对比直接装
      --dry-run               只预览会装/跳过什么，不真正安装
      --launch                装完自动拉起 App 主 Activity
      --help                  显示帮助

示例:
  ./adb-apk-batch.sh --list
  ./adb-apk-batch.sh --check com.example.app
  ./adb-apk-batch.sh                       # 装 apks/ 下所有 APK
  ./adb-apk-batch.sh ./my-apks/            # 装指定目录
  ./adb-apk-batch.sh ./single.apk          # 只装一个
  ./adb-apk-batch.sh -j 4 ./my-apks/
  ./adb-apk-batch.sh --force               # 同版本也强制重装
  ./adb-apk-batch.sh --watch               # 插上设备自动装（监听 apks/）
  ./adb-apk-batch.sh --watch --interval 2 ./my-apks/
  ./adb-apk-batch.sh --dry-run             # 先预览会装什么
  ./adb-apk-batch.sh --launch              # 装完自动启动 App
  ./adb-apk-batch.sh --downgrade com.example.app ./app-v1.2.2.apk

历史记录:
  每次安装结果追加到脚本同级的 install-history.csv（时间/设备/包名/版本/结果）

APK 放哪:
  推荐全部丢到脚本同级的 apks/ 目录，然后直接运行脚本即可。

提示:
  - 默认同版本会跳过（用 aapt 读版本码对比）；想强制重装用 --force
  - 覆盖安装要求签名一致，请确保 APK 与已安装版本同签名
  - Android 默认拒绝降级安装，回滚请用 --downgrade
EOF
}

# 输出当前在线设备的 serial（可加 -s 过滤）
# 监听模式下若 TARGET_DEVICES 非空，则只输出该设备
get_devices() {
  if [ ${#TARGET_DEVICES[@]} -gt 0 ]; then
    printf '%s\n' "${TARGET_DEVICES[@]}"
    return 0
  fi
  "$ADB" devices 2>/dev/null | while IFS= read -r line; do
    case "$line" in
      *$'\t'*)
        serial="${line%%$'\t'*}"
        state="${line#*$'\t'}"
        if [ "$state" = "device" ] && { [ -z "$SERIAL" ] || [ "$serial" = "$SERIAL" ]; }; then
          printf '%s\n' "$serial"
        fi
        ;;
    esac
  done
}

list_devices() {
  info "${C_BOLD}已连接设备:${C_OFF}"
  local out serial state n=0
  out=$("$ADB" devices 2>/dev/null)
  if [ "$(printf '%s\n' "$out" | grep -c $'\t')" -eq 0 ]; then
    warn "没有发现任何设备，请插上 USB 并确认已开启 USB 调试"
    return 0
  fi
  while IFS= read -r line; do
    [ -z "$line" ] && continue
    serial="${line%%$'\t'*}"; state="${line#*$'\t'}"
    case "$state" in
      device)       ok "$serial  (在线)"; n=$((n+1)) ;;
      offline)      warn "$serial  (离线)" ;;
      unauthorized) err "$serial  (未授权 - 在设备上点\"允许\")" ;;
      *)            warn "$serial  ($state)" ;;
    esac
  done < <(printf '%s\n' "$out" | tail -n +2)
  info ""
  info "在线可操作: $n 台"
}

check_versions() {
  local pkg="$1"
  [ -z "$pkg" ] && { err "需要包名"; usage; exit 1; }
  local devices=() d
  while IFS= read -r d; do devices+=("$d"); done < <(get_devices)
  [ ${#devices[@]} -eq 0 ] && { err "没有在线设备"; exit 1; }

  info "${C_BOLD}版本检查: $pkg${C_OFF}"
  for d in "${devices[@]}"; do
    local vname vcode
    vname=$("$ADB" -s "$d" shell dumpsys package "$pkg" 2>/dev/null | grep -m1 'versionName=' | sed 's/.*versionName=//' | tr -d '\r')
    vcode=$("$ADB" -s "$d" shell dumpsys package "$pkg" 2>/dev/null | grep -m1 'versionCode=' | sed 's/.*versionCode=//' | cut -d' ' -f1 | tr -d '\r')
    if [ -n "$vname" ]; then
      ok "$d  versionName=$vname  versionCode=$vcode"
    else
      warn "$d  未安装 $pkg"
    fi
  done
}

# 把目标（文件或目录）展开成 APK 列表，结果写入全局数组 APK_LIST
resolve_apks() {
  APK_LIST=()
  local target="${1:-$DEFAULT_APK_DIR}"
  if [ -f "$target" ]; then
    case "$target" in
      *.apk|*.APK) APK_LIST+=("$target") ;;
      *) err "不是 APK 文件: $target"; return 1 ;;
    esac
  elif [ -d "$target" ]; then
    local f
    while IFS= read -r f; do APK_LIST+=("$f"); done < <(find "$target" -maxdepth 1 -type f -iname '*.apk' | sort)
    if [ ${#APK_LIST[@]} -eq 0 ]; then
      err "目录里没有 .apk 文件: $target"
      return 1
    fi
  else
    err "路径不存在: $target"
    err "把 APK 放到 $DEFAULT_APK_DIR/ 目录，或直接指定路径"
    return 1
  fi
  return 0
}

# 查设备上某个包的版本码
device_version_code() {
  local serial="$1" pkg="$2"
  "$ADB" -s "$serial" shell dumpsys package "$pkg" 2>/dev/null \
    | grep -m1 'versionCode=' \
    | sed 's/.*versionCode=\([0-9]*\).*/\1/' | tr -d '\r'
}

# 启动设备上的 App
launch_app() {
  local serial="$1" apk="$2"
  local act pkg
  act="${APK_LAUNCH[$apk]:-}"
  pkg="${APK_PKG[$apk]:-}"
  if [ -z "$act" ] || [ -z "$pkg" ]; then
    printf ' (无法自启:未找到启动Activity)'
    return 0
  fi
  local component="$pkg/$act"
  # activity 以 . 开头时补全包名
  case "$act" in .*) component="$pkg$act" ;; esac
  local out
  if out=$("$ADB" -s "$serial" shell am start -n "$component" 2>&1); then
    printf ' (已自启)'
  else
    printf ' (自启失败:%s)' "$(printf '%s' "$out" | tail -1 | tr '\n' ' ')"
  fi
}

# 装一个 APK 到一台设备，输出 状态|serial|apk文件名|消息
install_one() {
  local serial="$1" apk="$2" downgrade="$3" pkg="$4"
  local msg name
  name=$(basename "$apk")

  if [ "$downgrade" = "1" ] && [ -n "$pkg" ]; then
    "$ADB" -s "$serial" uninstall "$pkg" >/dev/null 2>&1 || true
  fi

  # 同版本跳过检测（回滚模式不做，因为要先卸载）
  if [ "$NO_VERSION_CHECK" = "0" ] && [ "$FORCE" = "0" ] && [ "$downgrade" = "0" ]; then
    local apkg acode dcode
    apkg="${APK_PKG[$apk]:-}"
    acode="${APK_CODE[$apk]:-}"
    if [ -n "$apkg" ] && [ -n "$acode" ]; then
      dcode=$(device_version_code "$serial" "$apkg")
      if [ "$dcode" = "$acode" ]; then
        printf 'SKIP|%s|%s|版本相同 (v%s) 已跳过\n' "$serial" "$name" "${APK_VER[$apk]:-$acode}"
        return 0
      fi
    fi
  fi

  # 干跑模式：不真正安装，只报告将要安装
  if [ "$DRY_RUN" = "1" ]; then
    printf 'WILL|%s|%s|将安装 (v%s)\n' "$serial" "$name" "${APK_VER[$apk]:-?}"
    return 0
  fi

  if msg=$("$ADB" -s "$serial" install -r "$apk" 2>&1); then
    local extra=""
    [ "$LAUNCH" = "1" ] && extra=$(launch_app "$serial" "$apk")
    printf 'OK|%s|%s|%s%s\n' "$serial" "$name" "$(printf '%s' "$msg" | tr '\n' ' ')" "$extra"
  else
    printf 'FAIL|%s|%s|%s\n' "$serial" "$name" "$(printf '%s' "$msg" | tr '\n' ' ')"
  fi
}

install_all() {
  local devices=() d
  # 参数1（可选）：指定的设备 serial 列表；否则用 get_devices
  if [ $# -gt 0 ]; then
    devices=("$@")
  else
    while IFS= read -r d; do devices+=("$d"); done < <(get_devices)
  fi
  [ ${#devices[@]} -eq 0 ] && { err "没有在线设备"; return 1; }

  if [ "$DOWNGRADE" = "1" ]; then
    warn "回滚模式：会先卸载 $PKG（应用数据将丢失）"
  fi

  # 预解析所有 APK 的包名/版本码（必须在并发 fork 前完成，子进程才能继承）
  local check_ver=1
  if [ "$NO_VERSION_CHECK" = "1" ] || [ "$DOWNGRADE" = "1" ]; then
    check_ver=0
  fi
  if [ "$check_ver" = "1" ]; then
    if ! find_aapt; then
      warn "未找到 aapt，无法做版本对比，将全部安装（可用 AAPT 环境变量指定路径）"
      NO_VERSION_CHECK=1
      check_ver=0
    else
      local apk
      for apk in "${APK_LIST[@]}"; do
        NAME_TO_APK["$(basename "$apk")"]="$apk"
        if ! read_apk_meta "$apk"; then
          warn "无法解析 APK 元数据，该包将跳过版本检测: $(basename "$apk")"
          APK_PKG["$apk"]=""
          APK_CODE["$apk"]=""
        fi
      done
    fi
  fi

  info "${C_BOLD}批量安装${C_OFF}"
  info "  APK: ${#APK_LIST[@]} 个"
  info "  设备: ${#devices[@]} 台  并发: $JOBS"
  info "  总任务: $(( ${#APK_LIST[@]} * ${#devices[@]} ))"
  if [ "$check_ver" = "1" ]; then info "  版本检测: 开启（同版本跳过）"; else info "  版本检测: 关闭（全部重装）"; fi
  [ "$DRY_RUN" = "1" ] && info "  ${C_CYAN}干跑模式: 只预览，不真正安装${C_OFF}"
  [ "$LAUNCH" = "1" ] && info "  自启: 开启（装完拉起 App）"
  info ""

  local tmp apk
  tmp=$(mktemp)
  for d in "${devices[@]}"; do
    for apk in "${APK_LIST[@]}"; do
      while [ "$(jobs -rp 2>/dev/null | wc -l)" -ge "$JOBS" ]; do
        wait -n 2>/dev/null || true
      done
      install_one "$d" "$apk" "$DOWNGRADE" "$PKG" >> "$tmp" &
    done
  done
  wait

  local status serial name msg ok_n=0 fail_n=0 skip_n=0 will_n=0 total=0
  local -A dev_ok dev_fail dev_skip dev_will apk_ok apk_fail apk_skip apk_will
  local fail_detail=()
  while IFS='|' read -r status serial name msg; do
    total=$((total+1))
    local apkpath="${NAME_TO_APK[$name]:-}"
    case "$status" in
      OK)
        ok "$serial  $name  $msg"
        ok_n=$((ok_n+1))
        dev_ok["$serial"]=$(( ${dev_ok["$serial"]:-0} + 1 ))
        apk_ok["$name"]=$(( ${apk_ok["$name"]:-0} + 1 ))
        [ "$DRY_RUN" = "0" ] && log_history "成功" "$serial" "$name" "$msg" "$apkpath"
        ;;
      WILL)
        info "${C_CYAN}将安装${C_OFF} $serial  $name  $msg"
        will_n=$((will_n+1))
        dev_will["$serial"]=$(( ${dev_will["$serial"]:-0} + 1 ))
        apk_will["$name"]=$(( ${apk_will["$name"]:-0} + 1 ))
        ;;
      SKIP)
        info "${C_CYAN}-${C_OFF} $serial  $name  $msg"
        skip_n=$((skip_n+1))
        dev_skip["$serial"]=$(( ${dev_skip["$serial"]:-0} + 1 ))
        apk_skip["$name"]=$(( ${apk_skip["$name"]:-0} + 1 ))
        [ "$DRY_RUN" = "0" ] && log_history "跳过" "$serial" "$name" "$msg" "$apkpath"
        ;;
      FAIL)
        err "$serial  $name  $msg"
        fail_n=$((fail_n+1))
        dev_fail["$serial"]=$(( ${dev_fail["$serial"]:-0} + 1 ))
        apk_fail["$name"]=$(( ${apk_fail["$name"]:-0} + 1 ))
        fail_detail+=("$serial|$name|$msg")
        [ "$DRY_RUN" = "0" ] && log_history "失败" "$serial" "$name" "$msg" "$apkpath"
        ;;
    esac
  done < "$tmp"
  rm -f "$tmp"

  info ""
  info "${C_BOLD}===== 统计 =====${C_OFF}"
  if [ "$DRY_RUN" = "1" ]; then
    info "总计: $total  将安装: $will_n  跳过(同版本): $skip_n  失败: $fail_n  (干跑，未真正安装)"
  else
    info "总计: $total  安装成功: $ok_n  跳过(同版本): $skip_n  失败: $fail_n"
    info "历史记录: $HISTORY_FILE"
  fi

  info ""
  info "${C_BOLD}按设备:${C_OFF}"
  local d name o f s w
  for d in "${devices[@]}"; do
    o=${dev_ok["$d"]:-0}; f=${dev_fail["$d"]:-0}; s=${dev_skip["$d"]:-0}; w=${dev_will["$d"]:-0}
    if [ "$DRY_RUN" = "1" ]; then
      info "  $d  将装 $w / 跳过 $s / 失败 $f"
    elif [ "$f" -gt 0 ]; then warn "  $d  成功 $o / 跳过 $s / 失败 $f"
    else ok "  $d  成功 $o / 跳过 $s / 失败 0"; fi
  done

  info ""
  info "${C_BOLD}按 APK:${C_OFF}"
  for apk in "${APK_LIST[@]}"; do
    name=$(basename "$apk")
    o=${apk_ok["$name"]:-0}; f=${apk_fail["$name"]:-0}; s=${apk_skip["$name"]:-0}; w=${apk_will["$name"]:-0}
    if [ "$DRY_RUN" = "1" ]; then
      info "  $name  将装 $w / 跳过 $s / 失败 $f"
    elif [ "$f" -gt 0 ]; then warn "  $name  成功 $o / 跳过 $s / 失败 $f"
    else ok "  $name  成功 $o / 跳过 $s / 失败 0"; fi
  done

  if [ "$fail_n" -gt 0 ]; then
    info ""
    info "${C_BOLD}失败明细:${C_OFF}"
    local line s n m
    for line in "${fail_detail[@]}"; do
      IFS='|' read -r s n m <<< "$line"
      err "  $s  $n  $m"
    done
    info ""
    warn "失败的设备不影响其他设备，可单独重跑: -s <序列号> <APK目录>"
  fi

  [ "$fail_n" -gt 0 ] && return 1
  return 0
}

# 监听模式：轮询 adb devices，发现新设备就自动安装
watch_mode() {
  local -A seen
  local first=1
  info "${C_BOLD}监听模式已启动${C_OFF}  间隔 ${WATCH_INTERVAL}s  Ctrl+C 退出"
  info "  等待设备插入..."
  trap 'info ""; info "监听已停止"; exit 0' INT TERM

  while true; do
    local d
    # 收集当前在线设备
    local -A online
    while IFS= read -r d; do [ -n "$d" ] && online["$d"]=1; done < <(get_devices)

    # 首次运行时：把已在线设备也当作新设备装一遍（可注释掉改为只装新插入的）
    for d in "${!online[@]}"; do
      if [ -z "${seen[$d]:-}" ]; then
        seen["$d"]=1
        if [ "$first" = "1" ]; then
          info "[$(date '+%H:%M:%S')] 已在线设备 $d，执行安装"
        else
          info "[$(date '+%H:%M:%S')] 检测到新设备 $d，执行安装"
        fi
        install_all "$d" || true
      fi
    done
    first=0

    # 设备拔出后从记录移除，下次插上会重新安装
    for d in "${!seen[@]}"; do
      [ -z "${online[$d]:-}" ] && unset 'seen[$d]'
    done

    sleep "$WATCH_INTERVAL"
  done
}

main() {
  case "${1:-}" in
    --help|-h) usage; exit 0 ;;
    --watch)
      shift
      while [ $# -gt 0 ]; do
        case "$1" in
          -s|--serial) SERIAL="${2:-}"; shift 2 ;;
          -j|--jobs) JOBS="${2:-1}"; shift 2 ;;
          --interval) WATCH_INTERVAL="${2:-3}"; shift 2 ;;
          --force) FORCE=1; shift ;;
          --no-version-check) NO_VERSION_CHECK=1; shift ;;
          --dry-run) DRY_RUN=1; shift ;;
          --launch) LAUNCH=1; shift ;;
          *) APK_TARGET="$1"; shift ;;
        esac
      done
      [ -z "$APK_TARGET" ] && APK_TARGET="$DEFAULT_APK_DIR"
      resolve_apks "$APK_TARGET" || exit 1
      watch_mode; exit 0 ;;
    --list)
      shift
      while [ $# -gt 0 ]; do
        case "$1" in
          -s|--serial) SERIAL="${2:-}"; shift 2 ;;
          *) shift ;;
        esac
      done
      list_devices; exit 0 ;;
    --check)
      shift
      while [ $# -gt 0 ]; do
        case "$1" in
          -s|--serial) SERIAL="${2:-}"; shift 2 ;;
          -j|--jobs) JOBS="${2:-1}"; shift 2 ;;
          *) PKG="$1"; shift ;;
        esac
      done
      check_versions "$PKG"; exit 0 ;;
    --downgrade)
      shift
      DOWNGRADE=1
      while [ $# -gt 0 ]; do
        case "$1" in
          -s|--serial) SERIAL="${2:-}"; shift 2 ;;
          -j|--jobs) JOBS="${2:-1}"; shift 2 ;;
          *) if [ -z "$PKG" ]; then PKG="$1"; else APK_TARGET="$1"; fi; shift ;;
        esac
      done
      [ -z "$PKG" ] || [ -z "$APK_TARGET" ] && { err "--downgrade 需要 <包名> <APK>"; usage; exit 1; }
      [ -d "$APK_TARGET" ] && { err "--downgrade 只接受单个 APK 文件"; exit 1; }
      APK_LIST=("$APK_TARGET")
      install_all; exit $? ;;
    -s|--serial) SERIAL="${2:-}"; shift 2 ;;
    -j|--jobs) JOBS="${2:-1}"; shift 2 ;;
    --force) FORCE=1; shift ;;
    --no-version-check) NO_VERSION_CHECK=1; shift ;;
    --dry-run) DRY_RUN=1; shift ;;
    --launch) LAUNCH=1; shift ;;
    "") APK_TARGET="$DEFAULT_APK_DIR" ;;
    *) APK_TARGET="$1"; shift ;;
  esac
  # 解析剩余选项；路径参数（含空格）统一收集
  while [ $# -gt 0 ]; do
    case "$1" in
      -s|--serial) SERIAL="${2:-}"; shift 2 ;;
      -j|--jobs) JOBS="${2:-1}"; shift 2 ;;
      --force) FORCE=1; shift ;;
      --no-version-check) NO_VERSION_CHECK=1; shift ;;
      --dry-run) DRY_RUN=1; shift ;;
      --launch) LAUNCH=1; shift ;;
      -*) warn "忽略未知参数: $1"; shift ;;
      *) APK_TARGET="$1"; shift ;;
    esac
  done
  [ -z "$APK_TARGET" ] && APK_TARGET="$DEFAULT_APK_DIR"
  resolve_apks "$APK_TARGET" || exit 1
  install_all
}

main "$@"
