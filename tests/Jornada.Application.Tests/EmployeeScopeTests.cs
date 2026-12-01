using System.Linq.Expressions;
using Jornada.Application.Authorization;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Application.Tests;

/// <summary>
/// The scope of a permission over the employees (05 §4.6): its union, and how a query and a check of one employee apply it. The structure of the
/// organization is a double here (<see cref="StructureDouble"/>); the real one, over the closure tables, arrives with BLK-F1-002.
/// </summary>
public sealed class EmployeeScopeTests
{
    private static readonly UserId Person = UserId.From(Guid.Parse("0199c000-0000-7000-8000-000000000001"));
    private static readonly UserId Other = UserId.From(Guid.Parse("0199c000-0000-7000-8000-000000000002"));
    private static readonly OrganizationUnit EmployerX = new(AssignmentScope.Employer, Guid.Parse("0199c000-0000-7000-8000-0000000000e1"));
    private static readonly OrganizationUnit SiteY = new(AssignmentScope.WorkSite, Guid.Parse("0199c000-0000-7000-8000-0000000000e2"));
    private static readonly EmployeeId InX = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-000000000011"));
    private static readonly EmployeeId InY = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-000000000012"));
    private static readonly EmployeeId OwnRecord = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-000000000013"));
    private static readonly EmployeeId UnderPerson = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-000000000014"));

