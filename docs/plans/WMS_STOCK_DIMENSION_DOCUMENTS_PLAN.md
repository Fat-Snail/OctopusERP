# WMS 单据实体 StockType 与 StockTypes 常量类移除排期（阶段 3.5 专项）

> **编制日期**：2026-12-14
> **范围**：阶段 3.4 核心收尾后明确延后的三项——①9 个单据实体的 `StockType` 快照列；②`StockTypes` 常量类；③前端单据写入表单。
> **定位**：三项均为「低收益 + 高风险」，须按阶段推进，沿用 strangler + 双写 + 兼容 shim 的既有迁移模式。
> **前置已完成**：阶段 3.4 已把分账核心 `WmsInventory.StockType` 降级为 `[NotMapped]` 双维度计算视图，`(StockStatus, CustomsStatus)` 成为唯一权威列；451/451 绿，vue-tsc 通过。
> **口径已拍板（2026-12-14）**：A/B/C 三分法全部认可；**B 类纳入本专项**；先启动 3.5.3 shim。
> **进展（2026-12-14）**：**3.5.3 shim 已落地**——新增 `StockTypeAuthority` 权威类，`StockTypes` 降级为 facade（50 处测试引用零改动），三个头程归集点 + 双维度 `NormalizeHeadway` 统一走新权威，FIX-09 单值/双维度同源；配套 `StockTypeAuthorityShimTests`。见 §5.3。

---

## 一、为什么单独排期（而不是跟着 3.4 一起做）

| 维度 | 分账核心 `WmsInventory`（已做） | 本专项（9 单据 + 常量 + 表单） |
| --- | --- | --- |
| 字段角色 | **分账定位键**，决定库存落在哪条账上 | **业务快照**，记录单据当时针对哪类库存，不参与定位 |
| 单值能否表达 | 不能——`(inspect, bonded)` 等组合单值有无损缺口 | 多数场景能——快照只需 Answer「当时哪一类」 |
| 收益 | 高：修复保税不良品等错分账 | 低：不改正确性，只统一表达口径 |
| 风险面 | 中：集中在 1 张表 + 8 个服务 | 高：11 个实体 + 13 个前端文件 + FIX-09 权威口径 + 约 30 个测试文件 |

结论：核心权威已经收敛到双维度，剩下的改动是**表达层统一**而非正确性修复。贸然大爆炸式删列，会把 FIX-09「头程未声明属性不误标完税」的权威口径和一大批测试断言同时打翻，收益不抵风险。因此独立排期、分阶段推进。

---

## 二、范围清单

### 2.1 九个单据实体（`Persistence/Entities.cs`）

> 政策文档 §1.2 的「11 个承载实体」= 核心 `WmsInventory` + 台账 `WmsBondedLedger`（3.2 已加 `[NotMapped]` 派生列，append-only 流水，不参与定位，保持不动）+ 下列 9 个。

| # | 实体 | StockType 语义 | 默认值 | 主要写入服务 | 是否驱动过账分账 | 建议目标形态 |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | `WmsAsn` | 预约到货属性（CB-11） | `duty_paid` | `AsnService` | **是**（收货过账目标） | 双维度列 + 双写 |
| 2 | `WmsHeadwayShipment` | 头程在途属性（FIX-09 权威来源） | `unknown` | `HeadwayService` | 是（在途归集） | **特殊**：保留权威口径，见 §3 |
| 3 | `WmsTransfer` | 调拨目标属性（CB-11 不得跨属性） | `duty_paid` | `InventoryPushService` | **是**（跨仓过账） | 双维度列 + 双写 |
| 4 | `WmsInboundOrder` | 入库过账目标属性（CB-11） | `duty_paid` | `InboundService` | **是**（过账目标） | 双维度列 + 双写 |
| 5 | `WmsOutboundOrder` | 出库消耗属性（CB-11 只消耗同类） | `duty_paid` | `OutboundService` | **是**（消耗源） | 双维度列 + 双写 |
| 6 | `WmsStocktake` | 盘点范围属性（CB-14） | `duty_paid` | `StocktakeService` | 否（筛选范围） | 保留单值快照，跟随明细 |
| 7 | `WmsStocktakeItem` | 盘点明细属性 | `duty_paid` | `StocktakeService` | 否 | 保留单值快照，跟随主单 |
| 8 | `WmsSerialNumber` | 序列号库存属性 | `duty_paid` | `SerialLabelService` | 否 | 保留单值快照 |
| 9 | `WmsReplenishmentSuggestion` | 补货建议属性 | `duty_paid` | `ReplenishmentService` | 否 | 保留单值快照 |

