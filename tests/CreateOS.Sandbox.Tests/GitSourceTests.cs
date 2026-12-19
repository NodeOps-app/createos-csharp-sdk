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
            var json = status == HttpStatusCode.OK ? $"{{\"status\":\"success\",\"data\":{data}}}" : $"{{\"status\":\"error\",\"message\":\"{Password}\"}}";
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json"), RequestMessage = request };
        }
    }
}
