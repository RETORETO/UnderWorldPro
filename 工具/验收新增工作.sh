#!/usr/bin/env bash
# 统一交付入口；普通 build-and-test.sh 仍可用于定向调试。
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
if [ "$#" -lt 3 ]; then
  echo "用法: bash 工具/验收新增工作.sh <运行号> --base <任务基线SHA>" >&2
  exit 2
fi
RUN_ID="$1"
shift
exec python 工具/规则契约.py accept-work --run-id "$RUN_ID" "$@"
