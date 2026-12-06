# 零售 To-C 商品商场设计方案

> **范围**：在零售域（OctopusRetail）新增一个**小型 To-C 商品商场**——
> 店主侧做「商品管理 + 上架 + 库存锁定」，顾客侧做「登录后浏览在售商品」。
> **不做**购物车、下单、支付、客服。
>
> **核心结论**：采用**方案 A**——以 Retail 作为商场主域，跨系统调用 **PLM（商品主数据）**
> 与 **WMS（库存）**；库存事实在 WMS，Retail 只存可售快照。
> 顾客身份**复用租户内已登录成员**（不做独立消费者体系）。
>
> **关键对接点（已代码核实）**：
> - PLM 只持有商品主数据，**不持有库存**：`Product`/`ProductSku`（含 Price/Barcode/销售属性），
>   并提供 `GET /api/product/{id}`、`GET /api/product/{id}/wms-stock`。
> - 库存事实在 WMS：`WmsInventory(Quantity/LockedQuantity)`，`PUT /api/inventory/{id}/freeze {LockedQty}`
>   即冻结接口（`InventoryService.FreezeAsync`）。
> - Retail 现仅有 租户/工作区/成员/邀请，**无商品、库存、订单** → 本功能为绿地。
>   已有 `TenantContext` 多租户、Keycloak JWT 鉴权、`InternalApiSecret`（`X-Internal-Secret`）内部调用约定。

---

## 1. 目标与非目标

**目标**
- 店主可**自主添加**商品（本地库存）上架。
- 店主可**从 PLM 选品**，锁定 WMS 库存后上架。
- 店主可改价、改资料、改可售量、下架（并释放 WMS 冻结）。
- 租户内已登录成员可**浏览在售商品与可售量**（只读）。

**非目标（首版不做）**
- 购物车、下单、支付/收银、订单管理、顾客评价、优惠券、物流。
- 独立消费者用户体系（顾客 = 租户内成员）。
- 跨租户商品共享、多店铺商品库。

---

## 2. 现状基线

| 能力 | 现状 | 本设计复用/新增 |
|---|---|---|
| 零售身份 | Keycloak JWT + `TenantContext` 多租户 + owner/manager/staff 角色 | 复用 |
| 内部跨系统调用 | `UmcUserClient`/`KeycloakAdminClient` + `InternalApiSecret` | 复用模式，新增 `PlmClient`/`WmsClient` |
| 商品主数据 | PLM `Product`/`ProductSku`，无库存 | 只读引用 |
| 库存 | WMS `WmsInventory` + `freeze` 冻结接口 | 只读定位 + 写冻结 |
| 商场商品/库存/订单 | **无** | 全新，建于 Retail |
| 前端 | retail-web 已有 成员/邀请/工作区 页 | 新增 商品管理 + 商城 页 |

---

## 3. 方案选型

| 方案 | 思路 | 结论 |
|---|---|---|
| **A. Retail 做主域**（采纳） | Retail 建 mall 商品/库存，跨系统调 PLM+WMS | 贴合现有分层，库存事实在 WMS，改动集中 |
| B. PLM 扩展零售商品 | 商场商品建在 PLM | ❌ PLM 职责膨胀，与「PLM 主数据 / WMS 库存」分层冲突 |
| C. 独立 Mall 子服务 | 新建 `OctopusMall` | ❌ 第 11 个服务，Aspire/网关/OIDC 全加，过度设计 |

---

## 4. 数据模型（Retail 新增 2 张表，均带 `TenantId` 行级隔离）

### 4.1 `RetailMallProduct`（商场商品）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | long | 主键 |
| TenantId | string | 租户隔离键 |
| SourceType | string | `self` 自主添加 / `plm` 从 PLM 选品 |
| PlmProductId | long? | plm 来源时指向 PLM 商品 |
| PlmSkuId | long? | plm 来源时指向 PLM SKU |
| Name | string | 商品名 |
| Description | string? | 描述 |
| MainImage | string? | 主图 URL |
| Price | decimal | 售价 |
| CostPrice | decimal? | 成本（来自 PLM 时可带） |
| Barcode | string? | 条码（来自 PLM 时可带） |
| Status | string | `draft` / `listed` / `offline` |
| CreatedBy | string | Keycloak sub |
| CreatedAt / UpdatedAt | DateTime | 时间戳 |

### 4.2 `RetailMallStock`（可售库存快照）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | long | 主键 |
| TenantId | string | 租户隔离键 |
| MallProductId | long | 外键 → RetailMallProduct（级联删） |
| WmsInventoryId | long? | plm 商品指向被冻结的 WMS 库存行；self 为空 |
| ProductCode | string? | WMS 商品编码（快照，便于对账） |
| AvailableQty | decimal | 可售量 = 可购买数量 |
| LockedQty | decimal | plm 商品：WMS 冻结量；self 商品：等于 AvailableQty |
| UpdatedAt | DateTime | 更新时间 |

