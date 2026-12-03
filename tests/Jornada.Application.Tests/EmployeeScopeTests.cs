using System.Linq.Expressions;
using Jornada.Application.Authorization;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Application.Tests;

/// <summary>
/// The scope of a permission over the employees (05 §4.6): its union, and how a query and a check of one employee apply it. The structure of the
/// organization is a double here (<see cref="StructureDouble"/>); the real one, over the closure tables, is in the integration tests
/// (<c>StructureEndpointsTests.Scope</c>).
/// </summary>
public sealed class EmployeeScopeTests
{
    private static readonly OrganizationUnit EmployerX = new(AssignmentScope.Employer, Guid.Parse("0199c000-0000-7000-8000-0000000000e1"));
    private static readonly OrganizationUnit SiteY = new(AssignmentScope.WorkSite, Guid.Parse("0199c000-0000-7000-8000-0000000000e2"));
    private static readonly EmployeeId InX = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-000000000011"));
    private static readonly EmployeeId InY = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-000000000012"));
    private static readonly EmployeeId OwnRecord = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-000000000013"));

    /// <summary>The employee record of the person whose scope it is (the link of their membership): <see cref="OwnRecord"/>.</summary>
    private static readonly EmployeeId Person = OwnRecord;

    /// <summary>The employee record of another person.</summary>
    private static readonly EmployeeId Other = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-000000000002"));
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
        whole.Employee.ShouldBeNull();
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
        scope.Employee.ShouldBe(Person);
        scope.IncludesOwnRecords.ShouldBeTrue();
        scope.IncludesTeam.ShouldBeTrue();
        scope.Units.ShouldBe([EmployerX, SiteY]);

