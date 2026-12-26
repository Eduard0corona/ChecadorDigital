using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The client and the recurring jobs of Hangfire for a composition of the worker whose tests drive the jobs themselves (without <c>AddJornadaJobServer</c>):
/// the container is validated when it is built, and nothing of a test reaches them, so any call fails.
/// </summary>
internal static class UnusedHangfire
{
    public static IServiceCollection AddUnusedHangfire(this IServiceCollection services)
    {
        services.AddSingleton<IBackgroundJobClient>(new Client());
        return services.AddUnusedRecurringJobs();
    }

    /// <summary>Only the recurring jobs, for a composition whose test records the jobs of the client itself.</summary>
    public static IServiceCollection AddUnusedRecurringJobs(this IServiceCollection services)
    {
        services.AddSingleton<IRecurringJobManager>(new RecurringJobs());
        return services;
    }

    private sealed class Client : IBackgroundJobClient
    {
        public string Create(Job job, IState state) => throw new NotSupportedException("The test drives its jobs itself.");

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException("The test drives its jobs itself.");
    }

    private sealed class RecurringJobs : IRecurringJobManager
    {
        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options) =>
            throw new NotSupportedException("The test drives its jobs itself.");

        public void Trigger(string recurringJobId) => throw new NotSupportedException("The test drives its jobs itself.");

        public void RemoveIfExists(string recurringJobId) => throw new NotSupportedException("The test drives its jobs itself.");
    }
}
