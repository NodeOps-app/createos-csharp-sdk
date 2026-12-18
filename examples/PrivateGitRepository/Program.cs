using System.Text.RegularExpressions;
using CreateOS.Sandbox;

const string cloneScript = """
set -eu
umask 077
IFS= read -r GIT_ACCESS_TOKEN
export GIT_ACCESS_TOKEN
helper=$(mktemp)
trap 'rm -f "$helper"' EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
cat > "$helper" <<'ASKPASS'
#!/bin/sh
case "$1" in
  *Username*) printf '%s\n' 'x-access-token' ;;
  *Password*) printf '%s\n' "$GIT_ACCESS_TOKEN" ;;
  *) exit 1 ;;
esac
ASKPASS
chmod 700 "$helper"
export GIT_ASKPASS="$helper" GIT_TERMINAL_PROMPT=0
export GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL=/dev/null LC_ALL=C
mkdir -p "$(dirname "$2")"
git -c credential.helper= -c http.followRedirects=false clone --depth=1 -- "$1" "$2"
unset GIT_ACCESS_TOKEN
git -C "$2" rev-parse HEAD
""";

try
{
    var repo = Environment.GetEnvironmentVariable("GIT_REPO_URL") ?? "";
    var token = Environment.GetEnvironmentVariable("GIT_ACCESS_TOKEN") ?? "";
    if (!Regex.IsMatch(repo, "^https://github[.]com/[A-Za-z0-9_-][A-Za-z0-9_.-]*/[A-Za-z0-9_-][A-Za-z0-9_.-]*$") || repo.Contains('\r') || repo.Contains('\n'))
        throw new ArgumentException("GIT_REPO_URL must be a GitHub HTTPS repository URL");
    if (!repo.EndsWith(".git", StringComparison.Ordinal)) repo += ".git";
    if (token.Length == 0 || token.Contains('\r') || token.Contains('\n'))
        throw new ArgumentException("GIT_ACCESS_TOKEN must be a single-line token");
    var client = new SandboxClient();
    var sandbox = await client.CreateSandboxAsync(new CreateSandboxRequest
    {
        Shape = "s-1vcpu-1gb",
        RootFileSystem = "devbox:1",
        TimeoutMinutes = 10
    });
    try
    {
        var options = new ExecOptions { Timeout = TimeSpan.FromSeconds(180), DisableRetry = true };
        var setup = await sandbox.RunCommandAsync(new RunCommandRequest
        {
            Command = "sh",
            Arguments = ["-c", "command -v git >/dev/null || (apt-get update -qq && apt-get install -y --no-install-recommends git ca-certificates -qq)"]
        }, options);
        if (setup.Result.ExitCode != 0) throw new InvalidOperationException("Git prerequisite setup failed");
        var cloned = await sandbox.RunCommandAsync(new RunCommandRequest
        {
            Command = "sh",
            Arguments = ["-c", cloneScript, "private-git-clone", repo, "/workspace/repo"],
            StandardInput = token + "\n"
        }, options);
        if (cloned.Result.ExitCode != 0) throw new InvalidOperationException("Private clone failed");
        Console.WriteLine("Private repository cloned into /workspace/repo");
        // Run build or analysis commands here without passing the token.
    }
    finally
    {
        await sandbox.DestroyAsync(CancellationToken.None);
    }
}
catch (Exception)
{
    // Suppress raw API error bodies and credentialed command output.
    Console.Error.WriteLine("Private clone failed; check credentials, repository access, and sandbox connectivity");
    Environment.ExitCode = 1;
}