> **库存口径**：`plm` 商品的 `AvailableQty` 初始 = 调 WMS 冻结的 `LockedQty`；
> 顾客侧只读该快照。`self` 商品的库存是店主直接填写的本地量，不碰 WMS。
> 下架时对 `plm` 商品调 WMS 释放，`self` 商品直接置 offline。

**索引**：`TenantId+Status`（顾客列表）、`TenantId+CreatedBy`、`MallProductId` 唯一。

---

## 5. 接口设计（`MallController`，路由前缀 `api/retail/mall`）

### 5.1 店主侧（需 `manager` / `owner`，复用 `TenantAuthorization` 角色等级）
| 方法 | 路径 | 说明 | 请求 | 响应 |
|---|---|---|---|---|
| GET | `/products` | 商品列表（含库存、状态） | — | 列表 |
| POST | `/products` | 自主添加商品（本地库存） | `{name, description, mainImage, price, availableQty}` | 商品 |
| POST | `/products/from-plm` | 从 PLM 选品 + 锁库存上架 | `{plmProductId, plmSkuId, name, price, lockQty}` | 商品 |
| PUT | `/products/{id}` | 改价/资料/状态 | 字段 | 商品 |
| PUT | `/products/{id}/stock` | 调整可售量 | `{availableQty}` | 库存 |
| POST | `/products/{id}/offline` | 下架并释放 WMS 冻结 | — | 商品 |
| GET | `/products/{id}` | 详情（含库存） | — | 商品 |

### 5.2 顾客侧（租户内**任意已登录成员**，只读，仅返回 `listed`）
| 方法 | 路径 | 说明 |
|---|---|---|
| GET | `/catalog` | 在售商品列表（含可售量） |
| GET | `/products/{id}` | 在售商品详情 |

> 顾客侧复用 `TenantContext.TenantId` 做隔离；管理侧额外校验 `TenantAuthorization.RankOf(role) >= 2`。

---

## 6. 核心数据流

### 6.1 从 PLM 锁定库存上架（最核心链路）
1. 店主选 PLM 商品 → `PlmClient.GetProduct(plmProductId)`（`GET /api/product/{id}`）取主数据与 SKU。
2. 定位该 SKU 的 WMS 库存 → 调 PLM `GET /api/product/{id}/wms-stock`（或 WMS `GET /api/inventory/by-products`）
   得到 `WmsInventoryId` 与可用量。
3. 校验 `lockQty <= 可用量`，否则 **400「库存不足」且不落库**。
4. `WmsClient.Freeze(inventoryId, lockQty)`（`PUT /api/inventory/{id}/freeze {LockedQty}`）。
5. 冻结成功后落库：`RetailMallProduct(sourceType=plm, status=listed)` + `RetailMallStock(available=locked)`。
6. 冻结失败 → **不落库**，返回明确错误（避免「已上架但没锁到库存」）。

### 6.2 自主添加（本地库存）
直接建 `RetailMallProduct(sourceType=self)` + `RetailMallStock(availableQty=填写值, wmsInventoryId=null)`，`status=listed`。不调 WMS。

### 6.3 改可售量
- `self`：直接更新快照。
- `plm`：计算增量 `delta = newQty - currentLocked`；`delta>0` 调 WMS 增量冻结，`delta<0` 调 WMS 释放；成功后更新快照。

### 6.4 下架
- `plm`：调 WMS 释放全部冻结 → `status=offline`。
- `self`：直接 `status=offline`。
- 释放失败：告警，商品置 `offline` 但保留快照，供人工处理（不硬失败、不静默）。

---

## 7. 跨系统客户端与鉴权

- 新增 `PlmClient`、`WmsClient`，用 `IHttpClientFactory` 发起，base url 走配置
  （`Retail:PlmBaseUrl` / `Retail:WmsBaseUrl`，Aspire 注入）。
- 鉴权沿用仓库内部调用约定：请求带 `X-Internal-Secret`（`InternalApiSecret.Resolve`），与 `UmcUserClient` 一致。
- **失败语义**：任何一次跨系统调用失败都返回明确错误，**不写半状态**；仅「下架释放失败」按 §6.4 降级处理。
- 幂等：`from-plm` 以 `(TenantId, PlmSkuId)` 做唯一约束，重复选品返回已有商品，避免重复冻结。

---

## 8. 前端设计（retail-web 内）

- 导航新增两个入口：
  - **「商品管理」**（`/mall/products`）：店主可见（manager/owner）。列表、自主添加、从 PLM 选品上架、改价/改库存、下架。
  - **「商城」**（`/mall`）：租户内任意已登录成员可见。在售商品浏览、详情、可售量。