    [Fact]
    public void A_unit_is_an_employer_a_work_site_a_department_or_a_team_with_an_id()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new OrganizationUnit(AssignmentScope.Tenant, Guid.NewGuid()));
        Should.Throw<ArgumentOutOfRangeException>(() => new OrganizationUnit(AssignmentScope.Self, Guid.NewGuid()));
        Should.Throw<ArgumentOutOfRangeException>(() => new OrganizationUnit((AssignmentScope)42, Guid.NewGuid()));
        Should.Throw<ArgumentException>(() => new OrganizationUnit(AssignmentScope.Department, Guid.Empty));
        new OrganizationUnit(AssignmentScope.Team, EmployerX.Id).ShouldBe(new OrganizationUnit(AssignmentScope.Team, EmployerX.Id));
        new OrganizationUnit(AssignmentScope.Team, EmployerX.Id).ShouldNotBe(new OrganizationUnit(AssignmentScope.Department, EmployerX.Id));
    }

    [Fact]
    public void Nothing_reaches_nobody_and_the_whole_tenant_absorbs_any_other_scope()
    {
        EmployeeScope.Nothing.IsNothing.ShouldBeTrue();
        EmployeeScope.Nothing.IsWholeTenant.ShouldBeFalse();
        EmployeeScope.WholeTenant.IsNothing.ShouldBeFalse();
        EmployeeScope.Nothing.Union(EmployeeScope.Nothing).IsNothing.ShouldBeTrue();

        var whole = EmployeeScope.OwnRecordsOf(Person).Union(EmployeeScope.Within(EmployerX)).Union(EmployeeScope.WholeTenant);
        whole.ShouldBeSameAs(EmployeeScope.WholeTenant);
        EmployeeScope.WholeTenant.Union(EmployeeScope.TeamOf(Person)).ShouldBeSameAs(EmployeeScope.WholeTenant);
        whole.Units.ShouldBeEmpty();
        whole.Person.ShouldBeNull();
    }

    [Fact]
    public void The_union_keeps_the_own_records_the_team_and_each_unit_once()
    {
        var scope = EmployeeScope.Within(EmployerX)
            .Union(EmployeeScope.OwnRecordsOf(Person))
            .Union(EmployeeScope.Within(SiteY))
            .Union(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, EmployerX.Id)))
            .Union(EmployeeScope.TeamOf(Person))
            .Union(EmployeeScope.Nothing);

        scope.IsNothing.ShouldBeFalse();
        scope.IsWholeTenant.ShouldBeFalse();
        scope.Person.ShouldBe(Person);
        scope.IncludesOwnRecords.ShouldBeTrue();
        scope.IncludesTeam.ShouldBeTrue();
        scope.Units.ShouldBe([EmployerX, SiteY]);

        var unitOnly = EmployeeScope.Within(SiteY);
        unitOnly.Person.ShouldBeNull();
        unitOnly.IncludesOwnRecords.ShouldBeFalse();
        unitOnly.IncludesTeam.ShouldBeFalse();
    }

    [Fact]
    public void A_scope_never_mixes_the_records_of_two_persons()
    {
        Should.Throw<ArgumentException>(() => EmployeeScope.OwnRecordsOf(Person).Union(EmployeeScope.TeamOf(Other)));
        EmployeeScope.OwnRecordsOf(Person).Union(EmployeeScope.Within(EmployerX)).Union(EmployeeScope.TeamOf(Person)).Person.ShouldBe(Person);
    }

    [Fact]
    public void The_whole_tenant_keeps_every_row_and_nothing_keeps_none_without_asking_the_structure()
    {
        var structure = Structure();
        var rows = Rows();

        rows.WhereInScope(EmployeeScope.WholeTenant, structure, static row => row.Employee).ShouldBeSameAs(rows, "RLS bounds the tenant: no predicate at all");
        rows.WhereInScope(EmployeeScope.Nothing, structure, static row => row.Employee).ShouldBeEmpty();
        structure.Questions.ShouldBe(0);
    }

    [Fact]
    public void A_query_keeps_the_rows_of_the_employees_the_structure_puts_in_the_scope()
    {
        var structure = Structure();

        Employees(Rows().WhereInScope(EmployeeScope.Within(EmployerX), structure, static row => row.Employee)).ShouldBe([InX]);
        Employees(Rows().WhereInScope(EmployeeScope.Within(SiteY).Union(EmployeeScope.OwnRecordsOf(Person)), structure, static row => row.Employee))
            .ShouldBe([InY, OwnRecord]);
        Employees(Rows().WhereInScope(EmployeeScope.TeamOf(Person), structure, static row => row.Employee)).ShouldBe([UnderPerson]);
        Employees(Rows().WhereInScope(EmployeeScope.OwnRecordsOf(Other), structure, static row => row.Employee)).ShouldBeEmpty();
        structure.Questions.ShouldBe(4);
    }

    [Fact]
    public void The_predicate_of_a_query_is_one_expression_tree_over_the_row_that_a_provider_can_translate()
    {
        var query = Rows().WhereInScope(EmployeeScope.Within(EmployerX), Structure(), static row => row.Employee);

        // Where(source, Quote(row => <predicate of the structure on row.Employee>)): the parameter of the structure is gone and nothing is invoked.
        var where = query.Expression.ShouldBeAssignableTo<MethodCallExpression>()!;
        where.Method.Name.ShouldBe(nameof(Queryable.Where));
        var lambda = ((UnaryExpression)where.Arguments[1]).Operand.ShouldBeAssignableTo<LambdaExpression>()!;
        lambda.Parameters.Single().Type.ShouldBe(typeof(Row));
        var nodes = new NodeCollector();
        nodes.Visit(lambda.Body);
        nodes.Types.ShouldNotContain(ExpressionType.Invoke);
        nodes.Parameters.ShouldBe([lambda.Parameters.Single()]);
    }

    [Fact]
    public async Task One_employee_is_in_the_whole_tenant_never_in_nothing_and_otherwise_where_the_structure_says()
    {
        var structure = Structure();
        var cancellationToken = TestContext.Current.CancellationToken;

        (await EmployeeScope.WholeTenant.IncludesAsync(InY, structure, cancellationToken)).ShouldBeTrue();
        (await EmployeeScope.Nothing.IncludesAsync(InX, structure, cancellationToken)).ShouldBeFalse();
        structure.Questions.ShouldBe(0);

        (await EmployeeScope.Within(EmployerX).IncludesAsync(InX, structure, cancellationToken)).ShouldBeTrue();
        (await EmployeeScope.Within(EmployerX).IncludesAsync(InY, structure, cancellationToken)).ShouldBeFalse();
        (await EmployeeScope.OwnRecordsOf(Person).IncludesAsync(OwnRecord, structure, cancellationToken)).ShouldBeTrue();
        (await EmployeeScope.TeamOf(Person).IncludesAsync(OwnRecord, structure, cancellationToken)).ShouldBeFalse();
        structure.Questions.ShouldBe(4);
    }

    private static StructureDouble Structure() => new(
    [
        new(InX, Units: [EmployerX]),
        new(InY, Units: [SiteY]),
        new(OwnRecord, Person: Person),
        new(UnderPerson, Manager: Person),
    ]);

    private static IQueryable<Row> Rows() => new[] { new Row(InX), new Row(InY), new Row(OwnRecord), new Row(UnderPerson) }.AsQueryable();

    private static List<EmployeeId> Employees(IQueryable<Row> rows) => [.. rows.Select(static row => row.Employee)];

    private sealed record Row(EmployeeId Employee);

    private sealed class NodeCollector : ExpressionVisitor
    {
        public List<ExpressionType> Types { get; } = [];

        public HashSet<ParameterExpression> Parameters { get; } = [];

        public override Expression? Visit(Expression? node)
        {
            if (node is not null)
            {
                Types.Add(node.NodeType);
            }

            return base.Visit(node);
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            Parameters.Add(node);
            return base.VisitParameter(node);
        }
    }
}

/// <summary>
/// A double of the structure of the organization: each employee with the person whose record it is, their current direct manager and the units they are
/// adscribed to. The predicate is a membership in the set of employees the scope reaches (an <c>IN</c> for a provider); it counts the questions.
/// </summary>
internal sealed class StructureDouble(IReadOnlyList<StructureDouble.Employee> employees) : IEmployeeScopeFilter
{
    public int Questions { get; private set; }

    public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope)
    {
        Questions++;
        var reached = Reached(scope);
        return employee => reached.Contains(employee);
    }

    public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken)
    {
        Questions++;
        return ValueTask.FromResult(Reached(scope).Contains(employee));
    }

    private List<EmployeeId> Reached(EmployeeScope scope) =>
    [
        .. employees
            .Where(employee => (scope.IncludesOwnRecords && employee.Person == scope.Person)
                || (scope.IncludesTeam && employee.Manager == scope.Person)
                || employee.Units.Intersect(scope.Units).Any())
            .Select(static employee => employee.Id),
    ];

    internal sealed record Employee(EmployeeId Id, UserId? Person = null, UserId? Manager = null, OrganizationUnit[]? Units = null)
    {
        public OrganizationUnit[] Units { get; } = Units ?? [];
    }
}
