using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using CliWrap;
using CliWrap.EventStream;
using Microsoft.Extensions.Options;
using TelegramCodexBridge.Models;
using TelegramCodexBridge.Options;

namespace TelegramCodexBridge.Services;

public sealed class CodexProcessRunner
{
    private static readonly Regex SessionIdRegex = new(
        @"session id:\s*(?<id>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly BridgeOptions _options;

    public CodexProcessRunner(IOptions<BridgeOptions> options)
    {
        _options = options.Value;
    }

    public async IAsyncEnumerable<CodexRunUpdate> StreamAsync(
        string repoPath,
        ChatMode mode,
        string prompt,
        SandboxMode? sandboxMode,
        string? codexSessionId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var outputFile = Path.Combine(Path.GetTempPath(), $"telegram-codex-bridge-{Guid.NewGuid():N}.txt");
        var stdoutLines = new List<string>();
        var stderrLines = new List<string>();

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(TimeSpan.FromMinutes(_options.Codex.MaxRuntimeMinutes));

        var command = Cli
            .Wrap(_options.Codex.ExecutablePath)
            .WithArguments(BuildArguments(repoPath, mode, prompt, sandboxMode, codexSessionId, outputFile))
            .WithWorkingDirectory(repoPath)
            .WithValidation(CommandResultValidation.None);

        try
        {
            await foreach (var commandEvent in command.ListenAsync(timeoutSource.Token))
            {
                switch (commandEvent)
                {
                    case StartedCommandEvent started:
                        yield return CodexRunUpdate.Started(started.ProcessId);
                        break;

                    case StandardOutputCommandEvent standardOutput when !string.IsNullOrWhiteSpace(standardOutput.Text):
                        stdoutLines.Add(standardOutput.Text);
                        if (TryExtractSessionId(standardOutput.Text, out var stdoutSessionId))
                        {
                            yield return CodexRunUpdate.Session(stdoutSessionId);
                        }

                        yield return CodexRunUpdate.Output(standardOutput.Text);
                        break;

                    case StandardErrorCommandEvent standardError when !string.IsNullOrWhiteSpace(standardError.Text):
                        stderrLines.Add(standardError.Text);
                        if (TryExtractSessionId(standardError.Text, out var stderrSessionId))
                        {
                            yield return CodexRunUpdate.Session(stderrSessionId);
                        }

                        yield return CodexRunUpdate.Error(standardError.Text);
                        break;

                    case ExitedCommandEvent exited:
                    {
                        var finalMessage = File.Exists(outputFile)
                            ? (await File.ReadAllTextAsync(outputFile, cancellationToken)).Trim()
                            : string.Empty;

                        yield return CodexRunUpdate.Completed(new CodexRunResult(
                            exited.ExitCode,
                            finalMessage,
                            string.Join(Environment.NewLine, stdoutLines).Trim(),
                            string.Join(Environment.NewLine, stderrLines).Trim(),
                            repoPath));
                        yield break;
                    }
                }
            }
        }
        finally
        {
            try
            {
                if (File.Exists(outputFile))
                {
                    File.Delete(outputFile);
                }
            }
            catch
            {
            }
        }
    }

    private IReadOnlyList<string> BuildArguments(string repoPath, ChatMode mode, string prompt, SandboxMode? sandboxMode, string? codexSessionId, string outputFile)
    {
        var isResume = !string.IsNullOrWhiteSpace(codexSessionId);
        var segments = new List<string> { "exec" };
        if (isResume)
        {
            segments.Add("resume");
            segments.Add("-o");
            segments.Add(outputFile);
        }
        else
        {
            segments.Add("--cd");
            segments.Add(repoPath);
            segments.Add("--color");
            segments.Add("never");
            segments.Add("-o");
            segments.Add(outputFile);
            var effectiveSandboxMode = ResolveSandboxMode(mode, sandboxMode);
            if (!string.IsNullOrWhiteSpace(effectiveSandboxMode))
            {
                segments.Add("--sandbox");
                segments.Add(effectiveSandboxMode);
            }
        }

        segments.AddRange(_options.Codex.BaseArguments);
        if (isResume)
        {
            segments.Add(codexSessionId!);
        }

        segments.Add(BuildPrompt(mode, prompt, isResume));
        return segments;
    }

    private string ResolveSandboxMode(ChatMode mode, SandboxMode? requestedSandboxMode)
    {
        var defaultSandbox = SessionStateCodec.ParseOptionalSandboxMode(_options.Codex.SandboxMode) ?? SandboxMode.WorkspaceWrite;

        return mode switch
        {
            ChatMode.Plan => SessionStateCodec.ToStorageValue(SandboxMode.ReadOnly),
            ChatMode.Read => SessionStateCodec.ToStorageValue(SandboxMode.ReadOnly),
            ChatMode.Edit => SessionStateCodec.ToStorageValue(requestedSandboxMode ?? defaultSandbox),
            _ => SessionStateCodec.ToStorageValue(requestedSandboxMode ?? defaultSandbox)
        };
    }

    private static string BuildPrompt(ChatMode mode, string prompt, bool isResume)
    {
        var responseContract =
            "You are replying for a Telegram bridge. Return only the final answer for the user. " +
            "Do not include progress updates, plans, shell transcripts, tool logs, token usage, or boilerplate headers. " +
            "Keep it concise and structured for chat. If blocked, state the blocker in 1-2 short sentences and say exactly what is needed next.";
        var continuationContract = isResume
            ? " Continue the existing conversation context from the resumed Codex session."
            : string.Empty;

        return mode switch
        {
            ChatMode.Plan => $"{responseContract}{continuationContract} Operate in planning mode. Use read-only analysis only. Do not make code changes, run tests, or execute mutating commands. Request: {prompt}",
            ChatMode.Read => $"{responseContract}{continuationContract} Operate in read-only analysis mode. Do not make code changes, run tests, or execute mutating commands. Request: {prompt}",
            ChatMode.Edit => $"{responseContract}{continuationContract} Operate in implementation mode. Make the required code changes when appropriate. Continue working until the request is actually resolved or you hit an external blocker. Prefer repository-owned scripts, documented entrypoints, and workflow instructions over ad hoc commands when they exist. If a test or command fails, diagnose the cause, try another safe local verification path when one exists, and only stop to ask the user when the blocker is external (network, credentials, missing service, permissions, or unavailable tooling). Request: {prompt}",
            _ => $"{responseContract}{continuationContract} Request: {prompt}"
        };
    }

    private static bool TryExtractSessionId(string text, out string sessionId)
    {
        var match = SessionIdRegex.Match(text);
        if (match.Success)
        {
            sessionId = match.Groups["id"].Value;
            return true;
        }

        sessionId = string.Empty;
        return false;
    }
}

public sealed record CodexRunResult(
    int ExitCode,
    string FinalMessage,
    string StandardOutput,
    string StandardError,
    string WorkingDirectory);

public sealed record CodexRunUpdate
{
    private CodexRunUpdate(string kind, string? text, CodexRunResult? result, long? processId, string? sessionId)
    {
        Kind = kind;
        Text = text;
        Result = result;
        ProcessId = processId;
        SessionId = sessionId;
    }

    public string Kind { get; }

    public string? Text { get; }

    public CodexRunResult? Result { get; }

    public long? ProcessId { get; }

    public string? SessionId { get; }

    public static CodexRunUpdate Started(long processId) => new("started", null, null, processId, null);

    public static CodexRunUpdate Session(string sessionId) => new("session", null, null, null, sessionId);

    public static CodexRunUpdate Output(string text) => new("output", text, null, null, null);

    public static CodexRunUpdate Error(string text) => new("error", text, null, null, null);

    public static CodexRunUpdate Completed(CodexRunResult result) => new("completed", null, result, null, null);
}
