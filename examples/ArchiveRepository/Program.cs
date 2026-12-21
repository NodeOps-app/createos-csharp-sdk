using CreateOS.Sandbox;
var client = new SandboxClient();
var sandbox = await client.CreateSandboxAsync(new CreateSandboxRequest
{
    Shape = "s-1vcpu-1gb",
    RootFileSystem = "devbox:1",
    TimeoutMinutes = 10,
    Source = new ArchiveSource { Url = Environment.GetEnvironmentVariable("ARCHIVE_URL") ?? "", StripComponents = 1 }
});
try
{
    var result = await sandbox.RunCommandAsync(new RunCommandRequest { Command = "pwd" });
    if (result.Result.ExitCode != 0 || result.Result.StandardOutput.Trim() != "/workspace/repo") throw new InvalidOperationException("Archive inspection failed");
    Console.WriteLine("Archive initialized into /workspace/repo");
}
finally { await sandbox.DestroyAsync(CancellationToken.None); }
