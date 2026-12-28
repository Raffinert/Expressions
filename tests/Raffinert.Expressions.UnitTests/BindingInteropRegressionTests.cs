using System.Linq.Expressions;

namespace Raffinert.Expressions.UnitTests;

public class BindingInteropRegressionTests
{
    [Fact]
    public void RemoveGetterOnlyListAndNestedMemberBindings()
    {
        Expression<Func<int, CollectionRow>> basis = value => new CollectionRow
        {
            Id = value,
            Items = { value, value + 1 },
            Child = { A = value }
        };
        var removed = ExpressionTransforms.RemoveBinding(basis, dto => dto.Items);
        var result = removed.Compile()(7);
        Assert.Empty(result.Items);
        Assert.Equal(7, result.Child.A);
        Assert.Equal(2, basis.Compile()(7).Items.Count);

        var wrapped = Expr<int>.Create(basis).EditBindings(b => b
            .Remove(dto => dto.Items)
            .Remove(dto => dto.Child));
        var row = wrapped.Invoke(7);
        Assert.Equal(7, row.Id);
        Assert.Empty(row.Items);
        Assert.Equal(-1, row.Child.A);

        CollectionRow? destination = new AllocationRow { Id = 1 };
        destination.Items.Add(99);
        destination.Child.A = 42;
        wrapped.MapToExisting(7, ref destination);
        Assert.Equal(7, destination!.Id);
        Assert.Equal(new[] { 99 }, destination.Items);
        Assert.Equal(42, destination.Child.A);
        Assert.Throws<ArgumentException>(() => ExpressionTransforms.SetBinding(basis, dto => dto.Items, value => new List<int> { value }));
    }

    [Fact]
    public void SetAndRemoveResolveVirtualAndInterfacePropertyAliases()
    {
        Expression<Func<int, VirtualDerived>> basis = id => new VirtualDerived { Id = id };
        var byBase = ExpressionTransforms.SetBinding(basis, dto => ((VirtualBase)dto).Id, id => id + 100);
        var byInterface = ExpressionTransforms.SetBinding(basis, dto => ((IHasId)dto).Id, id => id + 200);
        Assert.Single(((MemberInitExpression)byBase.Body).Bindings);
        Assert.Single(((MemberInitExpression)byInterface.Body).Bindings);
        Assert.Equal(107, byBase.Compile()(7).Id);
        Assert.Equal(207, byInterface.Compile()(7).Id);

        var removed = ExpressionTransforms.RemoveBinding(basis, dto => ((IReadId)dto).Id);
        Assert.Empty(((MemberInitExpression)removed.Body).Bindings);
        Assert.Equal(-1, removed.Compile()(7).Id);

        var batch = ExpressionTransforms.EditBindings(basis, b => b
            .Set(dto => ((VirtualBase)dto).Id, id => id + 100)
            .Set(dto => ((IHasId)dto).Id, id => id + 200)
            .Remove(dto => ((IReadId)dto).Id));
        Assert.Empty(((MemberInitExpression)batch.Body).Bindings);
        Assert.Equal(-1, batch.Compile()(7).Id);
    }

    [Fact]
    public void ExtendHonorsConflictsOnAnOverriddenMember()
    {
        Expression<Func<int, VirtualBase>> basis = id => new VirtualBase { Id = id };
        Expression<Func<int, VirtualDerived>> overlay = value => new VirtualDerived { Id = value + 100 };

        var first = ExpressionTransforms.Extend(basis, overlay, BindingConflictBehavior.UseFirst);
        var last = ExpressionTransforms.Extend(basis, overlay);
        Assert.Single(((MemberInitExpression)first.Body).Bindings);
        Assert.Single(((MemberInitExpression)last.Body).Bindings);
        Assert.Equal(7, first.Compile()(7).Id);
        Assert.Equal(107, last.Compile()(7).Id);
        Assert.Throws<InvalidOperationException>(() =>
            ExpressionTransforms.Extend(basis, overlay, BindingConflictBehavior.Throw));
    }

    [Fact]
    public void MergeRecognizesAnInterfaceAliasOfAConcreteProperty()
    {
        Expression<Func<int, VirtualDerived>> basis = id => new VirtualDerived { Id = id };
        var parameter = Expression.Parameter(typeof(int), "value");
        var alias = Expression.Lambda<Func<int, VirtualDerived>>(
            Expression.MemberInit(Expression.New(typeof(VirtualDerived)),
                Expression.Bind(typeof(IHasId).GetProperty(nameof(IHasId.Id))!,
                    Expression.Add(parameter, Expression.Constant(100)))), parameter);
        var first = ExpressionTransforms.MergeBindings(basis, alias, BindingConflictBehavior.UseFirst);
        var last = ExpressionTransforms.MergeBindings(basis, alias);
        Assert.Single(((MemberInitExpression)first.Body).Bindings);
        Assert.Single(((MemberInitExpression)last.Body).Bindings);
        Assert.Equal(7, first.Compile()(7).Id);
        Assert.Equal(107, last.Compile()(7).Id);
        Assert.Throws<InvalidOperationException>(() =>
            ExpressionTransforms.MergeBindings(basis, alias, BindingConflictBehavior.Throw));
    }

