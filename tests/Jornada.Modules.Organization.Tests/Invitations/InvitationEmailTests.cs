using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Modules.Notifications.Contracts.NotificationRequests;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Invitations;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Invitations;

/// <summary>
/// The invitations by e-mail without the database (RF-ADM-008, D58; BLK-F1-009 part 9e): the shape of the two requests, the arguments the worker gives the
/// job (ids and the instant of the request, never a code nor an address), what the job retries, and the e-mail off of a host without Notifications.
/// </summary>
public sealed class InvitationEmailTests
{
    private static readonly UserId Author = UserId.From(Guid.Parse("0193f3aa-0000-7000-8000-0000000000a1"));
    private static readonly Guid Worker = Guid.Parse("0193f3aa-0000-7000-8000-0000000000e1");

    [Theory]
    [InlineData("Email", true)]
    [InlineData("Sms", true)]
    [InlineData("Printed", false)]
    [InlineData("email", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RF_ADM_008_an_invitation_goes_by_email_or_sms_and_a_printed_code_is_asked_for_elsewhere(string? channel, bool valid)
    {
        var errors = new InviteEmployeeValidator().Validate(new InviteEmployeeCommand(Author, EmployeeScope.WholeTenant, Worker, new InviteEmployeeDraft(channel)));

        errors.Count.ShouldBe(valid ? 0 : 1);
        if (channel == "Printed")
        {
            errors[0].Message.ShouldContain("POST /invitations/print");
        }
    }

    [Fact]
    public void RF_ADM_008_a_resend_takes_1_to_100_invitations_each_once_and_with_its_id()
    {
        var validator = new ResendInvitationsValidator();
        var one = Guid.CreateVersion7();
        IReadOnlyList<Guid>?[] invalid =
        [
            null,
            [],
            [one, one],
            [Guid.Empty],
            [.. Enumerable.Range(0, 101).Select(static _ => Guid.CreateVersion7())],
        ];
        foreach (var ids in invalid)
        {
            validator.Validate(new ResendInvitationsCommand(Author, EmployeeScope.WholeTenant, new ResendInvitationsDraft(ids))).Count.ShouldBe(1, ids is null ? "null" : $"{ids.Count} ids");
        }

        validator.Validate(new ResendInvitationsCommand(Author, EmployeeScope.WholeTenant, new ResendInvitationsDraft([one]))).ShouldBeEmpty();
        validator.Validate(new ResendInvitationsCommand(Author, EmployeeScope.WholeTenant, new ResendInvitationsDraft([.. Enumerable.Range(0, 100).Select(static _ => Guid.CreateVersion7())])))
            .ShouldBeEmpty();
    }

    [Fact]
    public async Task The_worker_gives_the_job_the_ids_and_the_instant_of_the_request_and_nothing_else()
    {
        var jobs = new RecordingJobs();
        var tenant = TenantId.From(Guid.Parse("0193f3aa-0000-7000-8000-00000000000a"));
        var requestedAt = Instant.FromUtc(2026, 12, 17, 15, 4, 5) + Duration.FromTicks(1234567);

        await new InvitationEmailRequestedConsumer(jobs).HandleAsync(
            new InvitationEmailRequestedV1(EmployeeId.From(Worker), Author), new IntegrationEventContext(Guid.CreateVersion7(), tenant, requestedAt), CancellationToken.None);

        var job = jobs.Enqueued.ShouldHaveSingleItem();
        job.ShouldBe((tenant, Worker, Author.Value, requestedAt.ToDateTimeUtc()));
        job.RequestedAtUtc.Kind.ShouldBe(DateTimeKind.Utc);
    }

    [Theory]
    [InlineData(InvitationRules.EmailNotSentCode, true)]
    [InlineData("InvalidStateTransition", true)]
    [InlineData(InvitationRules.EmailRejectedCode, false)]
    public async Task The_job_retries_what_the_provider_did_not_take_and_never_a_refused_email(string code, bool retried)
    {
        var job = new SendInvitationEmailJob(new FailingDispatcher(Error.Failure(code, "x")), NullLogger<SendInvitationEmailJob>.Instance);

        var run = job.RunAsync(TenantId.From(Guid.CreateVersion7()), Worker, Author.Value, DateTime.UnixEpoch, CancellationToken.None);

        if (retried)
        {
            (await Should.ThrowAsync<InvitationEmailNotSentException>(run)).Message.ShouldContain(code);
        }
        else
        {
            await run;
        }
    }

    [Fact]
    public async Task A_host_without_notifications_has_email_off_and_sends_nothing()
    {
        var requests = new NoNotificationRequests();

        requests.EmailEnabled.ShouldBeFalse();
        (await requests.SendActivationEmailAsync(new ActivationEmail(Guid.CreateVersion7(), "lupita.test@example.com", "K7M2QX9P"), CancellationToken.None))
            .ShouldBe(ActivationEmailOutcome.Disabled);
    }

    private sealed class RecordingJobs : IInvitationEmailJobs
    {
        public List<(TenantId Tenant, Guid EmployeeId, Guid RequestedBy, DateTime RequestedAtUtc)> Enqueued { get; } = [];

        public void Enqueue(TenantId tenant, Guid employeeId, Guid requestedBy, DateTime requestedAtUtc) => Enqueued.Add((tenant, employeeId, requestedBy, requestedAtUtc));
    }

    private sealed class FailingDispatcher(Error error) : IDispatcher
    {
        public Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken) => Task.FromResult<Result<TResult>>(error);

        public Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
