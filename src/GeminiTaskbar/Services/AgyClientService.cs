using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GeminiTaskbar.Interop;
using GeminiTaskbar.Models;

namespace GeminiTaskbar.Services;

public sealed record AgyStreamChunk(
    string? TextDelta,
    string? ConversationId,
    bool IsCompleted,
    string? FinalResponse,
    string? ErrorMessage);

public sealed partial class AgyClientService : IDisposable
{
    private static readonly TimeSpan StreamInactivityTimeout = TimeSpan.FromSeconds(95);
    private static readonly TimeSpan CancelStderrWaitTimeout = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan MergedPathCacheDuration = TimeSpan.FromSeconds(30);
    private static readonly ConcurrentDictionary<string, string> ExecutableCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object MergedPathLock = new();
    private static string? _cachedMergedPath;
    private static long _cachedMergedPathTicks;

    private readonly ProcessJobTracker _jobTracker = new();
    private readonly HiddenDesktopLauncher _hiddenLauncher = new();

    public Task<AgyStreamChunk> StreamPromptAsync(
        string prompt,
        string model,
        string? conversationId,
        string? agyExePath,
        Action<string> onDelta,
        Action<string>? onConversationId = null,
        CancellationToken cancellationToken = default)
    {
        return StreamProviderPromptAsync(
            AiProvider.Gemini,
            prompt,
            model,
            conversationId,
            agyExePath,
            onDelta,
            onConversationId,
            onStatus: null,
            cancellationToken);
    }

    public Task<AgyStreamChunk> StreamProviderPromptAsync(
        AiProvider provider,
        string prompt,
        string model,
        string? conversationId,
        string? exePath,
        Action<string> onDelta,
        Action<string>? onConversationId = null,
        CancellationToken cancellationToken = default)
    {
        return StreamProviderPromptAsync(
            provider,
            prompt,
            model,
            conversationId,
            exePath,
            onDelta,
            onConversationId,
            onStatus: null,
            cancellationToken);
    }

    public async Task<AgyStreamChunk> StreamProviderPromptAsync(
        AiProvider provider,
        string prompt,
        string model,
        string? conversationId,
        string? exePath,
        Action<string> onDelta,
        Action<string>? onConversationId,
        Action<string>? onStatus,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onDelta);

        if (string.IsNullOrWhiteSpace(prompt))
        {
            return new AgyStreamChunk(null, conversationId, true, null, "Boş bir istem gönderilemez.");
        }

        string cliName = GetCliName(provider);
        string? currentConversationId = string.IsNullOrWhiteSpace(conversationId) ? null : conversationId.Trim();
        string cacheKey = $"{provider}:{exePath?.Trim() ?? string.Empty}";

        // Discover and launch on a background thread on an invisible Win32 desktop so zero console
        // windows can ever flash (even from grandchild processes like git.exe or conhost.exe).
        var (session, resolvedCandidate, lastStartException) = await Task.Run(() =>
        {
            var candidates = ResolveExecutableCandidates(provider, exePath);
            HiddenProcessSession? started = null;
            string? usedCandidate = null;
            Exception? lastEx = null;

            foreach (string candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var startInfo = BuildStartInfo(provider, candidate, prompt, model, currentConversationId);
                try
                {
                    HiddenProcessSession? hiddenSession = _hiddenLauncher.TryStart(startInfo, _jobTracker, out Exception? hiddenEx);
                    if (hiddenSession is not null)
                    {
                        if (cancellationToken.IsCancellationRequested)
                        {
                            hiddenSession.KillTree();
                            hiddenSession.Dispose();
                            cancellationToken.ThrowIfCancellationRequested();
                        }

                        started = hiddenSession;
                        usedCandidate = candidate;
                        break;
                    }

                    // Fallback to standard Process.Start only if CreateDesktop is unavailable.
                    var candidateProcess = new Process
                    {
                        StartInfo = startInfo,
                        EnableRaisingEvents = true
                    };

                    if (candidateProcess.Start())
                    {
                        _jobTracker.TryAssignProcess(candidateProcess);
                        try { candidateProcess.StandardInput.Close(); } catch { }

                        var fallbackSession = new HiddenProcessSession(candidateProcess);
                        if (cancellationToken.IsCancellationRequested)
                        {
                            fallbackSession.KillTree();
                            fallbackSession.Dispose();
                            cancellationToken.ThrowIfCancellationRequested();
                        }

                        started = fallbackSession;
                        usedCandidate = candidate;
                        break;
                    }

                    candidateProcess.Dispose();
                    lastEx = hiddenEx;
                }
                catch (Win32Exception ex)
                {
                    lastEx = ex;
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    lastEx = ex;
                }
            }

            return (started, usedCandidate, lastEx);
        }, cancellationToken).ConfigureAwait(false);

