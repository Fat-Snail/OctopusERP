using FluentAssertions;
using OctopusCRM.Api.Persistence;
using OctopusCRM.Api.Services;

namespace OctopusCRM.Api.Tests;

/// <summary>
/// 报价自定义筛选规则引擎：字段白名单、AND/OR 组合、运算符与规则上限。
/// </summary>
public class QuoteFilterBuilderTests
{
    private static readonly List<CrmQuote> Quotes =
    [
        new CrmQuote { QuoteId = 1, QuoteCode = "QT-2026-001", CustomerId = 10, Status = "draft",
            ApprovalStatus = "none", RevisionNo = 1, TotalAmount = 800m, Currency = "CNY",
            CreatedAt = new DateTime(2026, 11, 1) },
        new CrmQuote { QuoteId = 2, QuoteCode = "QT-2026-002", CustomerId = 11, Status = "active",
            ApprovalStatus = "approved", RevisionNo = 2, TotalAmount = 1500m, Currency = "USD",
            CreatedAt = new DateTime(2026, 12, 1, 14, 35, 0) },
        new CrmQuote { QuoteId = 3, QuoteCode = "QT-2026-003", CustomerId = 12, Status = "closed",
            ApprovalStatus = "rejected", RevisionNo = 1, TotalAmount = 3200m, Currency = "CNY",
            CreatedAt = new DateTime(2026, 12, 20) },
    ];

    private static List<CrmQuote> Filter(string json, long[]? customerIds = null, long[]? inquiryIds = null)
    {
        var group = QuoteFilterBuilder.Parse(json);
        Assert.NotNull(group);
        var expr = QuoteFilterBuilder.Build(group, customerIds, inquiryIds);
        return expr is null ? Quotes : Quotes.AsQueryable().Where(expr).ToList();
    }

    [Fact]
    public void Parse_InvalidOrEmptyJson_ReturnsNull()
    {
        QuoteFilterBuilder.Parse(null).Should().BeNull();
        QuoteFilterBuilder.Parse("not-json").Should().BeNull();
        QuoteFilterBuilder.Parse("{}")!.Rules.Should().BeEmpty();
    }

    [Fact]
    public void Build_AndRules_NarrowsRows()
    {
        var json = """{"logic":"AND","rules":[{"field":"status","operator":"eq","value":"active"},{"field":"totalAmount","operator":"gte","value":1000}]}""";
        Filter(json).Select(x => x.QuoteId).Should().Equal(2);
    }

    [Fact]
    public void Build_OrRules_UnionsRows()
    {
        var json = """{"logic":"OR","rules":[{"field":"status","operator":"eq","value":"draft"},{"field":"totalAmount","operator":"gt","value":3000}]}""";
        Filter(json).Select(x => x.QuoteId).Should().Equal(1, 3);
    }

    [Fact]
    public void Build_BetweenAndContainsRules_Work()
    {
        var between = """{"logic":"AND","rules":[{"field":"totalAmount","operator":"between","value":900,"valueTo":2000}]}""";
        Filter(between).Select(x => x.QuoteId).Should().Equal(2);

        var contains = """{"logic":"AND","rules":[{"field":"quoteCode","operator":"contains","value":"003"}]}""";
        Filter(contains).Select(x => x.QuoteId).Should().Equal(3);
    }

    [Fact]
    public void Build_DateEq_MatchesWholeDay()
    {
        var json = """{"logic":"AND","rules":[{"field":"createdAt","operator":"eq","value":"2026-12-01"}]}""";
        Filter(json).Select(x => x.QuoteId).Should().Equal(2);
    }

    [Fact]
    public void Build_UnknownFieldOrOperator_IsIgnored()
    {
        var unknownField = """{"logic":"AND","rules":[{"field":"passwordHash","operator":"eq","value":"x"}]}""";
        Filter(unknownField).Count.Should().Be(3);

        var unknownOp = """{"logic":"AND","rules":[{"field":"totalAmount","operator":"drop","value":"1"}]}""";
        Filter(unknownOp).Count.Should().Be(3);
    }

    [Fact]
    public void Build_CustomerNameUsesResolvedIds()
    {
        var json = """{"logic":"AND","rules":[{"field":"customerName","operator":"contains","value":"Acme"}]}""";
        Filter(json, customerIds: [10, 12]).Select(x => x.QuoteId).Should().Equal(1, 3);
    }

    [Fact]
    public void Build_TooManyRules_IsCapped()
    {
        var rules = string.Join(",", Enumerable.Range(0, 40)
            .Select(i => $"{{\"field\":\"status\",\"operator\":\"eq\",\"value\":\"draft\"}}"));
        var group = QuoteFilterBuilder.Parse($"{{\"logic\":\"AND\",\"rules\":[{rules}]}}");
        group!.Rules.Count.Should().Be(QuoteFilterBuilder.MaxRules);
    }
}
