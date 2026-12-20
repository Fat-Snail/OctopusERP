namespace OctopusWMS.Api.Persistence;

/// <summary>CRM 合同库存预占的幂等回执；同一合同重复回调只锁一次库存。</summary>
public class WmsStockReservation
{
    public long CrmContractId { get; set; }
    public DateTime ReservedAt { get; set; }
}
