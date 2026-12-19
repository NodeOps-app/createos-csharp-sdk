using System.Net;
using System.Text;
using System.Text.Json;
using CreateOS.Sandbox.Internal;
using Xunit;

namespace CreateOS.Sandbox.Tests;

public sealed class GitSourceTests
{
    private static readonly string[] FailureMethods = ["POST", "POST", "DELETE"];
    private const string Password = "offline-source-test-value";
    private static GitSource Source() => new() { Url = "https://github.com/team/.github-private", Username = "x-access-token", Password = Password, Depth = 2 };

    [Fact]
    public async Task SourceStaysOutOfCreateAndCredentialsAreCommandScoped()
    {
        using var handler = new SourceHandler("success");
        var client = Client(handler);
        var sandbox = await client.CreateSandboxAsync(new CreateSandboxRequest { Source = Source() });
        Assert.Equal("sb-source", sandbox.Id);
        Assert.Equal("/workspace/repo", sandbox.Workdir);
        Assert.Equal(2, handler.Bodies.Count);
        Assert.DoesNotContain("source", handler.Bodies[0], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Password, handler.Bodies[0], StringComparison.Ordinal);
        using var body = JsonDocument.Parse(handler.Bodies[1]);
        Assert.Equal($"x-access-token\n{Password}\n", body.RootElement.GetProperty("stdin").GetString());
        Assert.DoesNotContain(Password, body.RootElement.GetProperty("args").ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Password, Source().ToString(), StringComparison.Ordinal);
        var wire = JsonSerializer.Serialize(new CreateSandboxRequest { Source = Source() }, Transport.Json);
        Assert.DoesNotContain("source", wire, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Password, wire, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("exit")]
    [InlineData("agent")]
    [InlineData("transport")]
    [InlineData("cleanup")]
    public async Task FailedCloneRequestsCleanupWithoutLeakingRawErrors(string failure)
    {
        using var handler = new SourceHandler(failure);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Client(handler).CreateSandboxAsync(new CreateSandboxRequest { Source = Source() }));
        Assert.Equal(FailureMethods, handler.Methods);
        Assert.DoesNotContain(Password, error.ToString(), StringComparison.Ordinal);
        Assert.Null(error.InnerException);
        Assert.Contains("sb-source", error.Message, StringComparison.Ordinal);
        if (failure == "cleanup") Assert.Contains("cleanup failed", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellationUsesAnIndependentCleanupToken()
    {
        using var cancellation = new CancellationTokenSource();
        using var handler = new SourceHandler("cancel", cancellation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(handler).CreateSandboxAsync(new CreateSandboxRequest { Source = Source() }, cancellationToken: cancellation.Token));
        Assert.Equal("DELETE", handler.Methods.Last());
    }

    [Fact]
    public async Task InvalidConfigurationIsRejectedBeforeAnyRequest()
    {
        using var handler = new SourceHandler("success");
        var client = new SandboxClient(new SandboxClientOptions { ApiKey = "offline", BaseUri = new Uri("http://localhost:8080"), HttpClientHandler = handler });
        await Assert.ThrowsAsync<ArgumentException>(() => client.CreateSandboxAsync(new CreateSandboxRequest { Source = Source() }));
        Assert.Empty(handler.Methods);
        foreach (var url in new[] { "http://github.com/team/repo", "https://user:pass@github.com/team/repo", "https://github.com/team/..git", "https://github.com/team/.git", "https://github.com/team/repo?", "https://github.com/team/repo#" })
            Assert.Throws<ArgumentException>(() => GitSourceInitializer.Prepare(new GitSource { Url = url }, new Uri("https://api.example.test")));
        Assert.Throws<ArgumentException>(() => GitSourceInitializer.Prepare(Source() with { Depth = 0 }, new Uri("https://api.example.test")));
        Assert.Throws<ArgumentException>(() => GitSourceInitializer.Prepare(Source() with { Password = null }, new Uri("https://api.example.test")));
        Assert.Equal("https://github.com/team/.github-private.git", GitSourceInitializer.Prepare(Source(), new Uri("https://api.example.test")).Url);
    }

    [Fact]
    public async Task DirectoryDefaultsAndOverridesApplyToCommandsStreamsAndProcesses()
    {
        using var handler = new SourceHandler("success");
        var client = Client(handler);
        var sandbox = await client.CreateSandboxAsync(new CreateSandboxRequest { Source = Source() });
        var request = new RunCommandRequest { Command = "printf", Arguments = ["%s", "literal ; $(value)"], StandardInput = "input", EnvironmentVariables = new Dictionary<string, string> { ["TEST"] = "value" } };
        await sandbox.RunCommandAsync(request);
        using var body = JsonDocument.Parse(handler.Bodies.Last());
        Assert.Equal("sh", body.RootElement.GetProperty("cmd").GetString());
        Assert.Equal("/workspace/repo", body.RootElement.GetProperty("args")[3].GetString());
        Assert.Equal("literal ; $(value)", body.RootElement.GetProperty("args")[6].GetString());
        Assert.Equal("input", body.RootElement.GetProperty("stdin").GetString());
        Assert.Equal("value", body.RootElement.GetProperty("env").GetProperty("TEST").GetString());
        Assert.False(body.RootElement.TryGetProperty("cwd", out _));
        Assert.Equal("printf", request.Command);
        await sandbox.RunCommandAsync(request, new ExecOptions { Cwd = "/tmp" });
        using var overridden = JsonDocument.Parse(handler.Bodies.Last()); Assert.Equal("/tmp", overridden.RootElement.GetProperty("args")[3].GetString());
        await foreach (var item in sandbox.StreamCommandAsync(request)) { Assert.NotNull(item); }
        using var streamed = JsonDocument.Parse(handler.Bodies.Last()); Assert.Equal("/workspace/repo", streamed.RootElement.GetProperty("args")[3].GetString());
        await sandbox.Processes.CreateAsync(new ManagedProcessCreateRequest { Command = "pwd" });
        using var process = JsonDocument.Parse(handler.Bodies.Last()); Assert.Equal("/workspace/repo", process.RootElement.GetProperty("cwd").GetString());
        await sandbox.Processes.CreateAsync(new ManagedProcessCreateRequest { Command = "pwd", WorkingDirectory = "/tmp" });
        using var processOverride = JsonDocument.Parse(handler.Bodies.Last()); Assert.Equal("/tmp", processOverride.RootElement.GetProperty("cwd").GetString());
        Assert.Equal(sandbox.Workdir, sandbox.WithAccessToken("offline-delegated").Workdir);
        var plain = await client.CreateSandboxAsync(new CreateSandboxRequest()); Assert.Null(plain.Workdir);
        await plain.RunCommandAsync(request);
        using var ordinary = JsonDocument.Parse(handler.Bodies.Last()); Assert.Equal("printf", ordinary.RootElement.GetProperty("cmd").GetString());
        foreach (var cwd in new[] { "", "relative", "/bad\0path" }) await Assert.ThrowsAsync<ArgumentException>(() => sandbox.RunCommandAsync(request, new ExecOptions { Cwd = cwd }));
    }

    [Fact]
    public async Task ActualHelperUsesPromptPrefixes()
    {
        if (OperatingSystem.IsWindows()) return;
        using var handler = new SourceHandler("success");
        await Client(handler).CreateSandboxAsync(new CreateSandboxRequest { Source = Source() });
        using var body = JsonDocument.Parse(handler.Bodies[1]);
        var script = body.RootElement.GetProperty("args")[1].GetString()!;
        var helper = script.Split("<<'ASKPASS'\n", StringSplitOptions.None)[1].Split("\nASKPASS", StringSplitOptions.None)[0];
        foreach (var (prompt, answer) in new[] { ("Username for 'https://Username.example.test':", "UsernameBot"), ("Password for 'https://UsernameBot@Username.example.test':", "offline-value") })
        {
            var start = new System.Diagnostics.ProcessStartInfo("sh") { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var arg in new[] { "-c", helper, "askpass-test", prompt }) start.ArgumentList.Add(arg);
            start.Environment["CREATEOS_GIT_USERNAME"] = "UsernameBot"; start.Environment["CREATEOS_GIT_PASSWORD"] = "offline-value";
            using var process = System.Diagnostics.Process.Start(start)!; var output = await process.StandardOutput.ReadToEndAsync(); await process.WaitForExitAsync(); Assert.Equal(0, process.ExitCode); Assert.Equal(answer, output.Trim());
        }
        Assert.Equal("https://git.example.test/repo.git", GitSourceInitializer.Prepare(new GitSource { Url = "HTTPS://git.example.test/repo.git" }, new Uri("https://api.example.test")).Url);
    }

    [Fact]
    public async Task DirectoryUsesPhysicalSymlinkTraversal()
    {
        if (OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory("createos-cwd-").FullName;
        try
        {
            var physical = Path.Combine(root, "physical"); var child = Path.Combine(physical, "child"); var lexical = Path.Combine(root, "lexical"); Directory.CreateDirectory(child); Directory.CreateDirectory(lexical); var link = Path.Combine(lexical, "link"); Directory.CreateSymbolicLink(link, child);
            using var handler = new SourceHandler("success"); var sandbox = await Client(handler).CreateSandboxAsync(new CreateSandboxRequest());
            var request = new RunCommandRequest { Command = "pwd", Arguments = ["-P"] };
            await sandbox.RunCommandAsync(request, new ExecOptions { Cwd = link + "/.." });
            using var body = JsonDocument.Parse(handler.Bodies.Last()); var start = new System.Diagnostics.ProcessStartInfo(body.RootElement.GetProperty("cmd").GetString()!) { RedirectStandardOutput = true, UseShellExecute = false };
            foreach (var arg in body.RootElement.GetProperty("args").EnumerateArray()) start.ArgumentList.Add(arg.GetString()!);
            using var process = System.Diagnostics.Process.Start(start)!; var output = await process.StandardOutput.ReadToEndAsync(); await process.WaitForExitAsync(); Assert.Equal(0, process.ExitCode);
            // The physical parent contains child, while the lexical parent does not.
            Assert.True(Directory.Exists(Path.Combine(output.Trim(), "child"))); Assert.Equal("physical", new DirectoryInfo(output.Trim()).Name);
        }
        finally { Directory.Delete(root, true); }
    }

    private static SandboxClient Client(HttpClientHandler handler) => new(new SandboxClientOptions { ApiKey = "offline", BaseUri = new Uri("https://api.example.test"), HttpClientHandler = handler, MaxRetries = 0 });
    private sealed class SourceHandler(string failure, CancellationTokenSource? cancellation = null) : HttpClientHandler
    {
        internal List<string> Methods { get; } = [];
        internal List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Methods.Add(request.Method.Method);
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(token));
            var data = "{\"id\":\"sb-source\",\"status\":\"running\"}";
            var status = HttpStatusCode.OK;
            if (request.Method == HttpMethod.Delete)
            {
                Assert.False(token.IsCancellationRequested);
                data = "{\"status\":\"destroyed\"}";
                if (failure == "cleanup") status = HttpStatusCode.InternalServerError;
            }
            else if (request.RequestUri!.AbsolutePath.EndsWith("/exec", StringComparison.Ordinal))
            {
                if (failure == "cancel") { cancellation!.Cancel(); throw new OperationCanceledException(token); }
                if (failure == "transport") throw new HttpRequestException(Password);
                data = failure == "success" ? "{\"result\":{\"exit_code\":0}}" : failure == "agent" ? $"{{\"result\":{{\"error\":\"{Password}\"}}}}" : $"{{\"result\":{{\"exit_code\":1,\"stderr\":\"{Password}\"}}}}";
            }
            if (request.RequestUri!.AbsolutePath.EndsWith("/processes", StringComparison.Ordinal)) data = "{\"process_id\":\"p-1\"}";
            var json = status == HttpStatusCode.OK ? $"{{\"status\":\"success\",\"data\":{data}}}" : $"{{\"status\":\"error\",\"message\":\"{Password}\"}}";
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json"), RequestMessage = request };
        }
    }
}
