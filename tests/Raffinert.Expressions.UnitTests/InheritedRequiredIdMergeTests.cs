using System.Linq.Expressions;

namespace Raffinert.Expressions.UnitTests;

public class InheritedRequiredIdMergeTests
{
    [Fact]
    public void AdaptResultThenMergeBindingsUsesLastInheritedRequiredIdBinding()
    {
        var summary = Expr<Document>.Create(document => new SummaryDto
        {
            Id = document.Id,
            Name = document.Name
        });

        var detail = summary.AdaptResult<DetailDto>()
            .MergeBindings(document => new DetailDto
            {
                Id = document.Id + 100,
                Description = document.Description
            });

        var result = detail.Invoke(new Document
        {
            Id = 7,
            Name = "Report",
            Description = "Draft"
        });

        Assert.Equal(107, result.Id);
        Assert.Equal("Report", result.Name);
        Assert.Equal("Draft", result.Description);

        var body = Assert.IsType<MemberInitExpression>(detail.GetExpandedExpression().Body);
        Assert.Equal(typeof(DetailDto), body.NewExpression.Type);
        Assert.Single(body.Bindings, binding => binding.Member.Name == nameof(SummaryDto.Id));
        Assert.Equal(3, body.Bindings.Count);
    }

    [Fact]
    public void AdaptResultThenMergeBindingsUsesFirstInheritedRequiredIdBinding()
    {
        var summary = Expr<Document>.Create(document => new SummaryDto
        {
            Id = document.Id,
            Name = document.Name
        }).AdaptResult<DetailDto>();

        var extension = Expr<Document>.Create(document => new DetailDto
        {
            Id = document.Id + 100,
            Description = document.Description
        });

        var useFirst = summary.MergeBindings(extension, BindingConflictBehavior.UseFirst);
        var result = useFirst.Invoke(new Document
        {
            Id = 7,
            Name = "Report",
            Description = "Draft"
        });

        Assert.Equal(7, result.Id);
        Assert.Equal("Report", result.Name);
        Assert.Equal("Draft", result.Description);

        var body = Assert.IsType<MemberInitExpression>(useFirst.GetExpandedExpression().Body);
        Assert.Single(body.Bindings, binding => binding.Member.Name == nameof(SummaryDto.Id));
    }

    [Fact]
    public void AdaptResultThenMergeBindingsThrowsForInheritedRequiredIdConflict()
    {
        var summary = Expr<Document>.Create(document => new SummaryDto { Id = document.Id })
            .AdaptResult<DetailDto>();
        var extension = Expr<Document>.Create(document => new DetailDto { Id = document.Id + 100 });

        Assert.Throws<InvalidOperationException>(() =>
            summary.MergeBindings(extension, BindingConflictBehavior.Throw));
    }

    [Fact]
    public void MergeBindingsKeepsDistinctHiddenMembersWithSameName()
    {
        var parameter = Expression.Parameter(typeof(int), "id");
        var baseId = typeof(HiddenBaseDto).GetProperty(nameof(HiddenBaseDto.Id))!;
        var baseBody = Expression.MemberInit(
            Expression.New(typeof(HiddenDetailDto)),
            Expression.Bind(baseId, parameter));

        var first = Expr<int>.Create(Expression.Lambda<Func<int, HiddenDetailDto>>(baseBody, parameter));
        var second = Expr<int>.Create(id => new HiddenDetailDto { Id = id + 100 });
        var merged = first.MergeBindings(second, BindingConflictBehavior.Throw);

        var result = merged.Invoke(7);
        Assert.Equal(7, ((HiddenBaseDto)result).Id);
        Assert.Equal(107, result.Id);

        var body = Assert.IsType<MemberInitExpression>(merged.GetExpandedExpression().Body);
        Assert.Equal(2, body.Bindings.Count);
    }

    [Fact]
    public void ExtendUsesDerivedConstructionAndMatchesAdaptThenMerge()
    {
        var summary = Expr<Document>.Create(document => new SummaryDto
        {
            Id = document.Id,
            Name = document.Name
        });
        var extension = Expr<Document>.Create(document => new DetailDto
        {
            Id = document.Id + 100,
            Description = document.Description
        });

        // The default conflict policy is UseLast.
        var extended = summary.Extend(extension);
        var adaptedAndMerged = summary.AdaptResult<DetailDto>().MergeBindings(extension);
        var sample = new Document { Id = 7, Name = "Report", Description = "Draft" };

        var result = extended.Invoke(sample);
        var expected = adaptedAndMerged.Invoke(sample);
        Assert.Equal((107, "Report", "Draft"), (result.Id, result.Name, result.Description));
        Assert.Equal((expected.Id, expected.Name, expected.Description), (result.Id, result.Name, result.Description));

        var body = Assert.IsType<MemberInitExpression>(extended.GetExpandedExpression().Body);
        Assert.Equal(typeof(DetailDto), body.NewExpression.Type);
        Assert.Single(body.Bindings, binding => binding.Member.Name == nameof(SummaryDto.Id));
        Assert.Equal(3, body.Bindings.Count);
    }

    [Fact]
    public void ExtendSupportsInterfaceTypedBaseAndLambdaConflictPolicies()
    {
        IExpr<Document, SummaryDto> summary = Expr<Document>.Create(document => new SummaryDto
        {
            Id = document.Id,
            Name = document.Name
        });
        Expression<Func<Document, DetailDto>> extension = document => new DetailDto
        {
            Id = document.Id + 100,
            Description = document.Description
        };

        var useFirst = summary.Extend(extension, BindingConflictBehavior.UseFirst);
        var result = useFirst.Invoke(new Document { Id = 7, Name = "Report", Description = "Draft" });

        Assert.Equal((7, "Report", "Draft"), (result.Id, result.Name, result.Description));
        var body = Assert.IsType<MemberInitExpression>(useFirst.GetExpandedExpression().Body);
        Assert.Single(body.Bindings, binding => binding.Member.Name == nameof(SummaryDto.Id));
        Assert.Throws<InvalidOperationException>(() =>
            summary.Extend(extension, BindingConflictBehavior.Throw));
    }

    [Fact]
    public void ExtendPreservesHiddenBaseAndDerivedMembersAsSeparateBindings()
    {
        var summary = Expr<int>.Create(id => new HiddenBaseDto { Id = id });
        var extended = summary.Extend(
            id => new HiddenDetailDto { Id = id + 100 },
            BindingConflictBehavior.Throw);

        var result = extended.Invoke(7);
        Assert.Equal(7, ((HiddenBaseDto)result).Id);
        Assert.Equal(107, result.Id);

        var body = Assert.IsType<MemberInitExpression>(extended.GetExpandedExpression().Body);
        Assert.Equal(2, body.Bindings.Count);
    }

    [Fact]
    public void ExtendRejectsUnrelatedActualConstructedType()
    {
        var summary = Expr<Document, SummaryDto>.Create(document => new OtherDetailDto
        {
            Id = document.Id
        });

        var exception = Assert.Throws<InvalidOperationException>(() =>
            summary.Extend(document => new DetailDto { Id = document.Id }));

        Assert.Contains("constructed type", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    public sealed class OtherDetailDto : SummaryDto
    {
    }

    public class HiddenBaseDto
    {
        public int Id { get; set; }
    }

    public sealed class HiddenDetailDto : HiddenBaseDto
    {
        public new int Id { get; set; }
    }

    public sealed class Document
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
    }

    public class SummaryDto
    {
        public required int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public sealed class DetailDto : SummaryDto
    {
        public string Description { get; set; } = string.Empty;
    }
}
