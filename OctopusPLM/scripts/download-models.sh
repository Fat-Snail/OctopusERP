#!/bin/bash
# 下载 OctopusPLM 所需的 ONNX 模型文件
# 用法：bash scripts/download-models.sh [--mirror]
#
# --mirror                  使用 hf-mirror.com 镜像（国内网络推荐）
# 缓存目录优先级（与 restart.sh / VectorService 一致）：
#   Vector__ModelCacheDir      对应后端配置 Vector:ModelCacheDir，最高优先级
#   OCTOPUS_MODEL_CACHE_DIR    通用环境变量回退
#   默认                       ~/.octopus/models
# 下载一次后长期缓存，重启或重新编译 API 不会重复下载。

set -e

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
CACHE_DIR="${Vector__ModelCacheDir:-${OCTOPUS_MODEL_CACHE_DIR:-$HOME/.octopus/models}}"
CACHE_FILE="$CACHE_DIR/clip_vision.onnx"
LEGACY_FILE="$SCRIPT_DIR/../src/OctopusPLM.Api/Models/clip_vision.onnx"
MODEL_SIZE_MB=50  # 小于该阈值视为下载不完整，与后端 MinModelBytes 一致

MODEL_FILE="vision_model_quantized.onnx"  # 量化版约 85MB，下载更快更稳
ORIGIN_URL="https://huggingface.co/Xenova/clip-vit-base-patch32/resolve/main/onnx/$MODEL_FILE"
MIRROR_URL="https://hf-mirror.com/Xenova/clip-vit-base-patch32/resolve/main/onnx/$MODEL_FILE"
MS_URL="https://www.modelscope.cn/models/Xenova/clip-vit-base-patch32/resolve/master/onnx/$MODEL_FILE"

# 解析参数
USE_MIRROR=false
for arg in "$@"; do
  [[ "$arg" == "--mirror" ]] && USE_MIRROR=true
done

if $USE_MIRROR; then
  DOWNLOAD_URLS=("$MIRROR_URL" "$ORIGIN_URL" "$MS_URL")
else
  DOWNLOAD_URLS=("$ORIGIN_URL" "$MIRROR_URL" "$MS_URL")
fi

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

echo "下载 CLIP ViT-B/32 ONNX 量化模型（约 85MB）..."
echo "将依次尝试 ${#DOWNLOAD_URLS[@]} 个源，任一成功即停止"
echo ""

DOWNLOADED=false
for url in "${DOWNLOAD_URLS[@]}"; do
  echo "→ 尝试：$url"
  if command -v curl &>/dev/null; then
    curl -fL --retry 2 --connect-timeout 20 --progress-bar "$url" -o "$CACHE_FILE" && DOWNLOADED=true
  elif command -v wget &>/dev/null; then
    wget -q --show-progress "$url" -O "$CACHE_FILE" && DOWNLOADED=true
  else
    echo "错误：系统中未找到 curl 或 wget，请手动下载："
    echo "  $url"
    echo "  保存到：$CACHE_FILE"
    exit 1
  fi

  if $DOWNLOADED; then
    actual_size=$(du -m "$CACHE_FILE" | cut -f1)
    if [ "$actual_size" -ge "$MODEL_SIZE_MB" ]; then
      break
    fi
    echo "⚠ 文件不完整（${actual_size}MB），尝试下一个源"
    DOWNLOADED=false
    rm -f "$CACHE_FILE"
  fi
done

if ! $DOWNLOADED; then
  echo "✗ 所有模型源均下载失败，请检查网络/代理后重试"
  exit 1
fi

echo ""
echo "✓ 下载完成：$(du -h "$CACHE_FILE" | cut -f1)"
echo "  缓存位置：$CACHE_FILE"