        if (session is null)
        {
            ExecutableCache.TryRemove(cacheKey, out _);
            bool notFound = lastStartException is FileNotFoundException
                || (lastStartException is Win32Exception win32 && win32.NativeErrorCode is 2 or 3);

            string friendlyError = notFound
                ? $"'{cliName}' CLI aracı bu bilgisayarda bulunamadı. Sağ tık → Sağlayıcı menüsünden kurulu başka bir CLI seçebilir, Ayarlar'dan özel yol belirleyebilir veya Alt+Enter ile Gemini uygulamasını kullanabilirsiniz."
                : $"{cliName} başlatılamadı: {lastStartException?.Message ?? "Yürütülebilir dosya çalıştırılamadı."}";

            return new AgyStreamChunk(
                null,
                currentConversationId,
                true,
                null,
                friendlyError);
        }

        if (!string.IsNullOrWhiteSpace(resolvedCandidate))
        {
            ExecutableCache[cacheKey] = resolvedCandidate;
        }

        using (session)
        using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        using (timeoutCts.Token.Register(() => session.KillTree()))
        {
            var accumulated = new StringBuilder();
            var nonJsonStdoutLines = new List<string>();
            bool streamedAnyDelta = false;
            bool receivedResultEvent = false;
            string? finalResponse = null;
            string? errorMessage = null;
            string? notifiedConversationId = currentConversationId;
            bool timedOut = false;

            void NotifyConversationId(string? id)
            {
                if (string.IsNullOrWhiteSpace(id))
                {
                    return;
                }

                string trimmed = id.Trim();
                currentConversationId = trimmed;
                if (!string.Equals(notifiedConversationId, trimmed, StringComparison.Ordinal))
                {
                    notifiedConversationId = trimmed;
                    onConversationId?.Invoke(trimmed);
                }
            }

            Task<string> stderrTask = ReadAllSafeAsync(session.StandardError);
            timeoutCts.CancelAfter(StreamInactivityTimeout);

            try
            {
                while (true)
                {
                    timeoutCts.Token.ThrowIfCancellationRequested();

                    string? line = await session.StandardOutput
                        .ReadLineAsync(timeoutCts.Token)
                        .ConfigureAwait(false);

                    if (line is null)
                    {
                        break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    // Reset inactivity deadline only when the CLI emits non-empty output.
                    timeoutCts.CancelAfter(StreamInactivityTimeout);

                    bool parsedJson = ProcessNdjsonLine(
                        provider,
                        line,
                        NotifyConversationId,
                        delta =>
                        {
                            streamedAnyDelta = true;
                            accumulated.Append(delta);
                            onDelta(delta);
                        },
                        status => onStatus?.Invoke(status),
                        ref receivedResultEvent,
                        ref finalResponse,
                        ref errorMessage,
                        () => streamedAnyDelta);

                    if (!parsedJson && nonJsonStdoutLines.Count < 8)
                    {
                        nonJsonStdoutLines.Add(line.Trim());
                    }
                }

                await session.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                timedOut = true;
                session.KillTree();
            }
            catch (OperationCanceledException)
            {
                session.KillTree();
                await WaitStderrBoundedAsync(stderrTask).ConfigureAwait(false);
                throw;
            }

            string stderr = (await WaitStderrBoundedAsync(stderrTask).ConfigureAwait(false)).Trim();

            if (timedOut)
            {
                return new AgyStreamChunk(
                    null,
                    currentConversationId,
                    true,
                    accumulated.Length > 0 ? accumulated.ToString() : null,
                    $"{cliName} yanıtı zaman aşımına uğradı (95 sn). Tekrar deneyin veya Terminalde Aç ile oturumu kontrol edin.");
            }

            if (!string.IsNullOrWhiteSpace(errorMessage))
            {
                return new AgyStreamChunk(
                    null,
                    currentConversationId,
                    true,
                    finalResponse ?? (accumulated.Length > 0 ? accumulated.ToString() : null),
                    errorMessage);
            }

            if (session.ExitCode != 0 && !receivedResultEvent)
            {
                string fallbackError = BuildFallbackErrorMessage(cliName, session.ExitCode, stderr, nonJsonStdoutLines);

                return new AgyStreamChunk(
                    null,
                    currentConversationId,
                    true,
                    accumulated.Length > 0 ? accumulated.ToString() : null,
                    fallbackError);
            }

            string? resolvedResponse = !string.IsNullOrEmpty(finalResponse)
                ? finalResponse
                : (accumulated.Length > 0 ? accumulated.ToString() : null);

            if (string.IsNullOrWhiteSpace(resolvedResponse) && nonJsonStdoutLines.Count > 0)
            {
                resolvedResponse = string.Join(Environment.NewLine, nonJsonStdoutLines);
            }

            if (string.IsNullOrWhiteSpace(resolvedResponse))
            {
                string emptyHint = !string.IsNullOrWhiteSpace(stderr)
                    ? stderr
                    : $"{cliName} boş yanıt döndürdü. Oturum açma veya model kotasını kontrol etmek için Terminalde Aç'ı kullanabilirsiniz.";

                return new AgyStreamChunk(
                    null,
                    currentConversationId,
                    true,
                    null,
                    emptyHint);
            }

            return new AgyStreamChunk(
                null,
                currentConversationId,
                true,
                resolvedResponse,
                null);
        }
    }

