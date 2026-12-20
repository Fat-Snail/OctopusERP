# 跨境 WMS · P1 执行清单（阶段二，20 项）

> **范围**：从 [CROSS_BORDER_WMS.md](../requirements/CROSS_BORDER_WMS.md) 执行顺序表抽出 **P1（序号 15–34）**，分 B4（15–23）与 B5（24–34）两批。
> **前置**：P0 阶段一 14 项已完成并提交（`5cf3dc8`）。P2（8 项）及所有既有 roadmap 仍后置；**P18 / MySQL 迁移排在所有事项最后**。
> **技术约定**：沿用 ADR-007 列级/建表自愈与 SQLite；平台/物流/清关保持 `simulated` 契约，无凭证可跑通；每个栏目必须有幂等演示数据并进 `SeedDataTests`；提交时排除 8 个历史坏 `package-lock.json`。

## 勾选清单

**B4 · 阶段二前段（序号 15–23）**
- [x] CB-22 轨迹追踪与妥投回写（WMS 事件表/告警 + OMS webhook 幂等接收 + 平台回传；WMS 121/121、OMS 70/70）
- [x] CB-06 计量与材积换算（单位互转、材积重、计费重取大、按商品档案计算；WMS 128/128）
- [x] CB-04 多币种与汇率（日汇率表、双金额台账、FIN 过账 webhook；WMS 133/133）
- [x] CB-08 装箱单与提单（逐箱 SKU、按箱收货回写 ASN、MBL/HBL/AWB；WMS 141/141）
- [x] CB-12 批次/序列号/贴标换标（序列号唯一、FEFO 取号、贴标/换标作业单；WMS 147/147）
- [x] CB-09 报关报检单据（报关单/发票/装箱单/原产地证，监管方式校验与归档；WMS 152/152）
- [x] CB-25 关税与增值税计算（HS 税率表、起征点、DDP/DDU、写入出库单预估；WMS 159/159）
- [x] CB-26 申报要素与禁限运校验（申报完整性 + 电池/液体/粉末/品牌规则拦截；WMS 164/164）
- [x] CB-27 清关状态与异常（申报→查验→放行状态机、扣关/退运/销毁异常单闭环；WMS 170/170）
- [x] B4 验收门禁（全量测试 + 前端构建 + 真实库自愈落库）

**B5 · 阶段二验收（序号 24–34）**
- [x] CB-15 海外仓调拨与补货建议
- [x] CB-17 多渠道库存共享防超卖
- [x] CB-24 出库前拦截 / 合拆单
- [x] CB-29 跨境退货授权 RMA
- [x] CB-30 退货质检分级与二次上架
- [x] CB-32 平台退款/换货/补发联动
- [x] CB-33 仓储计费引擎
- [x] CB-40 权限与数据隔离
- [x] CB-39 事件、审计与告警
- [x] CB-38 单据文档中心
- [x] CB-36 跨境工作台 / 看板
- [x] B5 验收门禁（阶段二完成，才允许进 P2）

**后续（暂不排期）**
- [ ] P2 · 8 项（i18n / FBA / 成本利润 / 门户等）
- [ ] P18 / MySQL 迁移（永远最后）

## B4 新增后端端点

| 项 | 端点 |
|---|---|
| CB-22 | `/api/tracking/labels/{id}/events`、`/api/tracking/alerts`、`/api/tracking/alerts/{id}/close`；OMS `/api/webhook/wms/tracking` |
| CB-06 | `/api/measurement/convert`、`/api/measurement/chargeable`、`/api/measurement/products/{plmId}` |
| CB-04 | `/api/currency/rates`、`/api/currency/convert`、`/api/currency/amounts`、`/api/currency/amounts/{id}/post` |
| CB-08 | `/api/packing/lists`、`/api/packing/lists/{id}/receive-box`、`/api/packing/bills` |
| CB-12 | `/api/serials`、`/api/serials/orders`、`/api/serials/orders/{id}/execute` |
| CB-09 | `/api/customs-documents`、`/generate`、`/{id}/archive` |
| CB-25 | `/api/tax/rates`、`/api/tax/quote`、`/api/tax/quote/outbound/{id}` |
| CB-26 | `/api/compliance/rules`、`/api/compliance/validate` |
| CB-27 | `/api/customs-clearance`、`/{id}/status`、`/exceptions`、`/exceptions/{id}/resolve` |

## 执行约束

1. 顺序：B4 已完成才允许进 B5；批次内按 CROSS_BORDER_WMS.md 第三节依赖拓扑推进。
2. 每批交付：代码 + 集成测试 + 前端页面（如有）+ 幂等演示数据 + 文档勾选。
3. 数据兼容：新表/新列一律 ADR-007 自愈，旧库重启自动补齐，不写手工迁移脚本。
4. 提交纪律：默认不提交；用户明确要求才提交，且排除 8 个坏 `package-lock.json`。
