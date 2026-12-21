using CreateOS.Sandbox;

var client = new SandboxClient();
var sandbox = await client.CreateSandboxAsync(new CreateSandboxRequest
{
    Shape = "s-1vcpu-1gb",
    RootFileSystem = "devbox:1",
    TimeoutMinutes = 10,
    Source = new GitSource
    {
        Url = Environment.GetEnvironmentVariable("GIT_REPO_URL") ?? "",
        Username = "x-access-token",
        Password = Environment.GetEnvironmentVariable("GIT_ACCESS_TOKEN"),
        Revision = Environment.GetEnvironmentVariable("GIT_REVISION"),
        Depth = 1
    }
});
Console.WriteLine($"created: {sandbox.Id}");
try
{
    var location = await sandbox.RunCommandAsync(new RunCommandRequest { Command = "pwd" }, new ExecOptions { Cwd = "/tmp" });
    if (location.Result.ExitCode != 0 || !string.IsNullOrEmpty(location.Result.ErrorMessage) || location.Result.StandardOutput.Trim() != "/tmp") throw new InvalidOperationException("Working directory override failed");
    var result = await sandbox.RunCommandAsync(new RunCommandRequest
    {
        Command = "git",
        Arguments = ["status", "--short"]
    });
    if (result.Result.ExitCode != 0 || !string.IsNullOrEmpty(result.Result.ErrorMessage)) throw new InvalidOperationException("Repository inspection failed");
    Console.WriteLine("Private repository cloned into /workspace/repo");
    // Run your build or analysis commands here without passing the token.
}
finally
{
    await sandbox.DestroyAsync(CancellationToken.None);
}
