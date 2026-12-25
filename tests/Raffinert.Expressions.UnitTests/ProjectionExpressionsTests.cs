using System.Linq.Expressions;

namespace Raffinert.Expressions.UnitTests;

public class ProjectionExpressionsTests
{
    [Fact]
    public void AdaptNativeSourceResultAndBoth()
    {
        Expression<Func<StructuralProduct, StructuralProductDto>> original = product => new StructuralProductDto
        {
            Id = product.Id,
            Name = product.Name,
            IsExpensive = product.Price > 10m,
            Category = product.Category == null
                ? null
                : new StructuralCategoryDto { Name = product.Category.Name }
        };

        var bySource = ProjectionExpressions.AdaptSource<StructuralProduct, StructuralProductDto, StructuralInventoryItem>(original);
        var byResult = ProjectionExpressions.AdaptResult<StructuralProduct, StructuralProductDto, StructuralInventoryDto>(original);
        var both = ProjectionExpressions.Adapt<StructuralProduct, StructuralProductDto, StructuralInventoryItem, StructuralInventoryDto>(original);
        var product = new StructuralProduct
        {
            Id = 7,
            Name = "Desk",
            Price = 20m,
            Category = new StructuralCategory { Name = "Tools" }
        };
        var inventory = new StructuralInventoryItem
        {
            Id = 7,
            Name = "Desk",
            Price = 20m,
            Category = new StructuralInventoryCategory { Name = "Tools" }
        };

        var sourceResult = bySource.Compile()(inventory);
        var resultResult = byResult.Compile()(product);
        var bothResult = both.Compile()(inventory);

        Assert.Equal((7, "Desk", true, "Tools"),
            (sourceResult.Id, sourceResult.Name, sourceResult.IsExpensive, sourceResult.Category!.Name));
        Assert.Equal((7, "Desk", true, "Tools"),
            (resultResult.Id, resultResult.Name, resultResult.IsExpensive, resultResult.Category!.Name));
        Assert.Equal((7, "Desk", true, "Tools"),
            (bothResult.Id, bothResult.Name, bothResult.IsExpensive, bothResult.Category!.Name));

        inventory.Category = null;
        Assert.Null(both.Compile()(inventory).Category);
        Assert.Equal(typeof(StructuralProduct), original.Parameters[0].Type);
        Assert.Equal(typeof(StructuralProductDto), original.Body.Type);
    }

    [Fact]
    public void AdaptNativePredicateSource()
    {
        Expression<Func<StructuralProduct, bool>> original = product => product.Price > 10m;
        var adapted = ProjectionExpressions.AdaptSource<StructuralProduct, bool, StructuralInventoryItem>(original);
        var evaluate = adapted.Compile();

        Assert.True(evaluate(new StructuralInventoryItem { Price = 20m }));
        Assert.False(evaluate(new StructuralInventoryItem { Price = 5m }));
    }

    [Fact]
    public void MergeNativeBindingsWithConflictPolicies()
    {
        Expression<Func<int, SummaryDto>> first = id => new SummaryDto { Id = id, Name = "Report" };
        Expression<Func<int, SummaryDto>> second = value => new SummaryDto { Id = value + 100 };

        var useLast = ProjectionExpressions.MergeBindings(first, second);
        var useFirst = ProjectionExpressions.MergeBindings(first, second, BindingConflictBehavior.UseFirst);

        var last = useLast.Compile()(7);
        var initial = useFirst.Compile()(7);

        Assert.Equal((107, "Report"), (last.Id, last.Name));
        Assert.Equal((7, "Report"), (initial.Id, initial.Name));
        Assert.Same(first.Parameters[0], useLast.Parameters[0]);
        var body = Assert.IsType<MemberInitExpression>(useLast.Body);
        Assert.Equal(2, body.Bindings.Count);
        Assert.Throws<InvalidOperationException>(() =>
            ProjectionExpressions.MergeBindings(first, second, BindingConflictBehavior.Throw));
    }

