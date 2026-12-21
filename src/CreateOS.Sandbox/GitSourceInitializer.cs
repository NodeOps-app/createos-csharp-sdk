namespace CreateOS.Sandbox;

internal static class GitSourceInitializer
{
    private const string CloneScript = """
set -eu
umask 077
command -v git >/dev/null
IFS= read -r CREATEOS_GIT_USERNAME
IFS= read -r CREATEOS_GIT_PASSWORD
export CREATEOS_GIT_USERNAME CREATEOS_GIT_PASSWORD
helper_dir=$(mktemp -d)
trap 'rm -rf "$helper_dir"' EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
cat > "$helper_dir/askpass" <<'ASKPASS'
#!/bin/sh
case "$1" in
  'Username for '*) printf '%s\n' "$CREATEOS_GIT_USERNAME" ;;
  'Password for '*) printf '%s\n' "$CREATEOS_GIT_PASSWORD" ;;
  *) exit 1 ;;
esac
ASKPASS
chmod 700 "$helper_dir/askpass"
unset GIT_CONFIG_COUNT GIT_CONFIG_PARAMETERS GIT_DIR GIT_WORK_TREE GIT_TEMPLATE_DIR
unset GIT_TRACE GIT_TRACE_PACKET GIT_TRACE_CURL GIT_CURL_VERBOSE
export GIT_ASKPASS="$helper_dir/askpass" GIT_TERMINAL_PROMPT=0 LC_ALL=C
export GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_SYSTEM=/dev/null
mkdir -p /workspace
if [ -z "${3-}" ]; then
  git -c credential.helper= -c http.followRedirects=false clone --depth="$2" -- "$1" /workspace/repo
else
  mkdir /workspace/repo
  git -C /workspace/repo init --quiet
  git -C /workspace/repo remote add origin "$1"
  case "$3" in
    HEAD|refs/*)
      git -C /workspace/repo -c credential.helper= -c http.followRedirects=false fetch --depth="$2" --no-tags origin "$3"
      ;;
    *)
      is_commit=0
      case "$3" in
        *[!0-9a-fA-F]*) ;;
        *) case "${#3}" in 40|64) is_commit=1 ;; esac ;;
      esac
      if [ "$is_commit" = 1 ]; then
        git -C /workspace/repo -c credential.helper= -c http.followRedirects=false fetch --depth="$2" --no-tags origin "$3"
      else
        git -C /workspace/repo -c credential.helper= -c http.followRedirects=false fetch --depth="$2" --no-tags origin "refs/heads/$3" ||
          git -C /workspace/repo -c credential.helper= -c http.followRedirects=false fetch --depth="$2" --no-tags origin "refs/tags/$3"
      fi
      ;;
  esac
  git -C /workspace/repo checkout --quiet --detach FETCH_HEAD
fi
unset CREATEOS_GIT_USERNAME CREATEOS_GIT_PASSWORD

""";

    internal static GitSource Prepare(GitSource source, Uri baseUri)
    {
        if (baseUri.Scheme != Uri.UriSchemeHttps) throw new ArgumentException("Git sources require an HTTPS CreateOS API URL");
        if (source.Type != "git" || source.Url is null || source.Url.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) throw new ArgumentException("Invalid Git source type or URL");
        if (!Uri.TryCreate(source.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || source.Url.Split('/')[2].Contains('@') || source.Url.Contains('?') || source.Url.Contains('#')) throw new ArgumentException("Git sources require an HTTPS URL without credentials, query, or fragment");
        var url = "https" + source.Url[uri.Scheme.Length..];
        if (uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            var path = source.Url[(source.Url.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('/').Skip(1).ToArray();
            var name = path.Length == 2 ? path[1] : "";
            if (name.EndsWith(".git", StringComparison.Ordinal)) name = name[..^4];
            if (path.Length != 2 || path[0].StartsWith('.') || !GitName(path[0]) || !GitName(name)) throw new ArgumentException("Invalid GitHub repository URL");
            if (!url.EndsWith(".git", StringComparison.Ordinal)) url += ".git";
        }
        var username = source.Username ?? "x-access-token";
        var password = source.Password ?? "";
        if (username.Length == 0 || (username + password).IndexOfAny(['\r', '\n', '\0']) >= 0 || (source.Username is not null && password.Length == 0)) throw new ArgumentException("Git credentials must be single-line strings; username requires a password");
        if (source.Depth < 1) throw new ArgumentException("Git depth must be a positive integer");
        ValidateRevision(source.Revision);
        return source with { Url = url, Username = username, Password = password };
    }

    private static bool GitName(string value) => value is not ("" or "." or "..") && value.All(c => char.IsAsciiLetterOrDigit(c) || "_.-".Contains(c));

    internal static async Task InitializeAsync(SandboxInstance sandbox, GitSource source, CreateSandboxOptions? options, CancellationToken token)
    {
        await InitializeCommandAsync(sandbox, new RunCommandRequest { Command = "sh", Arguments = ["-c", CloneScript, "createos-git-source", source.Url, source.Depth.ToString(System.Globalization.CultureInfo.InvariantCulture), source.Revision ?? ""], StandardInput = source.Username + "\n" + source.Password + "\n" }, "Git", options, token).ConfigureAwait(false);
    }

    internal static void ValidateRevision(string? revision)
    {
        if (revision is null) return;
        if (revision.Length == 0 || revision == "@" || revision.StartsWith('-') || revision.StartsWith('/') || revision.EndsWith('/') || revision.EndsWith('.') || revision.Contains("..", StringComparison.Ordinal) || revision.Contains("@{", StringComparison.Ordinal) || revision.Any(c => c <= 32 || c == 127 || "~^:?*[\\".Contains(c)) || revision.Split('/').Any(part => part.Length == 0 || part.StartsWith('.') || part.EndsWith(".lock", StringComparison.Ordinal))) throw new ArgumentException("Invalid Git revision");
    }

    internal static async Task InitializeCommandAsync(SandboxInstance sandbox, RunCommandRequest command, string kind, CreateSandboxOptions? options, CancellationToken token)
    {
        try
        {
            var result = await sandbox.RunCommandAsync(command, new ExecOptions { Headers = options?.Headers, Timeout = options?.Timeout ?? TimeSpan.FromSeconds(180), DisableRetry = true }, token).ConfigureAwait(false);
            if (result.Result.ExitCode == 0 && string.IsNullOrEmpty(result.Result.ErrorMessage)) return;
        }
        catch (Exception) { /* Raw credentialed responses are deliberately withheld. */ }
        using var cleanupBudget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cleanup = "sandbox destruction requested";
        try { await sandbox.DestroyAsync(cleanupBudget.Token).ConfigureAwait(false); }
        catch (Exception) { cleanup = "cleanup failed, destroy it manually"; }
        var message = $"{kind} source initialization failed for sandbox {sandbox.Id}; {cleanup}. Check Git, CA certificates, and repository access.";
        if (token.IsCancellationRequested) throw new OperationCanceledException(message, token);
        throw new InvalidOperationException(message);
    }
}