### 2.2 `StockTypes` 常量类（`Services/StockLedgerService.cs`）

| 成员 | 用途 | 迁移难点 |
| --- | --- | --- |
| `DutyPaid` / `Bonded` / `Inspect` / `Defect` / `Return` | 5 个白名单常量 | 直接迁到新常量类即可 |
| `Unknown` | FIX-09 头程未声明占位，**不在 `All` 白名单** | 语义特殊，不能并进白名单 |
| `All` / `Normalize` / `IsValid` | 归一化与校验 | 需保持大小写不敏感、空值→`duty_paid` 现状 |
| `NormalizeForHeadway` | **FIX-09 头程属性唯一权威口径**（头程单声明优先，空/非法→`unknown`，绝不默认完税、不用 ASN 反推） | 最高风险：三个归集点（`CrossBorderStockService` / `InventoryService` / `HeadwayService`）共用，误改会造成同批头程在不同视图落到不同属性 |

**引用规模**：测试目录 `StockTypes.*` 常量引用 **50 处**（`NormalizeForHeadway` 7 处、`Unknown` 10 处）；政策文档估计约 30 个测试文件直接断言 StockType 相关语义。物理删除必须靠 shim 过渡，不能一次性改完。

### 2.3 前端单据写入点

| 文件 | 形态 | 处理 |
| --- | --- | --- |
| `views/asn/AsnView.vue` | 新建/编辑 form 提交 `stockType`（默认 `duty_paid`） | 随 ASN 实体迁双维度 |
| `views/headway/HeadwayView.vue` | 新建 form（默认 `unknown`）+ 下拉选择 + 编辑回填 `row.stockType` | 随头程权威口径迁，保留 `unknown` 选项 |
| `views/stocktake/StocktakeView.vue` | 仅为筛选条件 `stockTypeFilter`，非写入 | 低优先，追加双维度筛选即可 |
| `api/{asn,headway,stocktake}/types.ts` | DTO 类型字段 `stockType: string` | 增加双维度可选字段，`stockType` 保留兼容 |

---

## 三、核心决策：不是 9 个都要双维度化（本专项第一输入）

3.4 已经证明——**只有参与分账定位的字段才必须升级为双维度**。9 个单据据此分三类：

- **A 类·过账驱动（4 个）：ASN / 入库 / 出库 / 调拨**
  这些单据的属性会决定库存过账到哪一类。3.4 后库存主表已按双维度定位，若这些单据仍只写单值，在保税仓质量类场景（如 `(inspect, bonded)`）会与库存主表分裂。建议加真实 `StockStatus` / `CustomsStatus` 列 + 双写，是最值得做的一组。

- **B 类·纯快照（4 个）：盘点主单 / 盘点明细 / 序列号 / 补货建议**
  只记录「当时针对哪类库存」，不参与定位。建议**保留单值 `StockType`**，不Push加列；仅统一常量来源（不再硬编码字符串）。收益极低，排最后甚至可以不删。

- **C 类·特殊（1 个）：头程 `WmsHeadwayShipment`**
  `unknown` 是业务语义（未声明 ≠ 完税），不是维度缺失。双维度化必须先定义「头程未声明属性」在 `(StockStatus, CustomsStatus)` 下的落点，否则会破坏 FIX-09。**建议保留 `StockType` 作为头程权威字段，仅把 `NormalizeForHeadway` 迁到新权威类**，不做双维度拆分。