    [Fact]
    public void ExtendNativeExpressionsWithInheritedRequiredMember()
    {
        Expression<Func<int, SummaryDto>> summary = id => new SummaryDto { Id = id, Name = "Report" };

        var detail = ProjectionExpressions.Extend(summary, value => new DetailDto
        {
            Id = value + 100,
            IsLarge = value > 5
        });

        var useFirst = ProjectionExpressions.Extend(summary,
            value => new DetailDto { Id = value + 100, IsLarge = value > 5 },
            BindingConflictBehavior.UseFirst);

        var result = detail.Compile()(7);
        var initial = useFirst.Compile()(7);

        Assert.Equal((107, "Report", true), (result.Id, result.Name, result.IsLarge));
        Assert.Equal((7, "Report", true), (initial.Id, initial.Name, initial.IsLarge));
        var body = Assert.IsType<MemberInitExpression>(detail.Body);
        Assert.Equal(typeof(DetailDto), body.NewExpression.Type);
        Assert.Single(body.Bindings, binding => binding.Member.Name == nameof(SummaryDto.Id));
        Assert.Equal(3, body.Bindings.Count);
        Assert.Throws<InvalidOperationException>(() =>
            ProjectionExpressions.Extend(summary,
                value => new DetailDto { Id = value + 100 },
                BindingConflictBehavior.Throw));
    }

    [Fact]
    public void NativeTransformsDoNotExpandMarkersButExprStillDoes()
    {
        var increment = Expr<int>.Create(value => value + 1);
        Expression<Func<int, SummaryDto>> summary = value => new SummaryDto
        {
            Id = increment.Invoke(value),
            Name = "Report"
        };
        var native = ProjectionExpressions.Extend(summary, value => new DetailDto
        {
            Id = increment.Invoke(value),
            IsLarge = value > 5
        });

        var wrapped = Expr<int>.Create(summary).Extend(value => new DetailDto
        {
            Id = increment.Invoke(value),
            IsLarge = value > 5
        });

        var nativeBody = Assert.IsType<MemberInitExpression>(native.Body);
        var nativeId = Assert.IsType<MemberAssignment>(
            Assert.Single(nativeBody.Bindings, binding => binding.Member.Name == nameof(SummaryDto.Id)));
        Assert.Equal(ExpressionType.Call, nativeId.Expression.NodeType);

        var wrappedBody = Assert.IsType<MemberInitExpression>(wrapped.GetExpandedExpression().Body);
        var wrappedId = Assert.IsType<MemberAssignment>(
            Assert.Single(wrappedBody.Bindings, binding => binding.Member.Name == nameof(SummaryDto.Id)));
        Assert.Equal(ExpressionType.Add, wrappedId.Expression.NodeType);
        Assert.Equal(8, wrapped.Invoke(7).Id);
    }

    [Fact]
    public void StaticApiRejectsNullAndUnsupportedInputs()
    {
        Expression<Func<int, SummaryDto>> summary = id => new SummaryDto { Id = id };
        Expression<Func<int, SummaryDto>> notInitializer = id => CreateSummary(id);

        Assert.Throws<ArgumentNullException>(() =>
            ProjectionExpressions.AdaptSource<int, SummaryDto, long>(null!));
        Assert.Throws<ArgumentNullException>(() =>
            ProjectionExpressions.MergeBindings(summary, null!));
        Assert.Throws<ArgumentNullException>(() =>
            ProjectionExpressions.Extend<int, SummaryDto, DetailDto>(summary, null!));
        Assert.Throws<NotSupportedException>(() =>
            ProjectionExpressions.MergeBindings(summary, notInitializer));
    }

    private static SummaryDto CreateSummary(int id) => new() { Id = id };

    public class SummaryDto
    {
        public required int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public sealed class DetailDto : SummaryDto
    {
        public bool IsLarge { get; set; }
    }
}
