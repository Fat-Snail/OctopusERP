# 易尤集团 / 易潮玩 — 演示公司主数据契约

> 本文件是演示数据的**单一真相源**：定义虚拟公司"易尤集团 → 易潮玩"的组织架构、电商渠道、上下游主数据。
> 各模块 `DbSeeder` 从 C# 契约 `OctopusCommon/Seeding/DemoCompanyProfile.cs` 取值，禁止散落硬编码。
> 约定对齐 `.claude/rules/seed-data.md` 与 `ADR-007`（列级自愈）：追加式、幂等、独立编号段、不污染既有断言。

---

## 1. 公司背景（用户提供，口述整理）

| 项 | 内容 |
|---|---|
| 集团 | **易尤集团** |
| 核心子公司 | **易潮玩** — 潮玩品类的研发与销售 |
| 定位 | 产、供、销一条龙的综合公司 |
| 国内渠道 | 阿里巴巴潮玩店铺 5 家；百度百家号推广；抖音定制号 |
| 海外渠道 | 亚马逊、速卖通（AliExpress）、Shopify 等多平台店铺 |
| 上游供应商 | 多家，品类为**包装 / 半成品 / 贴纸** |
| 下游 | 客户、代理商、加盟商 |

---

## 2. 编号段约定（与既有演示数据隔离）

| 实体 | 编号前缀 | 示例 | 说明 |
|---|---|---|---|
| 组织（DeptId） | `500+` 段 | 500=易尤集团，501=易潮玩 | 避开既有 1–11、100–107 |
| 渠道 ChannelCode | `ALIBABA` / `ALIEXPRESS` / `BAIDU` | `ALIBABA` | 复用既有 DOUYIN/AMAZON/SHOPIFY，新增 3 个 |
| 店铺 ShopCode | `EY-` | `EY-ALI-01` / `EY-AMZ-DE` | 独立段，绝不复用 AMZ-DE/SHP-EU 等链路店铺 |
| 供应商 SupplierCode | `SUP-EY-` | `SUP-EY-001` | 避开 SUP-001~004 |
| 客户 CustomerCode | `CUS-EY-` | `CUS-EY-001` | 避开 CUS-20260101-* / CUS-GARM-* |

> **幂等 marker**：组织=根节点名称"易尤集团"；渠道/店铺=ChannelCode / ShopCode；供应商=SupplierCode；客户=CustomerCode。存在即跳过，重启无副作用。

---

## 3. 组织架构 → UMC 部门树

```
易尤集团 (500, ParentId=0)
└── 易潮玩 (501, ParentId=500)
    ├── 研发设计部 (502)
    ├── 电商运营部 (503)
    │   ├── 国内电商组 (504)   ← 阿里5店 / 抖音 / 百家号
    │   └── 海外电商组 (505)   ← 亚马逊 / 速卖通 / Shopify
    ├── 供应链部 (506)         ← 对接包装/半成品/贴纸供应商
    └── 渠道经销部 (507)       ← 对接客户/代理商/加盟商
```

- 落点：`OctopusUMC.Infrastructure/Persistence/DbSeeder.SeedCompanyProfileDepts`（新增独立方法，主种子后调用）。
- 用户归属演示：admin 兼任易潮玩供应链部（副部门），可验证跨公司人员管理（不改动既有主部门=3 的断言）。

---

## 4. 电商渠道 → OMS Channel + Shop

| ChannelCode | 渠道名 | ChannelType | 店铺 ShopCode（Region / Currency） |
|---|---|---|---|
| `ALIBABA` | 阿里巴巴 1688 | marketplace | `EY-ALI-01` ~ `EY-ALI-05`（国内 / CNY）潮玩 1–5 店 |
| `DOUYIN` | 抖音（复用既有） | marketplace | `EY-DY-CUSTOM`（国内 / CNY）易潮玩定制号 |
| `BAIDU` | 百度百家号 | promotion（新增枚举值） | `EY-BD-PROMO`（国内 / CNY）内容推广位 |
| `AMAZON` | 亚马逊（复用既有） | marketplace | `EY-AMZ-US`（海外 / USD）、`EY-AMZ-DE`（海外 / EUR） |
| `ALIEXPRESS` | 速卖通 | marketplace | `EY-AE-EU`（海外 / EUR） |
| `SHOPIFY` | Shopify（复用既有） | self_built | `EY-SHP-EU`（海外 / EUR） |

> **注意**：`BAIDU` 渠道的 `ChannelType=promotion` 是本轮新增的渠道类型（内容推广，不直接产生订单）。这是三处缺口之一⑤的处理。
> 落点：`OctopusOMS.Api/Persistence/OmsDbSeeder.SeedCompanyProfileShops`（新增独立方法，基准种子后调用）。

---

## 5. 上游供应商 → MES MesSupplier（新增 Category 字段）

| SupplierCode | 名称 | Category |
|---|---|---|
| `SUP-EY-001` | 东莞彩印包装 | `packaging`（包装） |
| `SUP-EY-002` | 广州礼盒制品 | `packaging` |
| `SUP-EY-003` | 深圳潮玩半成品 | `semi_finished`（半成品） |
| `SUP-EY-004` | 义乌潮玩配件 | `semi_finished` |
| `SUP-EY-005` | 中山贴纸工艺 | `sticker`（贴纸） |

- 新增常量类 `SupplierCategories`（`OctopusCommon/Seeding`）：packaging / semi_finished / sticker，含 `Normalize` / `IsValid` / `All`，对齐 `WarehouseTypes` 风格。
- `MesSupplier.Category` 加列 + `EnsureCompatibleSchema` 自愈（存量库 `ALTER TABLE mes_supplier ADD COLUMN Category TEXT NULL`）。
- 落点：`MesDbSeeder.SeedCompanyProfileSuppliers`。

---

## 6. 下游经销体系 → CRM CrmCustomer（新增 CustomerType 字段）

| CustomerCode | 名称 | CustomerType |
|---|---|---|
| `CUS-EY-001` | 潮玩 collections 直营客户 | `customer`（客户） |
| `CUS-EY-002` | 星潮文创零售 | `customer` |
| `CUS-EY-003` | 华东潮玩代理商 | `agent`（代理商） |
| `CUS-EY-004` | 华南潮玩代理商 | `agent` |
| `CUS-EY-005` | 潮玩加盟·杭州店 | `franchisee`（加盟商） |
| `CUS-EY-006` | 潮玩加盟·成都店 | `franchisee` |

- 新增常量类 `CustomerTypes`（`OctopusCommon/Seeding`）：customer / agent / franchisee。
- `CrmCustomer.CustomerType` 加列 + `EnsurePortalSchema` 同处自愈。
- 落点：`CrmDbSeeder.SeedCompanyProfileCustomers`。

---

## 7. 落地顺序与验收

1. `OctopusCommon`：`DemoCompanyProfile.cs`（组织/渠道/供应商/客户清单 + 类型常量）— 本文件的数据化。
2. UMC → MES → CRM → OMS：各自加字段/常量/种子方法。
3. 各模块全量测试绿；新增针对性测试校验业务键存在、类型值正确、幂等（跑两次 seeder 不重复）。
4. 只 commit 不 push（延续约定）。

**验收方式**：服务启动后可见——
- UMC 系统管理 → 部门树：易尤集团 → 易潮玩子树；
- MES 供应商列表：5 家带品类；CRM 客户列表：6 家带客户类型；
- OMS 渠道/店铺：阿里 5 店 + 抖音定制号 + 百家号 + 海外 5 店。
