#!/usr/bin/env bash
# 从头重新生成《基坑》的全部静态美术资产：贴图 -> 模型 -> 检查 + 预览 -> 清单。
#
#   BLENDER_PY=/path/to/python-with-bpy  PH_CACHE=/path/to/polyhaven-cache  ./build_all.sh
#
# BLENDER_PY：装了 bpy（Blender 5.x）的 Python；PH_CACHE：Poly Haven 下载缓存目录（没有就自动下载，只当数据读）。
# 可以只跑某一步：./build_all.sh textures | models | previews | docs
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/../.." && pwd)"
BLENDER_PY="${BLENDER_PY:?请设置 BLENDER_PY（带 bpy 的 python）}"
PH_CACHE="${PH_CACHE:-$HOME/.cache/foundationpit-polyhaven}"
SYS_PY="${SYS_PY:-python3}"
RES="$ROOT/Assets/FoundationPit/Resources/FoundationPit"
TEX="$RES/Textures"
MODELS="$RES/Models"
PREV="$ROOT/Docs/ArtPreview"
STEP="${1:-all}"
mkdir -p "$TEX" "$MODELS" "$PREV" "$PH_CACHE"
cd "$HERE"   # 注意：Poly Haven 缓存不要放在这个目录里

if [[ "$STEP" == all || "$STEP" == textures ]]; then
  "$SYS_PY" -I "$HERE/make_textures.py" "$PH_CACHE" "$TEX"
fi
if [[ "$STEP" == all || "$STEP" == models ]]; then
  "$BLENDER_PY" "$HERE/build_models.py" -- "$MODELS" "$TEX"
  "$BLENDER_PY" "$HERE/make_recycler.py" -- "$MODELS" "$TEX"
fi
if [[ "$STEP" == all || "$STEP" == previews ]]; then
  rm -f "$PREV/_stats.json"
  "$BLENDER_PY" "$HERE/render_previews.py" -- "$MODELS" "$TEX" "$PREV"
  "$BLENDER_PY" "$HERE/check_keypoints.py" -- "$MODELS" "$PREV"
fi
if [[ "$STEP" == all || "$STEP" == docs || "$STEP" == previews ]]; then
  "$SYS_PY" -I "$HERE/make_docs.py" "$PREV" "$ROOT/Docs"
fi