        var unitOnly = EmployeeScope.Within(SiteY);
        unitOnly.Employee.ShouldBeNull();
        unitOnly.IncludesOwnRecords.ShouldBeFalse();
        unitOnly.IncludesTeam.ShouldBeFalse();
    }

    [Fact]
    public void The_team_reaches_the_direct_reports_unless_the_policy_gives_the_whole_chain_and_the_union_keeps_the_wider()
    {
        EmployeeScope.TeamOf(Person).TeamReach.ShouldBe(ManagerReach.DirectReports, "02 §5.2: the direct reports by default");
        EmployeeScope.TeamOf(Person, ManagerReach.WholeChain).TeamReach.ShouldBe(ManagerReach.WholeChain);
        Should.Throw<ArgumentOutOfRangeException>(() => EmployeeScope.TeamOf(Person, (ManagerReach)7));

        EmployeeScope.TeamOf(Person).Union(EmployeeScope.TeamOf(Person, ManagerReach.WholeChain)).TeamReach.ShouldBe(ManagerReach.WholeChain);
        EmployeeScope.TeamOf(Person, ManagerReach.WholeChain).Union(EmployeeScope.OwnRecordsOf(Person)).TeamReach.ShouldBe(ManagerReach.WholeChain);
        EmployeeScope.OwnRecordsOf(Person).Union(EmployeeScope.Within(SiteY)).TeamReach.ShouldBe(ManagerReach.DirectReports, "no team: nothing to widen");
    }

    [Fact]
    public void A_scope_never_mixes_the_records_of_two_persons()
    {
        Should.Throw<ArgumentException>(() => EmployeeScope.OwnRecordsOf(Person).Union(EmployeeScope.TeamOf(Other)));
        EmployeeScope.OwnRecordsOf(Person).Union(EmployeeScope.Within(EmployerX)).Union(EmployeeScope.TeamOf(Person)).Employee.ShouldBe(Person);
        Should.Throw<ArgumentException>(() => EmployeeScope.OwnRecordsOf(default), "the default id is no employee record");
        Should.Throw<ArgumentException>(() => EmployeeScope.TeamOf(default));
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
    public void A_row_whose_employee_is_a_column_wrapped_in_an_id_gives_the_predicate_the_column_itself()
    {
        // The structure of the organization writes its predicate over employee.Value; a row of the module has a Guid column, so its selector is
        // EmployeeId.From(column). From(column).Value is the column: only the column translates to SQL.
        var reached = new[] { InX.Value, OwnRecord.Value };
        var rows = new[] { new GuidRow(InX.Value), new GuidRow(InY.Value), new GuidRow(OwnRecord.Value) }.AsQueryable();
        var query = rows.WhereInScope(EmployeeScope.Within(EmployerX), new ValueStructure(reached), static row => EmployeeId.From(row.Id));

        query.Select(static row => row.Id).ToList().ShouldBe([InX.Value, OwnRecord.Value]);
        var lambda = ((UnaryExpression)((MethodCallExpression)query.Expression).Arguments[1]).Operand.ShouldBeAssignableTo<LambdaExpression>()!;
        var nodes = new NodeCollector();
        nodes.Visit(lambda.Body);
        nodes.Methods.ShouldNotContain(nameof(EmployeeId.From), "From(row.Id).Value became row.Id");
        nodes.Methods.ShouldContain(nameof(Enumerable.Contains));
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

    [Fact]
    public async Task The_employees_of_a_scope_are_none_to_filter_for_the_whole_tenant_nobody_for_nothing_and_otherwise_those_the_structure_reaches()
    {
        var structure = Structure();
        var cancellationToken = TestContext.Current.CancellationToken;

        (await EmployeeScope.WholeTenant.EmployeesAsync(structure, cancellationToken)).ShouldBeNull("RLS already bounds the tenant: nothing to filter");
        (await EmployeeScope.Nothing.EmployeesAsync(structure, cancellationToken)).ShouldNotBeNull().ShouldBeEmpty();
        structure.Questions.ShouldBe(0);

        (await EmployeeScope.Within(EmployerX).EmployeesAsync(structure, cancellationToken)).ShouldBe([InX]);
        (await EmployeeScope.TeamOf(Person).EmployeesAsync(structure, cancellationToken)).ShouldBe([UnderPerson]);
        (await EmployeeScope.OwnRecordsOf(Person).EmployeesAsync(structure, cancellationToken)).ShouldBe([OwnRecord]);
        structure.Questions.ShouldBe(3);
    }

    private static StructureDouble Structure() => new(
    [
        new(InX, Units: [EmployerX]),
        new(InY, Units: [SiteY]),
        new(OwnRecord),
        new(UnderPerson, Manager: Person),
    ]);

    private static IQueryable<Row> Rows() => new[] { new Row(InX), new Row(InY), new Row(OwnRecord), new Row(UnderPerson) }.AsQueryable();

    private static List<EmployeeId> Employees(IQueryable<Row> rows) => [.. rows.Select(static row => row.Employee)];

    private sealed record Row(EmployeeId Employee);

    private sealed record GuidRow(Guid Id);

    /// <summary>A structure whose predicate is over the <c>Value</c> of the id, as the one of the module writes it.</summary>
    private sealed class ValueStructure(Guid[] reached) : IEmployeeScopeFilter
    {
        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope) => employee => reached.Contains(employee.Value);

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) =>
            ValueTask.FromResult(reached.Contains(employee.Value));

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<EmployeeId>>([.. reached.Select(EmployeeId.From)]);
    }

    private sealed class NodeCollector : ExpressionVisitor
    {
        public List<ExpressionType> Types { get; } = [];

        public HashSet<ParameterExpression> Parameters { get; } = [];

        public List<string> Methods { get; } = [];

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

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            Methods.Add(node.Method.Name);
            return base.VisitMethodCall(node);
        }
    }
}

/// <summary>
/// A double of the structure of the organization: each employee with their current direct manager and the units they are adscribed to. The predicate is a membership in the set of employees the scope reaches (an <c>IN</c> for a provider); it counts the questions.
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

    public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken)
    {
        Questions++;
        return ValueTask.FromResult<IReadOnlyList<EmployeeId>>([.. Reached(scope)]);
    }

    private List<EmployeeId> Reached(EmployeeScope scope) =>
    [
        .. employees
            .Where(employee => (scope.IncludesOwnRecords && employee.Id == scope.Employee)
                || (scope.IncludesTeam && employee.Manager == scope.Employee)
                || employee.Units.Intersect(scope.Units).Any())
            .Select(static employee => employee.Id),
    ];

    internal sealed record Employee(EmployeeId Id, EmployeeId? Manager = null, OrganizationUnit[]? Units = null)
    {
        public OrganizationUnit[] Units { get; } = Units ?? [];
    }
}