    [Fact]
    public void CompatiblePrebuiltValuesDoNotRequireWideningOrWrappingByCaller()
    {
        Expression<Func<int, ValueRow>> basis = id => new ValueRow { Id = id };
        Expression<Func<int, List<string>>> names = value => new List<string> { value.ToString() };
        Expression<Func<int, int>> number = value => value + 1;

        var native = ExpressionTransforms.SetBinding(basis, dto => dto.Names, names);
        var fluent = Expr<int>.Create(basis).SetBinding(dto => dto.Names, names);
        var batch = ExpressionTransforms.EditBindings(basis, b => b
            .Set(dto => dto.Names, names)
            .Set(dto => dto.Boxed, number));
        var wrappedBatch = Expr<int>.Create(basis).EditBindings(b => b
            .Set(dto => dto.Names, names)
            .Set(dto => dto.Boxed, number));

        Assert.Equal(new[] { "7" }, native.Compile()(7).Names);
        Assert.Equal(new[] { "7" }, fluent.Invoke(7).Names);
        Assert.Equal(new[] { "7" }, batch.Compile()(7).Names);
        Assert.Equal(8, batch.Compile()(7).Boxed);
        Assert.Equal(new[] { "7" }, wrappedBatch.Invoke(7).Names);
        Assert.Equal(8, wrappedBatch.Invoke(7).Boxed);

        // Exact overload must still supply a target type to null/default and implicit
        // nullable/numeric conversions, without ambiguity between overloads.
        var exact = Expr<int>.Create(basis)
            .SetBinding(dto => dto.Nullable, value => value)
            .SetBinding(dto => dto.Text, _ => null)
            .SetBinding(dto => dto.Id, _ => default);
        Assert.Equal(7, exact.Invoke(7).Nullable);
        Assert.Null(exact.Invoke(7).Text);
        Assert.Equal(0, exact.Invoke(7).Id);
    }

    [Fact]
    public void MergeAllBindingKindsWithWholeBindingConflictPolicies()
    {
        Expression<Func<int, CollectionRow>> basis = x => new CollectionRow
        {
            Id = x,
            Items = { x, x + 1 },
            Child = { A = x, B = x + 2 }
        };
        Expression<Func<int, CollectionRow>> overlay = y => new CollectionRow
        {
            Items = { y + 100 },
            Child = { B = y + 200 }
        };

        var first = ExpressionTransforms.MergeBindings(basis, overlay, BindingConflictBehavior.UseFirst);
        var last = Expr<int>.Create(basis).MergeBindings(overlay);
        Assert.Equal(new[] { 7, 8 }, first.Compile()(7).Items);
        Assert.Equal((7, 9), (first.Compile()(7).Child.A, first.Compile()(7).Child.B));
        var result = last.Invoke(7);
        Assert.Equal(7, result.Id);
        Assert.Equal(new[] { 107 }, result.Items);
        Assert.Equal((-1, 207), (result.Child.A, result.Child.B));
        Assert.Equal(new[] { MemberBindingType.Assignment, MemberBindingType.ListBinding, MemberBindingType.MemberBinding },
            ((MemberInitExpression)last.GetExpandedExpression().Body).Bindings.Select(b => b.BindingType));
        Assert.Throws<InvalidOperationException>(() =>
            ExpressionTransforms.MergeBindings(basis, overlay, BindingConflictBehavior.Throw));
    }

    [Fact]
    public void ExtendPreservesInheritedCollectionAndNestedBindings()
    {
        Expression<Func<int, CollectionRow>> basis = x => new CollectionRow { Items = { x }, Child = { A = x } };
        var extended = ExpressionTransforms.Extend(basis, x => new AllocationRow { Id = x + 100 });
        var result = extended.Compile()(7);
        Assert.Equal(107, result.Id);
        Assert.Equal(new[] { 7 }, result.Items);
        Assert.Equal(7, result.Child.A);
    }

    [Fact]
    public void ConditionalCollectionBindingsAreRejectedRatherThanFlattenedUnsafely()
    {
        Expression<Func<int, CollectionRow>> conditional = x => x > 0
            ? new CollectionRow { Items = { x } }
            : new CollectionRow { Items = { -x } };
        Expression<Func<int, CollectionRow>> overlay = x => new CollectionRow { Id = x };
        var error = Assert.Throws<NotSupportedException>(() => ExpressionTransforms.MergeBindings(conditional, overlay));
        Assert.Contains("conditional", error.Message);
    }

    public class CollectionRow
    {
        public int Id { get; set; }
        public List<int> Items { get; } = new();
        public ChildRow Child { get; } = new();
    }

    public sealed class AllocationRow : CollectionRow { }

    public sealed class ChildRow
    {
        public int A { get; set; } = -1;
        public int B { get; set; } = -2;
    }

    public interface IReadId
    {
        int Id { get; }
    }

    public interface IHasId
    {
        int Id { get; set; }
    }

    public class VirtualBase : IHasId, IReadId
    {
        public virtual int Id { get; set; } = -1;
    }

    public sealed class VirtualDerived : VirtualBase
    {
        public override int Id { get; set; } = -1;
    }

    public sealed class ValueRow
    {
        public int Id { get; set; }
        public IEnumerable<string> Names { get; set; } = Array.Empty<string>();
        public object? Boxed { get; set; }
        public int? Nullable { get; set; }
        public string? Text { get; set; } = "initial";
    }
}
