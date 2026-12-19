#!/bin/bash
# 下载 OctopusPLM 所需的 ONNX 模型文件
# 用法：bash scripts/download-models.sh [--mirror]
#
# --mirror                  使用 hf-mirror.com 镜像（国内网络推荐）
# OCTOPUS_MODEL_CACHE_DIR   覆盖缓存目录（默认 ~/.octopus/models）
# 下载一次后长期缓存，重启或重新编译 API 不会重复下载。

set -e

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
CACHE_DIR="${OCTOPUS_MODEL_CACHE_DIR:-$HOME/.octopus/models}"
CACHE_FILE="$CACHE_DIR/clip_vision.onnx"
LEGACY_FILE="$SCRIPT_DIR/../src/OctopusPLM.Api/Models/clip_vision.onnx"
MODEL_SIZE_MB=50  # 小于该阈值视为下载不完整，与后端 MinModelBytes 一致

ORIGIN_URL="https://huggingface.co/Xenova/clip-vit-base-patch32/resolve/main/onnx/vision_model.onnx"
MIRROR_URL="https://hf-mirror.com/Xenova/clip-vit-base-patch32/resolve/main/onnx/vision_model.onnx"

# 解析参数
USE_MIRROR=false
for arg in "$@"; do
  [[ "$arg" == "--mirror" ]] && USE_MIRROR=true
done

DOWNLOAD_URL=$ORIGIN_URL
$USE_MIRROR && DOWNLOAD_URL=$MIRROR_URL

mkdir -p "$CACHE_DIR"

# 迁移旧版：源码 Models 目录里已有的模型复制到稳定缓存
if [ ! -f "$CACHE_FILE" ] && [ -f "$LEGACY_FILE" ]; then
  echo "迁移旧版模型到缓存目录..."
  cp "$LEGACY_FILE" "$CACHE_FILE"
fi

if [ -f "$CACHE_FILE" ]; then
  actual_size=$(du -m "$CACHE_FILE" | cut -f1)
  if [ "$actual_size" -ge "$MODEL_SIZE_MB" ]; then
    echo "✓ CLIP ONNX 模型已缓存（$(du -h "$CACHE_FILE" | cut -f1)），跳过下载"
    echo "  位置：$CACHE_FILE"
    exit 0
  else
    echo "⚠ 模型文件不完整（${actual_size}MB），重新下载..."
    rm -f "$CACHE_FILE"
  fi
fi

echo "下载 CLIP ViT-B/32 ONNX 模型..."
echo "来源：$DOWNLOAD_URL"
echo ""

if command -v curl &>/dev/null; then
  curl -L --progress-bar "$DOWNLOAD_URL" -o "$CACHE_FILE"
elif command -v wget &>/dev/null; then
  wget -q --show-progress "$DOWNLOAD_URL" -O "$CACHE_FILE"
else
  echo "错误：系统中未找到 curl 或 wget，请手动下载："
  echo "  $DOWNLOAD_URL"
  echo "  保存到：$CACHE_FILE"
  exit 1
fi

echo ""
echo "✓ 下载完成：$(du -h "$CACHE_FILE" | cut -f1)"
echo "  缓存位置：$CACHE_FILE"