    public static bool IsProviderCliAvailable(AiProvider provider, string? configuredExePath)
    {
        string resolved = ResolvePrimaryExecutable(provider, configuredExePath);
        if (File.Exists(resolved))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(FindExecutableOnMergedPath(resolved))
            || !string.IsNullOrWhiteSpace(FindExecutableOnMergedPath(resolved + ".exe"))
            || !string.IsNullOrWhiteSpace(FindExecutableOnMergedPath(resolved + ".cmd"));
    }

    public static string ResolvePrimaryExecutable(AiProvider provider, string? configuredExePath)
    {
        var candidates = ResolveExecutableCandidates(provider, configuredExePath);
        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return candidates.Count > 0 ? candidates[0] : GetCliName(provider);
    }

    internal static void ApplyMergedEnvironmentPath(ProcessStartInfo psi)
    {
        string mergedPath = BuildMergedPath();
        if (!string.IsNullOrWhiteSpace(mergedPath))
        {
            psi.Environment["PATH"] = mergedPath;
        }
    }

    internal static string? FindExecutableOnMergedPath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        string merged = BuildMergedPath();
        foreach (string rawDir in merged.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = rawDir.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            try
            {
                string candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }

        return null;
    }

    internal static ProcessStartInfo BuildStartInfo(
        AiProvider provider,
        string executablePath,
        string prompt,
        string model,
        string? conversationId)
    {
        string workspaceDir = EnsureIsolatedWorkspaceDirectory();

        var psi = new ProcessStartInfo
        {
            WorkingDirectory = workspaceDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        ApplyMergedEnvironmentPath(psi);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["NO_COLOR"] = "1";
        psi.Environment["TERM"] = "dumb";

        if (IsBatchScript(executablePath))
        {
            if (TryResolveNodeCommandFromBatch(executablePath, out string? nodeExe, out string? scriptPath))
            {
                psi.FileName = nodeExe!;
                psi.ArgumentList.Add(scriptPath!);
            }
            else
            {
                // Avoid cmd.exe shell injection/newline truncation by sanitizing single-line fallback only if non-Node .cmd.
                psi.FileName = "cmd.exe";
                psi.ArgumentList.Add("/d");
                psi.ArgumentList.Add("/c");
                psi.ArgumentList.Add(executablePath);
                prompt = SanitizeForCmdFallback(prompt);
            }
        }
        else
        {
            psi.FileName = executablePath;
        }

        switch (provider)
        {
            case AiProvider.Claude:
                AppendClaudeArguments(psi.ArgumentList, prompt, model, conversationId);
                break;

            case AiProvider.ChatGpt:
                AppendCodexArguments(psi.ArgumentList, prompt, model, conversationId);
                break;

            default:
                AppendGeminiArguments(psi.ArgumentList, prompt, model, conversationId);
                break;
        }

        return psi;
    }

    internal static void AppendGeminiArguments(
        ICollection<string> args,
        string prompt,
        string model,
        string? conversationId)
    {
        // --no-server isolates this invocation with an embedded server so cancelling/closing
        // QuickAnswerWindow never kills or corrupts a shared agy server daemon.
        // --sandbox restricts terminal execution for prompt-injection defense.
        args.Add("--no-server");
        args.Add("--sandbox");
        args.Add("--effort");
        args.Add("low");
        args.Add("--print-timeout");
        args.Add("90s");
        args.Add("--output-format");
        args.Add("stream-json");
        args.Add("--disable-slash-commands");

        if (!string.IsNullOrWhiteSpace(model))
        {
            args.Add("--model");
            args.Add(model.Trim());
        }

        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            args.Add("--conversation");
            args.Add(conversationId.Trim());
        }

        args.Add("-p");
        args.Add(prompt);
    }