> **口径结论（2026-12-14 已拍板）**：A/B/C 三分法**全部认可**；C 类接受头程永久保留单值权威；**B 类纳入本专项**（虽保留单值快照，但常量来源统一到权威类、纳入迁移管理）。口径前提已满足，3.5.3 先行完成，后续 3.5.1/3.5.2 按里程碑推进。

---

## 四、目标形态与迁移原则

1. **权威收敛**：双维度 `(StockStatus, CustomsStatus)` 是库存唯一权威；A 类单据补双维度列表达过账目标，B/C 类保留单值快照但统一常量来源。
2. **strangler 过渡**：加列（ADR-007 自愈）→ 双写 → 幂等回填 → 读取点逐点迁 → 最后移除。禁止一次性删列。
3. **兼容 shim**：`StockTypes` 保留为 facade，内部委托新常量类（`StockStatuses` / `CustomsStatuses` / 新的 headway 权威方法），让 50 处测试引用零改动先行；待调用方清空后再删 shim。
4. **IStockTyped 扩展**：A 类实体实现统一契约，复用 `StockDimensionMapper` 做单值↔双维度派生，D3 regime 修正规则与 3.4 同源。
5. **零破坏**：过渡期所有旧 `stockType` 入参 / DTO 字段继续可用，读取点保留兼容字段。

---

## 五、阶段拆解

### 3.5.0 口径拍板（前置，无代码）

| 交付物 | 内容 | 验收标准 |
| --- | --- | --- |
| 口径结论 | 确认 §3 的 A/B/C 三分法；确认头程永久保留单值权威；确认 B 类是否纳入本专项 | 三项均有明确书面结论 |

### 3.5.1 A 类四单据加双维度（中风险）

| 交付物 | 内容 | 验收标准 |
| --- | --- | --- |
| 实体 + ADR-007 | ASN/入库/出库/调拨 加 `StockStatus`/`CustomsStatus` + 自愈列 | 存量库重启自动补列测试通过 |
| 双写 + 回填 | 复用 `SaveChanges` 派生链，按仓库 `CustomsRegime` 回填（幂等） | 重复回填幂等；`(inspect, bonded)` 不丢监管维度 |
| 写入服务迁移 | `AsnService`/`InboundService`/`OutboundService`/`InventoryPushService` 写双维度并保留单值兼容 | 现有单据流程零回归 |
| 单测 | A 类双写/回填/保税质量类派生 | 新增测试全绿，451 基线不回归 |

### 3.5.2 读取点 + 前端表单（中风险）

| 交付物 | 内容 | 验收标准 |
| --- | --- | --- |
| 读取迁移 | A 类单据详情/列表输出双维度，保留 `stockType` 兼容字段 | 前端展示「质量 · 监管」双标签 |
| 前端表单 | ASN 表单提交双维度；头程表单保留 `unknown` 选项并迁权威方法；盘点追加双维度筛选 | vue-tsc 通过；头程未声明属性仍落 `unknown` |
| DTO | `api/*/types.ts` 加双维度可选字段，`stockType` 保留兼容 | 旧数据回退单值标签 |

### 3.5.3 StockTypes 降级为 shim（低风险）— ✅ 已完成（2026-12-14）

| 交付物 | 内容 | 验收标准 |
| --- | --- | --- |
| 新权威类 | `Services/StockDimensions.cs` 新增 `StockTypeAuthority`：6 常量 + `All` + `Normalize`/`IsValid`/`NormalizeForHeadway`（FIX-09 唯一权威口径） | 权威类独立承载全部语义 |
| shim facade | `StockLedgerService.cs` 的 `StockTypes` 改为纯委托：常量用 `const` 别名、`All` 共享同一实例、方法转发；**不加 `[Obsolete]`**（避免 50 处引用触发编译警告/fail） | 50 处既有引用零改动即可编译 |
| 归集点迁移 | `HeadwayService`（写入 2 处）、`InventoryService`、`CrossBorderStockService` 的 `NormalizeForHeadway` 改指 `StockTypeAuthority` | 三个头程归集点统一走新权威方法 |
| 双维度同源 | `StockDimensionMapper.NormalizeHeadway` 改为委托 `FromStockType(Authority.NormalizeForHeadway(...))`，消除单值/双维度双口径 | 单值与双维度路径逐值同源 |
| 测试 | 新增 `StockTypeAuthorityShimTests`：shim 常量/方法等价、FIX-09 未声明归 unknown 不回归、两条路径同源 | 全绿，451 基线不回归 |

