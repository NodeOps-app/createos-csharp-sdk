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
        Depth = 1
    }
});
Console.WriteLine($"created: {sandbox.Id}");
try
{
    var result = await sandbox.RunCommandAsync(new RunCommandRequest
    {
        Command = "git",
        Arguments = ["-C", "/workspace/repo", "status", "--short"]
    });
    if (result.Result.ExitCode != 0 || !string.IsNullOrEmpty(result.Result.ErrorMessage)) throw new InvalidOperationException("Repository inspection failed");
    Console.WriteLine("Private repository cloned into /workspace/repo");
    // Run your build or analysis commands here without passing the token.
}
finally
{
    await sandbox.DestroyAsync(CancellationToken.None);
}
