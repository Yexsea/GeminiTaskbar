using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using GeminiTaskbar.Models;

namespace GeminiTaskbar.Services;

public sealed record AgyStreamChunk(
    string? TextDelta,
    string? ConversationId,
    bool IsCompleted,
    string? FinalResponse,
    string? ErrorMessage);

public sealed class AgyClientService
{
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
            cancellationToken);
    }

    public async Task<AgyStreamChunk> StreamProviderPromptAsync(
        AiProvider provider,
        string prompt,
        string model,
        string? conversationId,
        string? exePath,
        Action<string> onDelta,
        Action<string>? onConversationId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onDelta);

        if (string.IsNullOrWhiteSpace(prompt))
        {
            return new AgyStreamChunk(null, conversationId, true, null, "Boş bir istem gönderilemez.");
        }

        string cliName = GetCliName(provider);
        string? currentConversationId = string.IsNullOrWhiteSpace(conversationId) ? null : conversationId.Trim();

        // Run executable discovery and Process.Start on a background thread so the WPF UI animation never hitches!
        var (process, lastStartException) = await Task.Run(() =>
        {
            var candidates = ResolveExecutableCandidates(provider, exePath);
            Process? started = null;
            Exception? lastEx = null;

            foreach (string candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var startInfo = BuildStartInfo(provider, candidate, prompt, model, currentConversationId);
                try
                {
                    var candidateProcess = new Process
                    {
                        StartInfo = startInfo,
                        EnableRaisingEvents = true
                    };

                    if (candidateProcess.Start())
                    {
                        try { candidateProcess.StandardInput.Close(); } catch { }
                        if (cancellationToken.IsCancellationRequested)
                        {
                            TryKillProcessTree(candidateProcess, SafeGetPid(candidateProcess));
                            candidateProcess.Dispose();
                            cancellationToken.ThrowIfCancellationRequested();
                        }

                        started = candidateProcess;
                        break;
                    }

                    candidateProcess.Dispose();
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

            return (started, lastEx);
        }, cancellationToken).ConfigureAwait(false);

        if (process is null)
        {
            string detail = lastStartException?.Message ?? $"{cliName} yürütülebilir dosyası bulunamadı.";
            return new AgyStreamChunk(
                null,
                currentConversationId,
                true,
                null,
                $"{cliName} başlatılamadı: {detail}");
        }

        int processId = SafeGetPid(process);

        using (process)
        using (cancellationToken.Register(() => TryKillProcessTree(process, processId)))
        {
            var accumulated = new StringBuilder();
            bool streamedAnyDelta = false;
            bool receivedResultEvent = false;
            string? finalResponse = null;
            string? errorMessage = null;
            string? notifiedConversationId = currentConversationId;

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

            Task<string> stderrTask = ReadAllSafeAsync(process.StandardError);

            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string? line = await process.StandardOutput
                        .ReadLineAsync(cancellationToken)
                        .ConfigureAwait(false);

                    if (line is null)
                    {
                        break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    ProcessNdjsonLine(
                        provider,
                        line,
                        NotifyConversationId,
                        delta =>
                        {
                            streamedAnyDelta = true;
                            accumulated.Append(delta);
                            onDelta(delta);
                        },
                        ref receivedResultEvent,
                        ref finalResponse,
                        ref errorMessage,
                        () => streamedAnyDelta);
                }

                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKillProcessTree(process, processId);
                _ = await stderrTask.ConfigureAwait(false);
                throw;
            }

            string stderr = (await stderrTask.ConfigureAwait(false)).Trim();

            if (!string.IsNullOrWhiteSpace(errorMessage))
            {
                return new AgyStreamChunk(
                    null,
                    currentConversationId,
                    true,
                    finalResponse ?? (accumulated.Length > 0 ? accumulated.ToString() : null),
                    errorMessage);
            }

            if (process.ExitCode != 0 && !receivedResultEvent)
            {
                string fallbackError = string.IsNullOrWhiteSpace(stderr)
                    ? $"{cliName} işlemi beklenmedik şekilde sonlandı (kod: {process.ExitCode})."
                    : stderr;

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

            return new AgyStreamChunk(
                null,
                currentConversationId,
                true,
                resolvedResponse,
                null);
        }
    }

    private static string GetCliName(AiProvider provider) => provider switch
    {
        AiProvider.Claude => "claude",
        AiProvider.ChatGpt => "codex",
        _ => "agy"
    };

    private static ProcessStartInfo BuildStartInfo(
        AiProvider provider,
        string executablePath,
        string prompt,
        string model,
        string? conversationId)
    {
        var psi = new ProcessStartInfo
        {
            WorkingDirectory = Path.GetTempPath(),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (provider == AiProvider.ChatGpt && IsBatchScript(executablePath))
        {
            if (TryResolveCodexNodeCommand(executablePath, out string? nodeExe, out string? codexScript))
            {
                psi.FileName = nodeExe!;
                psi.ArgumentList.Add(codexScript!);
            }
            else
            {
                psi.FileName = "cmd.exe";
                psi.ArgumentList.Add("/d");
                psi.ArgumentList.Add("/c");
                psi.ArgumentList.Add(executablePath);
            }
        }
        else if (IsBatchScript(executablePath))
        {
            psi.FileName = "cmd.exe";
            psi.ArgumentList.Add("/d");
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add(executablePath);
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

    private static void AppendGeminiArguments(
        ICollection<string> args,
        string prompt,
        string model,
        string? conversationId)
    {
        args.Add("-p");
        args.Add(prompt);

        if (!string.IsNullOrWhiteSpace(model))
        {
            args.Add("--model");
            args.Add(model.Trim());
        }

        args.Add("--output-format");
        args.Add("stream-json");
        args.Add("--disable-slash-commands");

        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            args.Add("--conversation");
            args.Add(conversationId);
        }
    }

    private static void AppendClaudeArguments(
        ICollection<string> args,
        string prompt,
        string model,
        string? conversationId)
    {
        args.Add("-p");
        args.Add(prompt);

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
            args.Add(conversationId);
        }
    }

    private static void AppendCodexArguments(
        ICollection<string> args,
        string prompt,
        string model,
        string? conversationId)
    {
        args.Add("exec");

        if (!string.IsNullOrWhiteSpace(conversationId))
        {
            args.Add("resume");
            args.Add(conversationId);
        }

        args.Add("--json");
        args.Add("--skip-git-repo-check");

        if (!string.IsNullOrWhiteSpace(model))
        {
            args.Add("--model");
            args.Add(model.Trim());
        }

        args.Add(prompt);
    }

    private static void ProcessNdjsonLine(
        AiProvider provider,
        string line,
        Action<string?> onConversationId,
        Action<string> emitDelta,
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
            return;
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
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
                        ref receivedResultEvent,
                        ref finalResponse,
                        ref errorMessage,
                        hasStreamedAnyDelta);
                    break;
            }
        }
    }

    private static void ProcessGeminiEvent(
        JsonElement root,
        Action<string?> onConversationId,
        Action<string> emitDelta,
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

        if (string.Equals(eventName, "step_update", StringComparison.OrdinalIgnoreCase))
        {
            if (!root.TryGetProperty("step_update", out JsonElement stepUpdate) ||
                stepUpdate.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            onConversationId(TryGetString(stepUpdate, "conversation_id"));

            string? stepType = TryGetString(stepUpdate, "step_type");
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
            return;
        }

        if (string.Equals(type, "error", StringComparison.OrdinalIgnoreCase))
        {
            string? message = TryGetErrorString(root, "message");
            if (string.IsNullOrWhiteSpace(message))
            {
                message = TryGetErrorString(root, "error");
            }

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
                AddCandidate("claude");
                AddPathExecutables(AddCandidate, "claude.exe");
                AddWingetExecutables(AddCandidate, "Anthropic.ClaudeCode_*", "claude.exe");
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

                AddPathExecutables(AddCandidate, "codex.exe", "codex.cmd");

                if (results.Count == 0)
                {
                    AddCandidate("codex");
                }
                break;

            default:
                AddCandidate("agy");
                AddPathExecutables(AddCandidate, "agy.exe");
                AddWingetExecutables(AddCandidate, "Google.AntigravityCLI_*", "agy.exe");
                break;
        }

        return results;
    }

    private static void AddPathExecutables(Action<string?> addCandidate, params string[] fileNames)
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return;
        }

        foreach (string rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = rawDir.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            foreach (string fileName in fileNames)
            {
                try
                {
                    string candidate = Path.Combine(dir, fileName);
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

    private static bool IsBatchScript(string path)
    {
        return path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryResolveCodexNodeCommand(
        string cmdPath,
        out string? nodeExe,
        out string? codexScript)
    {
        nodeExe = null;
        codexScript = null;

        try
        {
            string? dir = Path.GetDirectoryName(cmdPath);
            if (string.IsNullOrWhiteSpace(dir))
            {
                return false;
            }

            string candidateScript = Path.Combine(dir, "node_modules", "@openai", "codex", "bin", "codex.js");
            if (!File.Exists(candidateScript))
            {
                return false;
            }

            string localNode = Path.Combine(dir, "node.exe");
            if (File.Exists(localNode))
            {
                nodeExe = localNode;
                codexScript = candidateScript;
                return true;
            }

            string? pathNode = FindFirstOnPath("node.exe");
            if (!string.IsNullOrWhiteSpace(pathNode))
            {
                nodeExe = pathNode;
                codexScript = candidateScript;
                return true;
            }
        }
        catch
        {
            // Fall back to cmd.exe wrapper.
        }

        return false;
    }

    private static string? FindFirstOnPath(string fileName)
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (string rawDir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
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

    private static int SafeGetPid(Process process)
    {
        try
        {
            return process.Id;
        }
        catch
        {
            return 0;
        }
    }

    private static void TryKillProcessTree(Process process, int processId)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Fallback to killing by PID in case Process wrapper was already disposed
        }

        if (processId > 0)
        {
            try
            {
                using var liveProc = Process.GetProcessById(processId);
                if (!liveProc.HasExited)
                {
                    liveProc.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Process already exited
            }
        }
    }
}
