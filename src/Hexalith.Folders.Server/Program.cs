using Hexalith.Folders.CredentialFiles;
using Hexalith.Folders.Server;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
try
{
    builder.AddFoldersServerHost();
}
catch (UnsafeCredentialFileException)
{
    Console.Error.WriteLine(CredentialFileConstants.RejectionMessage);
    Environment.ExitCode = 1;
    return;
}

WebApplication app = builder.Build();
app.UseFoldersServerPipeline();

app.Run();