    internal static void AppendClaudeArguments(
        ICollection<string> args,
        string prompt,
        string model,
        string? conversationId)
    {
        if (!string.IsNullOrWhiteSpace(model))
        {
            args.Add("--model");
            args.Add(model.Trim());
        }

        args.Add("--effort");
        args.Add("low");
        args.Add("--output-format");
        args.Add("stream-json");
        args.Add("--verbose");
        args.Add("--include-partial-messages");
        args.Add("--strict-mcp-config");
        args.Add("--setting-sources");
        args.Add(string.Empty);
        args.Add("--tools");
        args.Add(string.Empty);
        args.Add("--disable-slash-commands");

        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            args.Add("--resume");
            args.Add(conversationId.Trim());
        }

        args.Add("-p");
        // End-of-options marker prevents prompts starting with '-' (e.g. "-5 + 3") from being parsed as CLI flags.
        args.Add("--");
        args.Add(prompt);
    }

    internal static void AppendCodexArguments(
        ICollection<string> args,
        string prompt,
        string model,
        string? conversationId)
    {
        args.Add("exec");

        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            args.Add("resume");
            args.Add(conversationId.Trim());
        }

        args.Add("--json");
        args.Add("--sandbox");
        args.Add("read-only");
        args.Add("--skip-git-repo-check");

        if (!string.IsNullOrWhiteSpace(model))
        {
            args.Add("--model");
            args.Add(model.Trim());
        }

        // End-of-options marker prevents prompts starting with '-' (e.g. "-5 + 3") from being parsed as CLI flags.
        args.Add("--");
        args.Add(prompt);
    }

    internal static bool ProcessNdjsonLine(
        AiProvider provider,
        string line,
        Action<string?> onConversationId,
        Action<string> emitDelta,
        Action<string> emitStatus,
        ref bool receivedResultEvent,
        ref string? finalResponse,
        ref string? errorMessage,
        Func<bool> hasStreamedAnyDelta)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return false;
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            switch (provider)
            {
                case AiProvider.Claude:
                    ProcessClaudeEvent(
                        root,
                        onConversationId,
                        emitDelta,
                        ref receivedResultEvent,
                        ref finalResponse,
                        ref errorMessage,
                        hasStreamedAnyDelta);
                    break;

                case AiProvider.ChatGpt:
                    ProcessCodexEvent(
                        root,
                        onConversationId,
                        emitDelta,
                        ref receivedResultEvent,
                        ref finalResponse,
                        ref errorMessage,
                        hasStreamedAnyDelta);
                    break;

                default:
                    ProcessGeminiEvent(
                        root,
                        onConversationId,
                        emitDelta,
                        emitStatus,
                        ref receivedResultEvent,
                        ref finalResponse,
                        ref errorMessage,
                        hasStreamedAnyDelta);
                    break;
            }
        }

        return true;
    }

    private static void ProcessGeminiEvent(
        JsonElement root,
        Action<string?> onConversationId,
        Action<string> emitDelta,
        Action<string> emitStatus,
        ref bool receivedResultEvent,
        ref string? finalResponse,
        ref string? errorMessage,
        Func<bool> hasStreamedAnyDelta)
    {
        string? eventName = TryGetString(root, "event");
        string? rootConversationId = TryGetString(root, "conversation_id");
        if (!string.IsNullOrWhiteSpace(rootConversationId))
        {
            onConversationId(rootConversationId);
        }

        if (string.Equals(eventName, "init", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (string.Equals(eventName, "error", StringComparison.OrdinalIgnoreCase))
        {
            receivedResultEvent = true;
            string? err = TryGetErrorString(root, "error") ?? TryGetErrorString(root, "message");
            errorMessage = !string.IsNullOrWhiteSpace(err)
                ? err
                : "agy çalıştırılırken bir hata oluştu.";
            return;
        }

        if (string.Equals(eventName, "step_update", StringComparison.OrdinalIgnoreCase))
        {
            if (!root.TryGetProperty("step_update", out JsonElement stepUpdate) ||
                stepUpdate.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            onConversationId(TryGetString(stepUpdate, "conversation_id"));

            string? stepType = TryGetString(stepUpdate, "step_type");
            if (string.Equals(stepType, "tool", StringComparison.OrdinalIgnoreCase))
            {
                string? toolState = TryGetString(stepUpdate, "state");
                string? toolName = TryGetString(stepUpdate, "tool_name");
                if (string.Equals(toolState, "ACTIVE", StringComparison.OrdinalIgnoreCase))
                {
                    emitStatus(FormatToolStatusMessage(toolName));
                }

                return;
            }

            if (!string.Equals(stepType, "agent_response", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string? delta = TryGetString(stepUpdate, "text_delta");
            if (!string.IsNullOrEmpty(delta))
            {
                emitDelta(delta);
            }

            return;
        }

        if (string.Equals(eventName, "result", StringComparison.OrdinalIgnoreCase))
        {
            receivedResultEvent = true;

            JsonElement resultElement = root.TryGetProperty("result", out JsonElement nested) &&
                                        nested.ValueKind == JsonValueKind.Object
                ? nested
                : root;

            onConversationId(TryGetString(resultElement, "conversation_id"));

            string? status = TryGetString(resultElement, "status");
            string? response = TryGetString(resultElement, "response");
            string? error = TryGetErrorString(resultElement, "error");

            if (!string.IsNullOrEmpty(response))
            {
                finalResponse = response;
            }

            if (string.Equals(status, "ERROR", StringComparison.OrdinalIgnoreCase))
            {
                errorMessage = !string.IsNullOrWhiteSpace(error)
                    ? error
                    : "agy yanıt oluştururken bir hata bildirdi.";
                return;
            }

            if (!string.IsNullOrEmpty(response) && !hasStreamedAnyDelta())
            {
                emitDelta(response);
            }
        }
    }

    private static string FormatToolStatusMessage(string? toolName) => toolName?.Trim().ToLowerInvariant() switch
    {
        "search_web" => "Web'de aranıyor...",
        "read_url_content" => "Sayfa içeriği okunuyor...",
        "view_file" or "find_by_name" or "grep_search" or "list_dir" => "Dosyalar inceleniyor...",
        _ => "Yanıt hazırlanıyor..."
    };

    private static void ProcessClaudeEvent(
        JsonElement root,
        Action<string?> onConversationId,
        Action<string> emitDelta,
        ref bool receivedResultEvent,
        ref string? finalResponse,
        ref string? errorMessage,
        Func<bool> hasStreamedAnyDelta)
    {
        string? sessionId = TryGetString(root, "session_id");
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            onConversationId(sessionId);
        }

        string? type = TryGetString(root, "type");
        if (string.IsNullOrWhiteSpace(type))
        {
            return;
        }

        if (string.Equals(type, "stream_event", StringComparison.OrdinalIgnoreCase))
        {
            if (!root.TryGetProperty("event", out JsonElement eventElement) ||
                eventElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            string? eventType = TryGetString(eventElement, "type");
            if (!string.Equals(eventType, "content_block_delta", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!eventElement.TryGetProperty("delta", out JsonElement deltaElement) ||
                deltaElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            string? deltaType = TryGetString(deltaElement, "type");
            if (!string.Equals(deltaType, "text_delta", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string? text = TryGetString(deltaElement, "text");
            if (!string.IsNullOrEmpty(text))
            {
                emitDelta(text);
            }

            return;
        }

        if (string.Equals(type, "assistant", StringComparison.OrdinalIgnoreCase))
        {
            if (hasStreamedAnyDelta())
            {
                return;
            }

            if (!root.TryGetProperty("message", out JsonElement messageElement) ||
                messageElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (!messageElement.TryGetProperty("content", out JsonElement contentElement) ||
                contentElement.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (JsonElement item in contentElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string? itemType = TryGetString(item, "type");
                if (!string.Equals(itemType, "text", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? text = TryGetString(item, "text");
                if (!string.IsNullOrEmpty(text))
                {
                    emitDelta(text);
                }
            }

            return;
        }

        if (string.Equals(type, "result", StringComparison.OrdinalIgnoreCase))
        {
            receivedResultEvent = true;

            bool isError = root.TryGetProperty("is_error", out JsonElement isErrorElement) &&
                           isErrorElement.ValueKind == JsonValueKind.True;

            if (isError)
            {
                string? resultError = TryGetErrorString(root, "result");
                if (string.IsNullOrWhiteSpace(resultError))
                {
                    resultError = TryGetErrorString(root, "error");
                }

                errorMessage = !string.IsNullOrWhiteSpace(resultError)
                    ? resultError
                    : "claude yanıt oluştururken bir hata bildirdi.";
                return;
            }

            string? resultText = TryGetString(root, "result");
            if (!string.IsNullOrEmpty(resultText))
            {
                finalResponse = resultText;
                if (!hasStreamedAnyDelta())
                {
                    emitDelta(resultText);
                }
            }
        }
    }

    private static void ProcessCodexEvent(
        JsonElement root,
        Action<string?> onConversationId,
        Action<string> emitDelta,
        ref bool receivedResultEvent,
        ref string? finalResponse,
        ref string? errorMessage,
        Func<bool> hasStreamedAnyDelta)
    {
        string? type = TryGetString(root, "type");
        if (string.IsNullOrWhiteSpace(type))
        {
            return;
        }

        if (string.Equals(type, "thread.started", StringComparison.OrdinalIgnoreCase))
        {
            onConversationId(TryGetString(root, "thread_id"));
            return;
        }

        if (string.Equals(type, "item.agent_message.delta", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(type, "response.output_text.delta", StringComparison.OrdinalIgnoreCase))
        {
            string? delta = TryGetString(root, "delta");
            if (!string.IsNullOrEmpty(delta))
            {
                emitDelta(delta);
            }

            return;
        }

        if (string.Equals(type, "item.completed", StringComparison.OrdinalIgnoreCase))
        {
            if (!root.TryGetProperty("item", out JsonElement itemElement) ||
                itemElement.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            string? itemType = TryGetString(itemElement, "type");
            if (!string.Equals(itemType, "agent_message", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string? text = TryGetString(itemElement, "text");
            if (!string.IsNullOrEmpty(text))
            {
                finalResponse = text;
                if (!hasStreamedAnyDelta())
                {
                    emitDelta(text);
                }
            }

            return;
        }

        if (string.Equals(type, "turn.completed", StringComparison.OrdinalIgnoreCase))
        {
            receivedResultEvent = true;
            // Clear any transient warning/reconnect error emitted earlier in the turn if the turn completed.
            errorMessage = null;
            return;
        }

        if (string.Equals(type, "error", StringComparison.OrdinalIgnoreCase))
        {
            string? message = TryGetErrorString(root, "message");
            if (string.IsNullOrWhiteSpace(message))
            {
                message = TryGetErrorString(root, "error");
            }

            // Record error so it surfaces if the turn never completes, while turn.completed clears transient warnings.
            errorMessage = !string.IsNullOrWhiteSpace(message)
                ? message
                : "codex yanıt oluştururken bir hata bildirdi.";
            return;
        }

        if (string.Equals(type, "turn.failed", StringComparison.OrdinalIgnoreCase))
        {
            receivedResultEvent = true;

            string? message = null;
            if (root.TryGetProperty("error", out JsonElement errorElement) &&
                errorElement.ValueKind == JsonValueKind.Object)
            {
                message = TryGetErrorString(errorElement, "message");
            }
            else
            {
                message = TryGetErrorString(root, "error");
            }

            errorMessage = !string.IsNullOrWhiteSpace(message)
                ? message
                : "codex yanıt oluştururken bir hata bildirdi.";
        }
    }

    private static List<string> ResolveExecutableCandidates(AiProvider provider, string? exePath)
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCandidate(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }

            string trimmed = candidate.Trim();
            if (seen.Add(trimmed))
            {
                results.Add(trimmed);
            }
        }

        string trimmedExePath = exePath?.Trim() ?? string.Empty;
        string cacheKey = $"{provider}:{trimmedExePath}";
        if (ExecutableCache.TryGetValue(cacheKey, out string? cached) &&
            (!Path.IsPathRooted(cached) || File.Exists(cached)))
        {
            AddCandidate(cached);
        }

        bool useDefaultDiscovery = provider switch
        {
            AiProvider.Claude => string.IsNullOrEmpty(trimmedExePath) ||
                                 string.Equals(trimmedExePath, "claude", StringComparison.OrdinalIgnoreCase),
            AiProvider.ChatGpt => string.IsNullOrEmpty(trimmedExePath) ||
                                  string.Equals(trimmedExePath, "codex", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(trimmedExePath, "chatgpt", StringComparison.OrdinalIgnoreCase),
            _ => string.IsNullOrEmpty(trimmedExePath) ||
                 string.Equals(trimmedExePath, "agy", StringComparison.OrdinalIgnoreCase)
        };

        if (!useDefaultDiscovery)
        {
            AddCandidate(trimmedExePath);
            return results;
        }

        switch (provider)
        {
            case AiProvider.Claude:
                AddMergedPathExecutables(AddCandidate, "claude.exe", "claude.cmd");
                AddWingetExecutables(AddCandidate, "Anthropic.ClaudeCode_*", "claude.exe");
                AddCandidate("claude");
                break;

            case AiProvider.ChatGpt:
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (!string.IsNullOrWhiteSpace(appData))
                {
                    try
                    {
                        string npmCodexCmd = Path.Combine(appData, "npm", "codex.cmd");
                        if (File.Exists(npmCodexCmd))
                        {
                            AddCandidate(npmCodexCmd);
                        }
                    }
                    catch
                    {
                        // Ignore inaccessible AppData path.
                    }
                }

                AddMergedPathExecutables(AddCandidate, "codex.exe", "codex.cmd");
                AddCandidate("codex");
                break;

            default:
                AddMergedPathExecutables(AddCandidate, "agy.exe", "agy.cmd");
                AddWingetExecutables(AddCandidate, "Google.AntigravityCLI_*", "agy.exe");
                AddCandidate("agy");
                break;
        }

        return results;
    }

    private static string BuildMergedPath()
    {
        long now = Stopwatch.GetTimestamp();
        lock (MergedPathLock)
        {
            if (_cachedMergedPath is not null &&
                Stopwatch.GetElapsedTime(_cachedMergedPathTicks, now) < MergedPathCacheDuration)
            {
                return _cachedMergedPath;
            }
        }

        var parts = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AppendRaw(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            foreach (string entry in raw.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = entry.Trim().Trim('"');
                if (!string.IsNullOrWhiteSpace(trimmed) && seen.Add(trimmed))
                {
                    parts.Add(trimmed);
                }
            }
        }

        AppendRaw(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Process));
        AppendRaw(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User));
        AppendRaw(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine));

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            AppendRaw(Path.Combine(localAppData, "Microsoft", "WinGet", "Links"));
        }

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            AppendRaw(Path.Combine(appData, "npm"));
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            AppendRaw(Path.Combine(userProfile, ".gemini", "bin"));
        }

        string merged = string.Join(Path.PathSeparator, parts);
        lock (MergedPathLock)
        {
            _cachedMergedPath = merged;
            _cachedMergedPathTicks = now;
        }

        return merged;
    }

    private static void AddMergedPathExecutables(Action<string?> addCandidate, params string[] fileNames)
    {
        string merged = BuildMergedPath();
        foreach (string rawDir in merged.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string fileName in fileNames)
            {
                try
                {
                    string candidate = Path.Combine(rawDir, fileName);
                    if (File.Exists(candidate))
                    {
                        addCandidate(candidate);
                    }
                }
                catch
                {
                    // Ignore malformed PATH entries.
                }
            }
        }
    }

    private static void AddWingetExecutables(
        Action<string?> addCandidate,
        string packagePattern,
        string exeFileName)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            return;
        }

        string wingetPackagesDir = Path.Combine(localAppData, "Microsoft", "WinGet", "Packages");
        if (!Directory.Exists(wingetPackagesDir))
        {
            return;
        }

        try
        {
            var packageDirs = Directory
                .EnumerateDirectories(wingetPackagesDir, packagePattern)
                .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase);

            foreach (string packageDir in packageDirs)
            {
                string directExe = Path.Combine(packageDir, exeFileName);
                if (File.Exists(directExe))
                {
                    addCandidate(directExe);
                    continue;
                }

                foreach (string nestedExe in Directory.EnumerateFiles(packageDir, exeFileName, SearchOption.AllDirectories))
                {
                    addCandidate(nestedExe);
                }
            }
        }
        catch
        {
            // Ignore inaccessible package directories.
        }
    }

    internal static string EnsureIsolatedWorkspaceDirectory()
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Yakishi",
                "GeminiTaskbar",
                "CliWorkspace");
            Directory.CreateDirectory(dir);
            return dir;
        }
        catch
        {
            return Path.GetTempPath();
        }
    }

    private static string GetCliName(AiProvider provider) => provider switch
    {
        AiProvider.Claude => "claude",
        AiProvider.ChatGpt => "codex",
        _ => "agy"
    };

    private static bool IsBatchScript(string path)
    {
        return path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TryResolveNodeCommandFromBatch(
        string cmdPath,
        out string? nodeExe,
        out string? scriptPath)
    {
        nodeExe = null;
        scriptPath = null;

        try
        {
            string? dir = Path.GetDirectoryName(cmdPath);
            if (string.IsNullOrWhiteSpace(dir))
            {
                return false;
            }

            // 1. Parse npm-generated .cmd shim ("%dp0%\node_modules\...\cli.js") generically.
            if (File.Exists(cmdPath))
            {
                string content = File.ReadAllText(cmdPath);
                Match match = NpmShimScriptRegex().Match(content);
                if (match.Success)
                {
                    string relativeScript = match.Groups["rel"].Value
                        .Replace('/', Path.DirectorySeparatorChar)
                        .Replace('\\', Path.DirectorySeparatorChar)
                        .TrimStart(Path.DirectorySeparatorChar);
                    string candidateScript = Path.GetFullPath(Path.Combine(dir, relativeScript));
                    if (File.Exists(candidateScript) && TryFindNodeExecutable(dir, out nodeExe))
                    {
                        scriptPath = candidateScript;
                        return true;
                    }
                }
            }

            // 2. Fallback for standard @openai/codex npm layout.
            string codexScript = Path.Combine(dir, "node_modules", "@openai", "codex", "bin", "codex.js");
            if (File.Exists(codexScript) && TryFindNodeExecutable(dir, out nodeExe))
            {
                scriptPath = codexScript;
                return true;
            }
        }
        catch
        {
            // Fall back to cmd.exe wrapper.
        }

        return false;
    }

    private static bool TryFindNodeExecutable(string shimDir, out string? nodeExe)
    {
        string localNode = Path.Combine(shimDir, "node.exe");
        if (File.Exists(localNode))
        {
            nodeExe = localNode;
            return true;
        }

        nodeExe = FindExecutableOnMergedPath("node.exe");
        return !string.IsNullOrWhiteSpace(nodeExe);
    }

    private static string SanitizeForCmdFallback(string prompt)
    {
        // Strip control/newline/shell metacharacters only when forced through cmd.exe for a non-Node batch script.
        return prompt
            .Replace("\r\n", " ")
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Replace("\"", "'")
            .Replace("%", "%%")
            .Replace("&", " ")
            .Replace("|", " ")
            .Replace("^", " ")
            .Replace("<", " ")
            .Replace(">", " ")
            .Replace("!", " ");
    }

    internal static string BuildFallbackErrorMessage(
        string cliName,
        int exitCode,
        string stderr,
        List<string> nonJsonStdoutLines)
    {
        string raw = !string.IsNullOrWhiteSpace(stderr)
            ? stderr
            : (nonJsonStdoutLines.Count > 0 ? string.Join(Environment.NewLine, nonJsonStdoutLines) : string.Empty);

        if (LooksLikeAuthRequired(raw))
        {
            return $"{cliName} oturum açma gerektiriyor. 'Terminalde Aç' düğmesiyle giriş yapıp tekrar deneyin.";
        }

        if (!string.IsNullOrWhiteSpace(raw))
        {
            return raw;
        }

        return $"{cliName} işlemi beklenmedik şekilde sonlandı (kod: {exitCode}).";
    }

    internal static bool LooksLikeAuthRequired(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return false;
        }

        return message.Contains("not logged in", StringComparison.OrdinalIgnoreCase)
            || message.Contains("please login", StringComparison.OrdinalIgnoreCase)
            || message.Contains("sign in", StringComparison.OrdinalIgnoreCase)
            || message.Contains("authenticate", StringComparison.OrdinalIgnoreCase)
            || message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)
            || message.Contains("401", StringComparison.OrdinalIgnoreCase)
            || message.Contains("api key", StringComparison.OrdinalIgnoreCase)
            || message.Contains("oturum", StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement property))
        {
            return null;
        }

        return property.ValueKind == JsonValueKind.String ? property.GetString() : null;
    }

    private static string? TryGetErrorString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out JsonElement property))
        {
            return null;
        }

        return property.ValueKind switch
        {
            JsonValueKind.String => property.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => property.GetRawText()
        };
    }

    private static async Task<string> ReadAllSafeAsync(StreamReader reader)
    {
        try
        {
            return await reader.ReadToEndAsync().ConfigureAwait(false);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static async Task<string> WaitStderrBoundedAsync(Task<string> stderrTask)
    {
        try
        {
            return await stderrTask.WaitAsync(CancelStderrWaitTimeout).ConfigureAwait(false);
        }
        catch
        {
            return string.Empty;
        }
    }

    public void Dispose()
    {
        _hiddenLauncher.Dispose();
        _jobTracker.Dispose();
    }

    [GeneratedRegex(@"%dp0%[\\/](?<rel>[^""\s]+\.(?:m?c?js))", RegexOptions.IgnoreCase)]
    private static partial Regex NpmShimScriptRegex();
}
