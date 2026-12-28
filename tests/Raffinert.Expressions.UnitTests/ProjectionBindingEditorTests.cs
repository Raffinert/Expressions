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
        Assert.Same(original, ExpressionTransforms.RemoveBinding(original, row => row.ReadOnly));
        Assert.Throws<ArgumentException>(() => ExpressionTransforms.SetBinding(original, row => row.ReadOnly, _ => 1));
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

    [Fact]
    public void BatchMatchesSequentialEditsAndPreservesOrder()
    {
        Expression<Func<int, Row>> original = id => new Row { Id = id, Name = "initial", Score = id };
        var calls = 0;
        var batch = ExpressionTransforms.EditBindings(original, edits =>
        {
            calls++;
            edits.Set(row => row.Id, value => value + 100)
                .Remove(row => row.Name)
                .Set(row => row.Numbers, value => new List<int> { value, value + 1 })
                .Set(row => row.Name, _ => "restored")
                .Set(row => row.Score, value => value * 2)
                .Set(row => row.Score, value => value * 3);
        });
        var sequential = ExpressionTransforms.SetBinding(original, row => row.Id, value => value + 100);
        sequential = ExpressionTransforms.RemoveBinding(sequential, row => row.Name);
        sequential = ExpressionTransforms.SetBinding(sequential, row => row.Numbers,
            value => new List<int> { value, value + 1 });
        sequential = ExpressionTransforms.SetBinding(sequential, row => row.Name, _ => "restored");
        sequential = ExpressionTransforms.SetBinding(sequential, row => row.Score, value => value * 3);

        Assert.Equal(1, calls);
        Assert.Equal(sequential.ToString(), batch.ToString());
        Assert.Equal(Values(sequential.Compile()(7)), Values(batch.Compile()(7)));
        Assert.Equal(new[] { 7, 8 }, batch.Compile()(7).Numbers);
        var body = Assert.IsType<MemberInitExpression>(batch.Body);
        Assert.Equal(new[] { nameof(Row.Id), nameof(Row.Score), nameof(Row.Numbers), nameof(Row.Name) },
            body.Bindings.Select(binding => binding.Member.Name));
        Assert.Same(((MemberInitExpression)original.Body).NewExpression, body.NewExpression);
        Assert.Same(original.Parameters[0], batch.Parameters[0]);
        Assert.Equal((7, "initial", 7), Values(original.Compile()(7)));
    }

    [Fact]
    public void BatchNoOpsAndConstructorDefaults()
    {
        Expression<Func<int, ConstructedRow>> original = id => new ConstructedRow(id, "constructor");
        Assert.Same(original, ExpressionTransforms.EditBindings(original, _ => { }));
        Assert.Same(original, ExpressionTransforms.EditBindings(original, b => b.Remove(row => row.Name)));
        var edited = ExpressionTransforms.EditBindings(original, b => b
            .Set(row => row.Name, _ => "custom")
            .Remove(row => row.Name));
        Assert.Equal("constructor", edited.Compile()(7).Name);
        Assert.Same(original.Body, ((MemberInitExpression)edited.Body).NewExpression);
    }

    [Fact]
    public void BatchHandlesInheritedAndHiddenMembersIndependently()
    {
        Expression<Func<int, DerivedRow>> original = id => new DerivedRow { Id = id, Number = id };
        var batch = ExpressionTransforms.EditBindings(original, b => b
            .Set(row => row.Id, value => value + 100)
            .Set(row => ((BaseRow)row).Number, value => value + 200)
            .Remove(row => row.Number));
        var row = batch.Compile()(7);
        Assert.Equal(107, row.Id);
        Assert.Equal(0, row.Number);
        Assert.Equal(207, ((BaseRow)row).Number);
        var bindings = ((MemberInitExpression)batch.Body).Bindings;
        Assert.Single(bindings, binding => binding.Member.Name == nameof(BaseRow.Id));
        Assert.Single(bindings, binding => binding.Member.Name == nameof(BaseRow.Number));
    }

    [Fact]
    public void BatchNativeRawValuesPreserveMarkersAndWrappedValuesExpand()
    {
        var increment = Expr<int>.Create(value => value + 1);
        Expression<Func<int, Row>> original = id => new Row { Id = increment.Invoke(id) };
        Expression<Func<int, int>> value = input => increment.Invoke(input) * 2;
        var native = ExpressionTransforms.EditBindings(original, b => b.Set(row => row.Score, value));
        var nativeAssignments = ((MemberInitExpression)native.Body).Bindings.Cast<MemberAssignment>().ToArray();
        Assert.Equal(ExpressionType.Call, nativeAssignments[0].Expression.NodeType);
        Assert.Equal(ExpressionType.Call, ((BinaryExpression)nativeAssignments[1].Expression).Left.NodeType);

        IExpr<int, Row> wrapped = Expr<int>.Create(original);
        var batch = wrapped.EditBindings(b => b
            .Set(row => row.Score, value)
            .Set(row => row.Id, increment)
            .Remove(row => row.Name));
        var assignments = ((MemberInitExpression)batch.GetExpandedExpression().Body).Bindings
            .Cast<MemberAssignment>().ToArray();
        Assert.Equal(ExpressionType.Add, assignments[0].Expression.NodeType);
        Assert.Equal(ExpressionType.Add, ((BinaryExpression)assignments[1].Expression).Left.NodeType);
        Assert.Equal((8, "constructor", 16), Values(batch.Invoke(7)));

        var explicitWrapper = ExpressionTransforms.EditBindings(original, b => b.Set(row => row.Score, increment));
        var mixed = ((MemberInitExpression)explicitWrapper.Body).Bindings.Cast<MemberAssignment>().ToArray();
        Assert.Equal(ExpressionType.Call, mixed[0].Expression.NodeType);
        Assert.Equal(ExpressionType.Add, mixed[1].Expression.NodeType);
    }

    [Fact]
    public void BatchSnapshotIsIndependentAndErrorsDoNotMutateOriginal()
    {
        Expression<Func<int, Row>> original = id => new Row { Id = id };
        BindingEditBuilder<int, Row>? escaped = null;
        var edited = ExpressionTransforms.EditBindings(original, b =>
        {
            escaped = b;
            b.Set(row => row.Score, value => value * 2);
        });
        escaped!.Set(row => row.Score, _ => 42);
        Assert.Equal(14, edited.Compile()(7).Score);
        Assert.Throws<ArgumentException>(() => ExpressionTransforms.EditBindings(original,
            b => b.Set(row => row.Score, _ => 42).Remove(row => row.Name.Length)));
        Assert.Throws<ArgumentNullException>(() => ExpressionTransforms.EditBindings(original, null!));
        Assert.Equal(-1, original.Compile()(7).Score);
    }

    [Fact]
    public void ConditionalEditsAreOrderedAndAllDisabledNativeEditsAreNoOps()
    {
        Expression<Func<int, Row>> basis = id => new Row { Id = id, Name = "initial", Score = id };
        var skipped = ExpressionTransforms.EditBindings(basis, b => b
            .SetIf(false, row => row.Id, value => value + 100)
            .RemoveIf(false, row => row.Name));
        Assert.Same(basis, skipped);

        var edited = Expr<int>.Create(basis).EditBindings(b => b
            .SetIf(true, row => row.Score, value => value * 2)
            .SetIf(false, row => row.Score, value => value * 3)
            .RemoveIf(true, row => row.Name)
            .RemoveIf(false, row => row.Id));
        Assert.Equal((7, "constructor", 14), Values(edited.Invoke(7)));
        Assert.Equal((7, "initial", 7), Values(basis.Compile()(7)));
    }

    [Fact]
    public void ConditionalEditsSkipValidationAndExpansionWhenDisabled()
    {
        Expression<Func<int, Row>> basis = id => new Row { Id = id };
        var failing = new ThrowOnExpansion();
        var native = ExpressionTransforms.EditBindings(basis, b => b
            .SetIf(false, row => row.Score, failing)
            .SetIf(false, row => row.ReadOnly, value => value)
            .RemoveIf(false, row => row.Name.Length)
            .RemoveIf<int>(false, null!));
        Assert.Same(basis, native);

        var wrapped = Expr<int>.Create(basis).EditBindings(b => b
            .SetIf(false, row => row.Score, failing)
            .SetIf(false, row => row.Score, (Expression<Func<int, int>>)null!)
            .RemoveIf(false, row => row.Name.Length));
        Assert.Equal((7, "constructor", -1), Values(wrapped.Invoke(7)));
        Assert.Throws<InvalidOperationException>(() => ExpressionTransforms.EditBindings(basis,
            b => b.SetIf(true, row => row.Score, failing)));
        Assert.Throws<ArgumentException>(() => ExpressionTransforms.EditBindings(basis,
            b => b.RemoveIf(true, row => row.Name.Length)));
    }

    [Fact]
    public void ConditionalSetSupportsCompatibleAndReusableValues()
    {
        Expression<Func<int, BindingInteropRegressionTests.ValueRow>> basis =
            id => new BindingInteropRegressionTests.ValueRow { Id = id };
        Expression<Func<int, List<string>>> names = value => new List<string> { value.ToString() };
        var increment = Expr<int>.Create(value => value + 1);
        var native = ExpressionTransforms.EditBindings(basis, b => b
            .SetIf(true, row => row.Names, names)
            .SetIf(false, row => row.Id, increment)
            .RemoveIf(false, row => row.Names));
        var fluent = Expr<int>.Create(basis).EditBindings(b => b
            .SetIf(true, row => row.Names, names)
            .SetIf(true, row => row.Id, increment)
            .SetIf(true, row => row.Text, _ => null));
        Assert.Equal(new[] { "7" }, native.Compile()(7).Names);
        Assert.Equal(7, native.Compile()(7).Id);
        Assert.Equal(new[] { "7" }, fluent.Invoke(7).Names);
        Assert.Equal(8, fluent.Invoke(7).Id);
        Assert.Null(fluent.Invoke(7).Text);
    }

    private sealed class ThrowOnExpansion : IExpr<int, int>
    {
        public int Invoke(int value) => throw new InvalidOperationException("Must not invoke.");
        public LambdaExpression GetExpandedLambdaExpression() => throw new InvalidOperationException("Must not expand.");
    }

    [Fact]
    public void EmptyAndDisabledBatchesReturnOriginalWrapperWithoutExpandingIt()
    {
        var original = new CountingProjection();
        IExpr<int, Row> interfaceView = original;
        var calls = 0;

        Assert.Same(original, interfaceView.EditBindings(_ => calls++));
        Assert.Same(original, interfaceView.EditBindings(b => b
            .SetIf(false, row => row.Score, new ThrowOnExpansion())
            .RemoveIf(false, row => row.Id)));
        Assert.Equal(1, calls);
        Assert.Equal(0, original.Reads);
    }

    [Fact]
    public void AbsentRemovalPreservesWrapperAndAllExistingCaches()
    {
        var original = new CountingProjection();
        Assert.Equal(7, original.Invoke(7).Id);
        var expanded = original.GetExpandedExpression();
        var update = original.GetMapToExistingAction();

        Assert.Same(original, original.RemoveBinding(row => row.Score));
        Assert.Same(original, original.EditBindings(b => b
            .Remove(row => row.Score)
            .RemoveIf(true, row => row.Name)));
        Assert.Same(expanded, original.GetExpandedExpression());
        Assert.Same(update, original.GetMapToExistingAction());
        Assert.Equal(1, original.Reads);

        var changed = original.EditBindings(b => b.Set(row => row.Score, value => value * 2));
        Assert.NotSame(original, changed);
        Assert.Equal(14, changed.Invoke(7).Score);
        Assert.Equal(-1, original.Invoke(7).Score);
    }

    [Fact]
    public void NoOpExternalIExprStillReturnsCompatibleConcreteWrapper()
    {
        IExpr<int, Row> external = new ExternalProjection();
        var result = external.EditBindings(_ => { });
        Assert.IsAssignableFrom<Expr<int, Row>>(result);
        Assert.Equal(7, result.Invoke(7).Id);
        var removed = external.RemoveBinding(row => row.Score);
        Assert.Equal(-1, removed.Invoke(7).Score);
    }

    private sealed class CountingProjection : Expr<int, Row>
    {
        private readonly Expression<Func<int, Row>> _projection = id => new Row { Id = id };
        public int Reads { get; private set; }

        public override Expression<Func<int, Row>> GetExpression()
        {
            Reads++;
            return _projection;
        }
    }

    private sealed class ExternalProjection : IExpr<int, Row>
    {
        public Row Invoke(int value) => new() { Id = value };
        public LambdaExpression GetExpandedLambdaExpression() =>
            (Expression<Func<int, Row>>)(value => new Row { Id = value });
    }

    private static (int, string, int) Values(Row row) => (row.Id, row.Name, row.Score);

    public sealed class Row
    {
        public int Id { get; set; }
        public string Name { get; set; } = "constructor";
        public int Score { get; set; } = -1;
        public int ReadOnly => Id;
        public List<int> Numbers { get; set; } = new();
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
