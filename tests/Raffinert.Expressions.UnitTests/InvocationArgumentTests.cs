using System.Linq.Expressions;

namespace Raffinert.Expressions.UnitTests;

/// <summary>Members of an object created as an invocation argument are replaced with the assigned values.</summary>
public class InvocationArgumentTests
{
    [Fact]
    public void AssignedValuesReplaceTheCreatedObject()
    {
        var rule = Expr<Input>.Create(input => input.Row.Total > input.Limit && input.Flag && input.Inner.Limit == 1);
        var expression = Expr<Row>.Create(row => rule.Invoke(new Input
        {
            Row = row,
            Limit = row.Minimum,
            Flag = row.Total < 100,
            Inner = new Input { Limit = 1 }
        }));

        Assert.DoesNotContain("new ", expression.GetExpandedExpression().ToString());
        Assert.True(expression.Invoke(new Row { Total = 5, Minimum = 4 }));
        Assert.False(expression.Invoke(new Row { Total = 5, Minimum = 5 }));
    }

    [Fact]
    public void AnonymousArgumentIsReplaced()
    {
        var rule = Like(new { Row = default(Row)!, Limit = 0 }, input => input.Row.Total > input.Limit);
        var expression = Expr<Row>.Create(row => rule.Invoke(new { Row = row, Limit = row.Minimum }));

        Assert.Equal("row => (row.Total > row.Minimum)", expression.GetExpandedExpression().ToString());
    }

    [Fact]
    public void ValuesPassThroughNestedInvocations()
    {
        var inner = Expr<Input>.Create(input => input.Limit > 1);
        var outer = Expr<Input>.Create(input => inner.Invoke(input) && inner.Invoke(new Input { Limit = input.Limit + 1 }));
        var expression = Expr<Row>.Create(row => outer.Invoke(new Input { Limit = row.Total }));

        Assert.Equal("row => ((row.Total > 1) AndAlso ((row.Total + 1) > 1))", expression.GetExpandedExpression().ToString());
    }

    [Fact]
    public void MembersWithTheirOwnBehaviorAreKept()
    {
        var trimmed = Expr<Input>.Create(input => input.Trimmed);
        var fieldBacked = Expr<Input>.Create(input => input.FieldBacked);
        var computed = Expr<Input>.Create(input => input.Computed);
        var missing = Expr<Input>.Create(input => input.Default);
        var polymorphic = Expr<Base>.Create(input => input.Value);

        Assert.Equal("a", Expr<Row>.Create(row => trimmed.Invoke(new Input { Trimmed = " a " })).Invoke(new Row()));
        Assert.Equal("a", Expr<Row>.Create(row => fieldBacked.Invoke(new Input { FieldBacked = " a " })).Invoke(new Row()));
        Assert.Equal(6, Expr<Row>.Create(row => computed.Invoke(new Input { Limit = 3 })).Invoke(new Row()));
        Assert.Equal(7, Expr<Row>.Create(row => missing.Invoke(new Input { Limit = 3 })).Invoke(new Row()));
        Assert.Equal(2, Expr<Row>.Create(row => polymorphic.Invoke(new Derived { Value = 1 })).Invoke(new Row()));
    }

    [Fact]
    public void SettersThatRunAfterTheAssignmentAreKept()
    {
        var limit = Expr<Input>.Create(input => input.Limit);

        var changed = Expr<Row>.Create(row => limit.Invoke(new Input { Limit = row.Total, DoubleLimit = 4 }));
        var overwritten = Expr<Row>.Create(row => limit.Invoke(new Input { DoubleLimit = 4, Limit = row.Total }));

        Assert.Equal(8, changed.Invoke(new Row { Total = 1 }));
        Assert.Equal(1, overwritten.Invoke(new Row { Total = 1 }));
        Assert.Equal("row => row.Total", overwritten.GetExpandedExpression().ToString());
    }

    [Fact]
    public void ArgumentIsEvaluatedWhereItIsUsed()
    {
        // Substitution decides how often an argument runs, so an argument must not have side effects.
        var twice = Expr<int>.Create(value => value + value);
        var never = Expr<int>.Create(value => 1);

        Assert.Equal("row => (row.Total + row.Total)",
            Expr<Row>.Create(row => twice.Invoke(row.Total)).GetExpandedExpression().ToString());
        Assert.Equal("row => 1", Expr<Row>.Create(row => never.Invoke(row.Total)).GetExpandedExpression().ToString());
    }

    [Fact]
    public void TheWholeObjectAndTheAuthorsOwnCodeAreKept()
    {
        var self = Expr<Input>.Create(input => input);
        var own = Expr<Row>.Create(row => new Input { Limit = row.Total }.Limit);

        Assert.Equal(4, Expr<Row>.Create(row => self.Invoke(new Input { Limit = row.Total })).Invoke(new Row { Total = 4 }).Limit);
        Assert.Contains("new ", Expr<Row>.Create(row => own.Invoke(row)).GetExpandedExpression().ToString());
    }

    private static Expr<T, TResult> Like<T, TResult>(T shape, Expression<Func<T, TResult>> expression) => Expr.Create(expression);

    private sealed class Row
    {
        public int Total { get; set; }
        public int Minimum { get; set; }
    }

    private interface IInput
    {
        int Limit { get; }
    }

    private sealed class Input : IInput
    {
        private string _trimmed = "";

        public Row Row { get; set; } = null!;
        public int Limit { get; set; }
        public bool Flag;
        public Input Inner { get; set; } = null!;
        public int Default { get; set; } = 7;
        public string FieldBacked { get; set => field = value.Trim(); } = "";
        public int Computed => Limit * 2;
        public int DoubleLimit { get => Limit * 2; set => Limit = value * 2; }
        public string Trimmed { get => _trimmed; set => _trimmed = value.Trim(); }
    }

    private class Base
    {
        public virtual int Value { get; set; }
    }

    private sealed class Derived : Base
    {
        public override int Value { get => base.Value + 1; set => base.Value = value; }
    }
}