- 复用 `api/http.ts`、`TenantContext`、OIDC 登录；按角色控制导航可见性。
- PLM 选品用弹窗：输入/搜索 PLM 商品 → 展示 SKU 与 WMS 可用量 → 填锁定量 → 提交。

---

## 9. 错误处理与一致性

| 场景 | 处理 |
|---|---|
| WMS 冻结量 > 可用量 | 400「库存不足」，不落库 |
| PLM/WMS 不可达 | 明确错误，不写半状态 |
| 下架释放失败 | 告警 + 置 offline 保留快照，人工处理 |
| 顾客端越权/跨租户 | 按 `TenantId` 过滤，天然隔离 |
| 并发改量 | 以 WMS 冻结为权威，Retail 快照更新需与冻结结果一致 |

---

## 10. 测试策略（Retail 新增 `MallTests`）

- 自主添加落库；PLM 选品：**用 Mock 的 PlmClient/WmsClient 断言「先冻结、再落库」**，
  且 **冻结失败则不落库**；`(TenantId, PlmSkuId)` 幂等。
- 改量（self / plm 增冻结 / plm 释放）；下架释放。
- 多租户隔离（A 租户不可见 B 租户商品）。
- 顾客端只读：非 manager 也能 `GET /catalog`，但只返回 `listed`；非 `listed` 不可见。
- 沿用 `RetailTestFactory`（内存库 + Guid 库名）。

---

## 11. 目标文件结构（预估行数，单文件 < 300 行、单函数 < 50 行）

| 文件 | 职责 | 预估行 |
|---|---|---|
| `OctopusRetail/src/OctopusRetail.Api/Persistence/Entities.cs` | 新增 2 实体 | +50 |
| `OctopusRetail/src/OctopusRetail.Api/Persistence/RetailDbContext.cs` | 注册 DbSet + 索引 | +30 |
| `OctopusRetail/src/OctopusRetail.Api/Dtos/MallDtos.cs` | 请求/响应 DTO | ~60 |
| `OctopusRetail/src/OctopusRetail.Api/Services/PlmClient.cs` | PLM 只读客户端 | ~80 |
| `OctopusRetail/src/OctopusRetail.Api/Services/WmsClient.cs` | WMS 冻结/释放客户端 | ~80 |
| `OctopusRetail/src/OctopusRetail.Api/Services/MallService.cs` | 核心编排（选品/冻结/快照） | ~250 |
| `OctopusRetail/src/OctopusRetail.Api/Controllers/MallController.cs` | HTTP 编排 | ~120 |
| `OctopusRetail/src/OctopusRetail.Api/Program.cs` | 注册服务 + 配置 | +20 |
| `OctopusRetail/web/OctopusRetail.Web/src/api/mall.ts` | 前端 API | ~60 |
| `OctopusRetail/web/OctopusRetail.Web/src/views/MallManageView.vue` | 商品管理页 | ~250 |
| `OctopusRetail/web/OctopusRetail.Web/src/views/StorefrontView.vue` | 商城浏览页 | ~150 |
| `OctopusRetail/web/OctopusRetail.Web/src/router/index.ts`、`App.vue` | 路由 + 导航 | +40 |
| `OctopusRetail/tests/OctopusRetail.Api.Tests/MallTests.cs` | 回归测试 | ~200 |

---

## 12. 分期任务清单

**P0（最小可演示）**
1. 数据模型：2 实体 + DbContext 注册 + 种子。
2. `PlmClient` / `WmsClient` + 内部密钥调用。
3. `MallService`：自主添加、PLM 选品冻结、改价、下架释放。
4. `MallController` 全部接口。
5. 前端：商品管理页 + 商城浏览页 + 导航。
6. 测试：`MallTests` 核心链路。

**P1（打磨）**
7. 改可售量（plm 增量冻结/释放）与库存不足校验细化。
8. PLM 选品弹窗（搜索 + SKU + WMS 可用量展示）。
9. 释放失败告警与人工处理入口。
10. CI 前端矩阵纳入 retail-web（若已缺）。

**依赖/前置**
- WMS `freeze`、PLM `/product/{id}`、`/product/{id}/wms-stock` 接口稳定可用（已存在）。
- Aspire 注入 `PlmBaseUrl`/`WmsBaseUrl` 与内部密钥配置。

---

## 13. 风险与开放问题
- **库存对账**：Retail 快照与 WMS 冻结的一致性依赖「先冻结后落库」；若 WMS 释放失败需有对账/告警（P1）。
- **PLM/WMS 内部接口鉴权**：需确认这两个服务的读取/冻结端点是否已支持 `X-Internal-Secret`，否则需在对应服务补内部鉴权或复用网关。
- **顾客身份**：首版顾客 = 租户内成员；若后续要「外部消费者」，需另起消费者用户体系（非目标）。
