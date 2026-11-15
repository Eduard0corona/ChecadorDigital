using Jornada.Worker;
using Microsoft.Extensions.Hosting;

// Worker host skeleton (BLK-F0-003); the composition lives in WorkerHost so it can be tested.
using var host = WorkerHost.CreateBuilder(args).Build();
await host.RunAsync();
