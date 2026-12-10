-- ═══════════════════════════════════════════════════════════════════════
-- 20261210_001 — 业务系统 editor 权限迁移到 UMC（MENU_UPGRADE_PLAN P3）
--
-- 背景：P0 把 8 个业务系统的权限码登记进 sys_menu（SystemCode 隔离），
-- 但只给 admin 授权。各系统 editor 当前能做什么，仍由代码里的
-- PlatformRoleMap 决定。P3 要让 UMC 成为权限码的事实源，第一步必须
-- 把现有 editor 权限完整迁移过来，否则切到 umc 模式会大面积失权。
--
-- 本脚本把各系统 editor 现有的 PlatformRoleMap（迁移时的快照）授权给
-- 平台 editor 角色。只新增授权，不删除 20261207_001 建立的 UMC 菜单授权。
--
-- 注意：这是「迁移时的快照」，之后若业务系统改了 PlatformRoleMap，
-- 需同步更新本文件或由管理员在角色界面手工调整；P3 最终目标是删掉
-- 本地映射，届时 UMC 才是唯一事实源。
--
-- 幂等：用 NOT EXISTS 避免重复授权（sys_role_menu 无唯一约束）。
-- 按 SystemCode + Permission 匹配菜单，不依赖种子动态分配的 MenuId。
-- ═══════════════════════════════════════════════════════════════════════

INSERT INTO sys_role_menu (RoleId, MenuId)
SELECT r.RoleId, m.MenuId
FROM sys_role r
JOIN sys_menu m ON m.MenuType = 'F' AND m.Permission IS NOT NULL AND m.Permission <> ''
WHERE r.RoleKey = 'editor'
  AND (
    -- WMS 仓库作业岗（13 项）
    (m.SystemCode = 'wms' AND m.Permission IN (
      'wms:inventory:adjust', 'wms:inbound:manage', 'wms:outbound:manage',
      'wms:stocktake:manage', 'wms:movement:manage', 'wms:qc:manage',
      'wms:rma:manage', 'wms:replenishment:manage', 'wms:documents:manage',
      'wms:tracking:manage', 'wms:fulfillment:manage', 'wms:measurement:manage',
      'wms:serial:manage'))
    -- FIN 记账员（11 项）
    OR (m.SystemCode = 'fin' AND m.Permission IN (
      'fin:voucher:read', 'fin:voucher:write', 'fin:voucher:post',
      'fin:account:read', 'fin:period:read', 'fin:report:read',
      'fin:tax:read', 'fin:bank:read', 'fin:ar:read', 'fin:ap:read',
      'fin:profitcenter:read'))
    -- MES 车间作业（4 项）
    OR (m.SystemCode = 'mes' AND m.Permission IN (
      'mes:workorder:manage', 'mes:schedule:manage', 'mes:team:manage',
      'mes:production-order:manage'))
    -- OMS 履约（4 项）
    OR (m.SystemCode = 'oms' AND m.Permission IN (
      'oms:order:manage', 'oms:inventory:manage', 'oms:aftersale:manage',
      'oms:catalog:manage'))
    -- CRM 销售（4 项）
    OR (m.SystemCode = 'crm' AND m.Permission IN (
      'crm:customer:manage', 'crm:inquiry:manage', 'crm:quote:manage',
      'crm:contract:manage'))
    -- PLM 产品作业（8 项，VectorAdmin 仅 admin 不迁移）
    OR (m.SystemCode = 'plm' AND m.Permission IN (
      'plm:material:manage', 'plm:bom-template:manage', 'plm:bom-template:apply',
      'plm:bom-template:extract', 'plm:product:manage', 'plm:product:review',
      'plm:category:manage', 'plm:channel:manage'))
  )
  AND NOT EXISTS (
    SELECT 1 FROM sys_role_menu rm
    WHERE rm.RoleId = r.RoleId AND rm.MenuId = m.MenuId
  );
