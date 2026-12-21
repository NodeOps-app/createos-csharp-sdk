using CreateOS.Sandbox;
var client = new SandboxClient();
var sandbox = await client.CreateSandboxAsync(new CreateSandboxRequest
{
    Shape = "s-1vcpu-1gb",
    RootFileSystem = "devbox:1",
    TimeoutMinutes = 10,
    Source = new ArchiveSource { Url = Environment.GetEnvironmentVariable("ARCHIVE_URL") ?? "", StripComponents = 1 }
});
Console.WriteLine($"created: {sandbox.Id}");
try
{
    var location = await sandbox.RunCommandAsync(new RunCommandRequest { Command = "pwd" }, new ExecOptions { Cwd = "/tmp" });
    if (location.Result.ExitCode != 0 || !string.IsNullOrEmpty(location.Result.ErrorMessage) || location.Result.StandardOutput.Trim() != "/tmp") throw new InvalidOperationException("Working directory override failed");
    var result = await sandbox.RunCommandAsync(new RunCommandRequest { Command = "pwd" });
    if (!string.IsNullOrEmpty(result.Result.ErrorMessage) || result.Result.ExitCode != 0 || result.Result.StandardOutput.Trim() != "/workspace/repo") throw new InvalidOperationException("Archive inspection failed");
    Console.WriteLine("Archive initialized into /workspace/repo");
}
finally
{
    await sandbox.DestroyAsync(CancellationToken.None);
    Console.WriteLine($"destroyed: {sandbox.Id}");
}
