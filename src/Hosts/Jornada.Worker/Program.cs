using Jornada.Worker;

// Worker host (BLK-F0-003); the composition lives in WorkerHost so it can be tested. Its only endpoints are the probes (BLK-F0-008).
var app = WorkerHost.Build(WorkerHost.CreateBuilder(args));
await app.RunAsync();

/// <summary>Entry point type made public so integration tests can host the real application (WebApplicationFactory).</summary>
public partial class Program;
