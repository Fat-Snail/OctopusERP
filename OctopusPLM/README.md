# OctopusPLM — 部署与测试指南

商品生命周期管理系统（PLM），包含以图搜商品（CLIP 视觉向量搜索）功能。

---

## 目录

- [环境要求](#环境要求)
- [快速启动（开发）](#快速启动开发)
- [以图搜商品：环境搭建](#以图搜商品环境搭建)
  - [1. 下载 CLIP ONNX 模型](#1-下载-clip-onnx-模型)
  - [2. 向量索引（无需额外服务）](#2-向量索引无需额外服务)
- [配置说明](#配置说明)
- [构建与运行](#构建与运行)
- [测试以图搜商品](#测试以图搜商品)
- [生产部署注意事项](#生产部署注意事项)

---

## 环境要求

| 依赖 | 版本 | 用途 |
|---|---|---|
| .NET SDK | 10.0+ | 后端运行时 |
| Node.js | 18+ | 前端构建 |
| npm | 9+ | 前端包管理 |

> **以图搜商品**无需 Docker、Qdrant 或任何外部服务：CLIP 模型以 ONNX 格式直接在 .NET 运行时内推理，
> 向量索引以单个二进制文件保存在本机（`~/.octopus/vector/plm_vectors.bin`）。

---

## 快速启动（开发）

```bash
# 1. 克隆仓库（在父目录 test-cc-umc 下）
git clone <repo-url>

# 2. 进入 PLM 后端
cd OctopusPLM

# 3. 还原依赖并启动（数据库自动创建 + 种子数据自动填充）
cd src/OctopusPLM.Api
dotnet run
# API 默认监听 http://localhost:5003
# Swagger UI: http://localhost:5003/swagger

# 4. 启动前端（另开终端）
cd ../../web/OctopusPLM.Web
npm install
npm run dev
# 前端默认监听 http://localhost:5175

# 或通过 .NET Aspire 一键启动所有服务（推荐）
cd ../../aspire/OctopusAspire.AppHost
dotnet run
```

---

## 以图搜商品：环境搭建

以图搜商品基于 **CLIP ViT-B/32**（ONNX 格式）+ **本地向量索引**（不依赖 Qdrant / Docker）。  
首次使用只需下载 CLIP 模型：

### 1. 下载 CLIP ONNX 模型

模型默认缓存到 `~/.octopus/models/clip_vision.onnx`。下载一次后长期复用，重启或重新编译 API 不会重复下载。可用环境变量 `OCTOPUS_MODEL_CACHE_DIR` 或配置 `Vector:ModelCacheDir` 覆盖缓存目录。旧版写在 `src/OctopusPLM.Api/Models/` 的模型会在启动时自动迁移到缓存。

**方式 A：命令行下载（推荐）**

```bash
cd OctopusPLM
bash scripts/download-models.sh            # 官方源
bash scripts/download-models.sh --mirror   # 国内镜像
```

**方式 B：管理页面下载**

用管理员账号登录 PLM，进入「系统设置 → CLIP 模型管理」，选择官方源或镜像源下载。下载完成后自动热加载，无需重启；状态卡片会显示缓存路径。

**方式 C：浏览器手动下载**

访问 `https://huggingface.co/Xenova/clip-vit-base-patch32/resolve/main/onnx/vision_model_quantized.onnx`（量化版约 85MB），下载后放到 `~/.octopus/models/clip_vision.onnx`。三位一体兼容：官方源 / hf-mirror / ModelScope 任一可达即可，应用内下载会自动逐个回退。

**验证缓存**

```bash
ls -lh ~/.octopus/models/clip_vision.onnx
```

> **关于模型版本选择：**
> - `vision_model_quantized.onnx`（59 MB）：int8 量化，速度最快，精度略低，**推荐用于开发和生产**
> - `vision_model.onnx`（约 170 MB）：fp32 全精度，精度最高，适合对精度要求高的场景
>
> 两个版本均支持 Apple Silicon CoreML 加速（M1/M2/M3/M4 系列芯片自动启用 Neural Engine）。

---

### 2. 向量索引（无需额外服务）

无需部署 Qdrant 或任何外部服务。PLM 进程内自带本地向量索引：

- 向量文件默认保存于 `~/.octopus/vector/plm_vectors.bin`，重启自动加载
- 商品向量化（保存商品 / 批量向量化）时自动写入，原子替换文件，无需手动维护
- 检索为本地余弦相似度计算，万级商品规模下单次查询在毫秒级
- 可用配置 `Vector:StoreDir` 或环境变量 `OCTOPUS_VECTOR_STORE_DIR` 修改保存目录
- 删除该文件即可清空索引，之后调用 `/api/product/vectorize-all` 重建

---

## 配置说明

`src/OctopusPLM.Api/appsettings.json`：

```json
{
  "Vector": {
    "ModelCacheDir": "",
    "StoreDir": ""
  }
}
```

| 配置项 | 默认值 | 说明 |
|---|---|---|
| `Vector:ModelCacheDir` | `~/.octopus/models` | CLIP 模型缓存目录（等价 `OCTOPUS_MODEL_CACHE_DIR`） |
| `Vector:StoreDir` | `~/.octopus/vector` | 本地向量索引目录（等价 `OCTOPUS_VECTOR_STORE_DIR`） |

生产环境通过环境变量覆盖：

```bash
export Vector__StoreDir=/data/octopus/vector
```

---

## 构建与运行

```bash
# 后端构建
cd OctopusPLM
dotnet build

# 运行测试
dotnet test

# 发布（生产构建）
dotnet publish src/OctopusPLM.Api/OctopusPLM.Api.csproj \
  -c Release -o ./publish
# 注意：Models/clip_vision.onnx 会自动复制到发布目录
```

---

## 测试以图搜商品

### 步骤一：为商品建立向量索引

首次运行或新增商品后，需要触发向量化（将商品主图转换为 CLIP 向量写入本地向量索引）。

**批量向量化所有商品：**

```bash
curl -X POST http://localhost:5003/api/product/vectorize-all
```

预期返回：
```json
{
  "code": 200,
  "msg": "批量向量化完成：12 成功 / 0 失败",
  "data": { "total": 12, "successCount": 12, "failCount": 0 }
}
```

**向量化单个商品：**

```bash
curl -X POST http://localhost:5003/api/product/{商品ID}/vectorize
```

> **说明：** 向量化需要商品有主图 URL（`mainImage` 字段不为空）。  
> API 会下载图片 → 运行 CLIP 推理（约 50–200ms）→ 写入本地向量索引。

---

### 步骤二：前端页面测试

1. 打开 PLM 前端：http://localhost:5175
2. 登录后进入「商品列表」
3. 点击右上角「以图搜商品」按钮
4. 上传任意商品图片（支持拖拽）
5. 点击「搜索相似商品」

搜索速度约 0.2–1 秒（含网络传输）。

---

### 步骤三：API 直接测试

```bash
# 准备一张测试图片
# 用 curl 调用以图搜商品接口
curl -X POST "http://localhost:5003/api/product/search/image?limit=5" \
  -F "image=@/path/to/your/image.jpg"
```

预期返回：
```json
{
  "code": 200,
  "msg": "ok",
  "data": {
    "queryDescription": "",
    "items": [
      {
        "score": 0.923,
        "imageDescription": "",
        "product": {
          "productId": 1,
          "productName": "iPhone 15 Pro",
          "categoryName": "手机",
          "minPrice": 7999,
          "maxPrice": 9999,
          "totalStock": 100
        }
      }
    ]
  }
}
```

**分数说明：**

| 分数范围 | 含义 | 颜色标记 |
|---|---|---|
| 0.6 以上 | 高度相似 | 绿色 |
| 0.35–0.60 | 较为相似 | 蓝色 |
| 0.20–0.35 | 低度相似 | 黄色 |
| 0.20 以下 | 已过滤，不返回 | — |

---

## 技术架构

```
用户上传图片
     │
     ▼
OctopusPLM.Api（.NET 10）
     │
     ├─ SixLabors.ImageSharp
     │   └─ Resize 到 224×224，归一化（CLIP 标准参数）
     │
     ├─ Microsoft.ML.OnnxRuntime
     │   ├─ 加载 clip_vision.onnx（CLIP ViT-B/32，量化版 59MB）
     │   ├─ CoreML EP（Apple Silicon 自动启用 Neural Engine 加速）
     │   └─ 推理输出：512 维 float32 向量
     │
     └─ LocalVectorStore（本地文件）
         ├─ 文件：~/.octopus/vector/plm_vectors.bin（512 维 float32）
         └─ 搜索：余弦相似度线性扫描，阈值 0.20
```

**与旧方案对比：**

| | 旧方案 | 新方案（当前）|
|---|---|---|
| 搜索耗时 | 10–30 秒 | 0.2–1 秒 |
| AI 模型 | gemma4:e4b（8B LLM）+ nomic-embed-text | CLIP ViT-B/32（视觉编码器）|
| 中间步骤 | 图片 → 文字描述 → 文字向量 | 图片 → 视觉向量（端到端）|
| 额外依赖 | Ollama（需常驻进程）| 无（纯 .NET 推理 + 本地向量索引）|
| 模型大小 | ~5 GB（LLM）| 59 MB（ONNX 量化）|

---

## 生产部署注意事项

### 1. CLIP 模型文件

`clip_vision.onnx` 体积较大，放在用户级缓存目录 `~/.octopus/models/`，不在 Git 仓库内，建议：
- 通过 `scripts/download-models.sh` 在部署阶段下载一次，后续启动自动复用
- 或挂载内网文件服务器上的模型到 `OCTOPUS_MODEL_CACHE_DIR` 指定目录
- 缓存文件小于 50 MB 视为不完整，会自动重新下载

CI/CD 下载示例：
```bash
cd OctopusPLM
bash scripts/download-models.sh --mirror
```

### 2. 向量索引持久化

向量索引默认保存在 API 运行用户主目录下的 `~/.octopus/vector/plm_vectors.bin`，多实例/容器部署时：

- 用 `Vector__StoreDir` 指向持久化磁盘目录
- 将目录纳入备份；迁移机器时随文件一起带走即可，无需重新向量化
- 删除该文件＝清空索引，需重新调用 `/api/product/vectorize-all`

### 3. 重新向量化场景

以下情况需重新调用 `/api/product/vectorize-all`：
- 首次部署
- 向量索引文件丢失或损坏
- 商品主图批量更换

### 4. Apple Silicon vs x86 服务器

| 平台 | ONNX 执行引擎 | 单图推理时间 |
|---|---|---|
| Apple Silicon（M系列）| CoreML（Neural Engine）| ~50–100 ms |
| Linux x86-64（无 GPU）| CPU（MLAS）| ~150–400 ms |
| Linux x86-64（NVIDIA GPU）| CUDA EP | ~10–30 ms |

Linux 服务器启用 CUDA 加速：安装 `Microsoft.ML.OnnxRuntime.Gpu` 替换 `Microsoft.ML.OnnxRuntime`，其余代码不变。
