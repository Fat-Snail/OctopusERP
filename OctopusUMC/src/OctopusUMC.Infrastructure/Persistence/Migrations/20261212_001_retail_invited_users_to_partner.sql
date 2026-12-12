-- ═══════════════════════════════════════════════════════════════════════
-- 20261212_001 — 邀约店面会员标记为 partner
--
-- 背景：零售域所有账号都是「邀约入店」（店员/收银/店长），但历史上
-- InternalUserController.CreateForRetail 硬编码 user_type=customer，
-- 导致 UMC 用户管理按「伙伴(partner)」类型筛选永远查不到这些人。
--
-- 本迁移把存量里来自零售域（Source='retail'）的 customer 用户统一订正为
-- partner，使类型语义与业务一致。仅改零售来源的用户：
--   - 不动 employee（平台员工，A公司/B公司自建）
--   - 不动 Source='umc' 的用户
--   - 不动已经是 partner 的用户（幂等）
--
-- 幂等：SQL 只影响仍为 customer 的记录，重复执行结果一致。
-- ═══════════════════════════════════════════════════════════════════════

UPDATE sys_user
SET UserType = 'partner'
WHERE Source = 'retail'
  AND UserType = 'customer';
