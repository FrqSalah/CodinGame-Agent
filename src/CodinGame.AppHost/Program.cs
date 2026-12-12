// Local run with the Aspire dashboard: dotnet run --project src/CodinGame.AppHost
// On the VPS, docker compose runs the farm and the dashboard (see deploy/).
var builder = DistributedApplication.CreateBuilder(args);

builder.AddProject<Projects.CodinGame_Cli>("farm")
    .WithArgs("servir")
    .WithEnvironment("FARM_DATA", Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "farm-data")));

builder.Build().Run();
