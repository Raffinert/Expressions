using System.Linq.Expressions;

namespace Raffinert.Expressions.UnitTests;

public class ProjectionBindingEditorTests
{
    [Fact]
    public void SetReplacesInPlaceAndAppendsMissingBindingsWithoutChangingOriginal()
    {
        Expression<Func<int, Row>> original = id => new Row { Id = id, Name = "initial" };
        Expression<Func<int, int>> value = input => input + 100;

        var replaced = ExpressionTransforms.SetBinding(original, row => row.Id, value);
        var added = ExpressionTransforms.SetBinding(replaced, row => row.Score, input => input * 2);

        var body = Assert.IsType<MemberInitExpression>(added.Body);
        Assert.Equal(new[] { nameof(Row.Id), nameof(Row.Name), nameof(Row.Score) },
            body.Bindings.Select(binding => binding.Member.Name));
        Assert.Same(original.Parameters[0], added.Parameters[0]);
        Assert.Same(((MemberInitExpression)original.Body).NewExpression, body.NewExpression);
        Assert.Equal((107, "initial", 14), Values(added.Compile()(7)));
        Assert.Equal((7, "initial", -1), Values(original.Compile()(7)));
    }

    [Fact]
    public void RemoveOmitsAssignmentRatherThanAssigningDefaultAndIsIdempotent()
    {
        Expression<Func<int, Row>> original = id => new Row { Id = id, Name = "initial", Score = id };
        var removed = ExpressionTransforms.RemoveBinding(original, row => row.Score);
        var assignedDefault = ExpressionTransforms.SetBinding(original, row => row.Score, _ => 0);

        Assert.Equal(-1, removed.Compile()(7).Score);
        Assert.Equal(0, assignedDefault.Compile()(7).Score);
        Assert.Equal(7, original.Compile()(7).Score);
        Assert.DoesNotContain(((MemberInitExpression)removed.Body).Bindings,
            b => b.Member.Name == nameof(Row.Score));
        Assert.Same(removed, ExpressionTransforms.RemoveBinding(removed, row => row.Score));
    }

    [Fact]
    public void PreservesConstructorArgumentsAndSupportsPlainNew()
    {
        Expression<Func<int, ConstructedRow>> original = id => new ConstructedRow(id, "constructor");
        var added = ExpressionTransforms.SetBinding(original, row => row.Name, _ => "updated");
        var removed = ExpressionTransforms.RemoveBinding(added, row => row.Name);
        Assert.Same(original.Body, ((MemberInitExpression)added.Body).NewExpression);
        Assert.Equal((7, "updated"), (added.Compile()(7).Id, added.Compile()(7).Name));
        Assert.Equal((7, "constructor"), (removed.Compile()(7).Id, removed.Compile()(7).Name));
        Assert.Same(original, ExpressionTransforms.RemoveBinding(original, row => row.Name));
    }

    [Fact]
    public void PreservesInheritedIdentityAndDistinctHiddenBaseFields()
    {
        // The inherited property may be reflected through a different type from the original binding.
        Expression<Func<int, DerivedRow>> original = id => new DerivedRow
        {
            Id = id,
            Number = id + 10
        };
        var inherited = ExpressionTransforms.SetBinding(original, row => row.Id, input => input + 100);
        var baseField = ExpressionTransforms.SetBinding(inherited, row => ((BaseRow)row).Number, input => input + 200);
        var removed = ExpressionTransforms.RemoveBinding(baseField, row => ((BaseRow)row).Number);
        Assert.Equal(107, inherited.Compile()(7).Id);
        Assert.Single(((MemberInitExpression)inherited.Body).Bindings, binding => binding.Member.Name == nameof(BaseRow.Id));
        var both = baseField.Compile()(7);
        Assert.Equal(17, both.Number);
        Assert.Equal(207, ((BaseRow)both).Number);
        var result = removed.Compile()(7);
        Assert.Equal(17, result.Number);
        Assert.Equal(-2, ((BaseRow)result).Number);
        Assert.Single(((MemberInitExpression)removed.Body).Bindings, binding => binding.Member.Name == nameof(BaseRow.Number));
        var withoutId = ExpressionTransforms.RemoveBinding(inherited, row => row.Id);
        Assert.Equal(0, withoutId.Compile()(7).Id);
    }