- **实测**：新增 29 例，WMS 全量 **480/480** 通过；前端本轮零改动，`vue-tsc` 通过（EXIT=0）。
- **坑**：shim 常量等价性测试最初用反射按 `expected.ToUpperInvariant()` 取字段名（如 `duty_paid`→`DUTY_PAID`），但 C# 常量实际是 PascalCase（`DutyPaid`），6 例反射失败；改为直接逐对断言后全绿——生产代码始终是好的，仅测试反射键写错。

> 本阶段零前端改动（仅后端权威类 + shim + 测试）。下一步 M2 启动 3.5.1 A 类四单据双维度。

### 3.5.4 物理删列 + 删 shim（高风险，终态）

| 交付物 | 内容 | 验收标准 |
| --- | --- | --- |
| 删列 | A 类单据删 `StockType` 物理列（降级 `[NotMapped]` 计算视图，同 3.4）；B/C 类按拍板结果处理 | 存量库物理列由 ADR-007 保留、EF 不读，可回滚 |
| 删 shim | 50 处引用清零后删 `StockTypes` | 全量测试 + vue-tsc 通过 |

---

## 六、里程碑顺序

| 顺序 | 阶段 | 前置条件 | 相对工作量 | 收益/风险 |
| --- | --- | --- | --- | --- |
| M0 | 3.5.0 口径拍板 | 无，可立即确认 | 极小 | — |
| M1 | 3.5.3 shim 前置（先把权威方法迁新类，不动 50 处测试） | M0 | 小 | 中/低——先锁死 FIX-09 口径 |
| M2 | 3.5.1 A 类四单据双维度 | M0 + M1 | 中 | 中/中 |
| M3 | 3.5.2 读取 + 前端 | M2 | 中 | 中/中 |
| M4 | 3.5.4 删列 + 删 shim | M2/M3 全稳 + 复核清单确认 | 中-高 | 低/高——本专项最高风险 |

**关键原则**：M0 不等待任何外部输入，只需业务拍板；M1 优先于删列，因为先把 FIX-09 权威口径迁到稳定载体，能独立锁死最高风险点；M4 严格放到最后，且必须等复核清单确认。

---

## 七、风险与约束

- **FIX-09 红线**：任何阶段都不得把头程未声明属性默认成 `duty_paid`，不得用关联 ASN 反推；`unknown` 必须保持显式占位且不进白名单。
- **不伪造维度**：A 类单据未回填的双维度列不得用兜底值伪装成已声明；读取点须整对回退单值（沿用 3.2 `StockDimensionReader` 规则）。
- **回归底线**：每阶段跑 WMS 全量（当前基线 451/451）+ 前端 vue-tsc，不允许以口径统一破坏既有跨境闭环。
- **独立提交**：每阶段单独 commit，便于审阅与回滚；沿用 pre-commit 对 lock 文件的门禁。
- **只 commit 不 push**：本仓库按既有约定，完成后由用户手动 `git push origin main`。

---

## 八、待你确认的输入

1. **三分法是否认可**（§3）：A 类 4 个双维度化、B 类 4 个保留单值、C 类头程永久单值权威？
2. **B 类是否纳入本专项**：若认可「只统一常量来源、不删列」，可把 M4 风险大幅降低。
3. **`StockTypes` 终态**：是否必须物理删除类？若可接受长期保留 facade，M4 可只删 A 类物理列、不动 shim。
4. **推进深度**：本轮只保留排期，还是先启动 M1（迁权威方法 + shim，不动 50 处测试）？
