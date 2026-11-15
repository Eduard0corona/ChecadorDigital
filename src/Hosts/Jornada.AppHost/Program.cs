using Jornada.AppHost;

// Local development orchestration only (05 §3.3). The model lives in JornadaAppModel so a test can build it without starting
// containers (there is no Docker in CI for this block).
var builder = DistributedApplication.CreateBuilder(args);

JornadaAppModel.Build(builder);

builder.Build().Run();