    [Fact]
    public void RebindsNestedLambdasAndPreservesCapturedValues()
    {
        var offset = 3;
        Expression<Func<int[], Row>> original = items => new Row { Id = items.Length };
        Expression<Func<int[], int>> value = source => source.Where(item => item > source.Length + offset).Count();
        var edited = ExpressionTransforms.SetBinding(original, row => row.Score, value);
        var compiled = edited.Compile();
        Assert.Equal(1, compiled(new[] { 1, 5, 7 }).Score);
        offset = 0;
        Assert.Equal(2, compiled(new[] { 1, 5, 7 }).Score);
    }

    [Fact]
    public void NativeApiPreservesMarkersWhileFluentApiExpandsBothInputs()
    {
        var increment = Expr<int>.Create(value => value + 1);
        Expression<Func<int, Row>> original = id => new Row { Id = increment.Invoke(id) };
        Expression<Func<int, int>> value = input => increment.Invoke(input) * 2;
        var native = ExpressionTransforms.SetBinding(original, row => row.Score, value);
        Assert.Equal(ExpressionType.Call, ((BinaryExpression)((MemberAssignment)
            ((MemberInitExpression)native.Body).Bindings[1]).Expression).Left.NodeType);

        IExpr<int, Row> wrapped = Expr<int>.Create(original);
        var reusableValue = Expr<int>.Create(value);
        var edited = wrapped.SetBinding(row => row.Score, reusableValue)
            .SetBinding(row => row.Name, _ => "updated").RemoveBinding(row => row.Id);
        var body = Assert.IsType<MemberInitExpression>(edited.GetExpandedExpression().Body);
        Assert.Equal(ExpressionType.Add, ((BinaryExpression)((MemberAssignment)body.Bindings[0]).Expression).Left.NodeType);
        Assert.Equal((0, "updated", 16), Values(edited.Invoke(7)));
        Assert.Equal((8, "constructor", -1), Values(wrapped.Invoke(7)));
    }

    [Fact]
    public void RejectsInvalidSelectorsAndUnsupportedProjectionShapes()
    {
        Expression<Func<int, Row>> original = id => new Row { Id = id };
        Expression<Func<int, Row>> conditional = id => id > 0 ? new Row { Id = id } : new Row();
        var captured = new Row();
        Assert.Throws<ArgumentException>(() => ExpressionTransforms.SetBinding(original, row => row.Name.Length, _ => 0));
        Assert.Throws<ArgumentException>(() => ExpressionTransforms.RemoveBinding(original, row => row.Id + 1));
        Assert.Throws<ArgumentException>(() => ExpressionTransforms.RemoveBinding(original, _ => captured.Id));
        Assert.Throws<ArgumentException>(() => ExpressionTransforms.RemoveBinding(original, row => (object)row.Id));
        Assert.Throws<ArgumentException>(() => ExpressionTransforms.RemoveBinding(original, row => row.ReadOnly));
        Assert.Throws<NotSupportedException>(() => ExpressionTransforms.RemoveBinding(conditional, row => row.Id));
        Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.SetBinding(original, row => row.Id, null!));
        Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.RemoveBinding<int, Row, int>(original, null!));
    }

    [Fact]
    public void RemovingBindingLeavesAnExistingDestinationUntouched()
    {
        var original = Expr<int>.Create(id => new Row { Id = id, Score = id });
        Row? destination = new Row { Id = 1, Score = 42 };
        original.RemoveBinding(row => row.Score).MapToExisting(7, ref destination);
        Assert.Equal((7, "constructor", 42), Values(destination!));
    }

    private static (int, string, int) Values(Row row) => (row.Id, row.Name, row.Score);

    public sealed class Row
    {
        public int Id { get; set; }
        public string Name { get; set; } = "constructor";
        public int Score { get; set; } = -1;
        public int ReadOnly => Id;
    }

    public sealed class ConstructedRow(int id, string name)
    {
        public int Id { get; } = id;
        public string Name { get; set; } = name;
    }

    public class BaseRow
    {
        public required int Id { get; set; }
        public int Number = -2;
    }

    public sealed class DerivedRow : BaseRow
    {
        public new int Number;
    }
}
