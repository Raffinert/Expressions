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
    public void AdaptResultThenMergeBindingsHonorsOtherInheritedIdConflictPolicies()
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

        Assert.Throws<InvalidOperationException>(() =>
            summary.MergeBindings(extension, BindingConflictBehavior.Throw));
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
