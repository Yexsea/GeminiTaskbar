using System.Collections.Generic;
using GeminiTaskbar.Models;
using GeminiTaskbar.Services;
using Xunit;

namespace GeminiTaskbar.Tests;

public sealed class AgyClientServiceTests
{
    [Fact]
    public void AppendGeminiArguments_WithoutConversationId_IncludesExpectedFlagsAndPrompt()
    {
        var args = new List<string>();

        AgyClientService.AppendGeminiArguments(args, "Merhaba dünya", "gemini-4-hydrogen-low", conversationId: null);

        Assert.Contains("--no-server", args);
        Assert.Equal("--effort", args[args.IndexOf("--effort")]);
        Assert.Equal("low", args[args.IndexOf("--effort") + 1]);
        Assert.Contains("--print-timeout", args);
        Assert.Equal("--output-format", args[args.IndexOf("--output-format")]);
        Assert.Equal("stream-json", args[args.IndexOf("--output-format") + 1]);
        Assert.Contains("--disable-slash-commands", args);
        Assert.Equal("gemini-4-hydrogen-low", args[args.IndexOf("--model") + 1]);
        Assert.DoesNotContain("--conversation", args);
        Assert.Equal("-p", args[^2]);
        Assert.Equal("Merhaba dünya", args[^1]);
    }

    [Fact]
    public void AppendGeminiArguments_WithConversationId_IncludesConversationFlag()
    {
        var args = new List<string>();

        AgyClientService.AppendGeminiArguments(args, "Devam et", "gemini-4-hydrogen-low", "conv-123");

        int convIndex = args.IndexOf("--conversation");
        Assert.True(convIndex >= 0);
        Assert.Equal("conv-123", args[convIndex + 1]);
        Assert.Equal("-p", args[^2]);
        Assert.Equal("Devam et", args[^1]);
    }

    [Fact]
    public void AppendCodexArguments_PromptStartingWithHyphen_InsertsEndOfOptionsSeparator()
    {
        var args = new List<string>();

        AgyClientService.AppendCodexArguments(args, "-5 + 3", "gpt-5.1-codex-mini", conversationId: null);

        int separatorIndex = args.IndexOf("--");
        Assert.True(separatorIndex >= 0);
        Assert.Equal("-5 + 3", args[separatorIndex + 1]);
        Assert.Equal(args.Count - 2, separatorIndex);
    }

    [Fact]
    public void ProcessNdjsonLine_GeminiInit_CapturesConversationId()
    {
        string? capturedId = null;
        bool receivedResult = false;
        string? finalResponse = null;
        string? errorMessage = null;

        bool parsed = AgyClientService.ProcessNdjsonLine(
            AiProvider.Gemini,
            """{"event":"init","conversation_id":"gem-init-1"}""",
            id => capturedId = id,
            _ => { },
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false);

        Assert.True(parsed);
        Assert.Equal("gem-init-1", capturedId);
        Assert.False(receivedResult);
        Assert.Null(errorMessage);
    }

    [Fact]
    public void ProcessNdjsonLine_GeminiStepUpdateAgentResponse_EmitsDelta()
    {
        var deltas = new List<string>();
        bool receivedResult = false;
        string? finalResponse = null;
        string? errorMessage = null;

        bool parsed = AgyClientService.ProcessNdjsonLine(
            AiProvider.Gemini,
            """{"event":"step_update","step_update":{"step_type":"agent_response","text_delta":"Selam!"}}""",
            _ => { },
            delta => deltas.Add(delta),
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false);

        Assert.True(parsed);
        Assert.Equal(["Selam!"], deltas);
        Assert.Null(errorMessage);
    }

    [Fact]
    public void ProcessNdjsonLine_GeminiStepUpdateActiveTool_EmitsLocalizedStatus()
    {
        var statuses = new List<string>();
        bool receivedResult = false;
        string? finalResponse = null;
        string? errorMessage = null;

        bool parsed = AgyClientService.ProcessNdjsonLine(
            AiProvider.Gemini,
            """{"event":"step_update","step_update":{"step_type":"tool","state":"ACTIVE","tool_name":"search_web"}}""",
            _ => { },
            _ => { },
            status => statuses.Add(status),
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false);

        Assert.True(parsed);
        Assert.Equal(["Web'de aranıyor..."], statuses);
    }

    [Fact]
    public void ProcessNdjsonLine_GeminiResultSuccess_SetsFinalResponseAndEmitsWhenNoDeltaStreamed()
    {
        var deltas = new List<string>();
        string? capturedId = null;
        bool receivedResult = false;
        string? finalResponse = null;
        string? errorMessage = null;

        bool parsed = AgyClientService.ProcessNdjsonLine(
            AiProvider.Gemini,
            """{"event":"result","result":{"conversation_id":"gem-9","status":"SUCCESS","response":"Tam yanıt"}}""",
            id => capturedId = id,
            delta => deltas.Add(delta),
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false);

        Assert.True(parsed);
        Assert.True(receivedResult);
        Assert.Equal("gem-9", capturedId);
        Assert.Equal("Tam yanıt", finalResponse);
        Assert.Equal(["Tam yanıt"], deltas);
        Assert.Null(errorMessage);
    }

    [Fact]
    public void ProcessNdjsonLine_GeminiResultError_SetsErrorMessage()
    {
        bool receivedResult = false;
        string? finalResponse = null;
        string? errorMessage = null;

        bool parsed = AgyClientService.ProcessNdjsonLine(
            AiProvider.Gemini,
            """{"event":"result","result":{"status":"ERROR","error":"Kota aşıldı"}}""",
            _ => { },
            _ => { },
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false);

        Assert.True(parsed);
        Assert.True(receivedResult);
        Assert.Equal("Kota aşıldı", errorMessage);
    }

    [Fact]
    public void ProcessNdjsonLine_GeminiTopLevelErrorEvent_SetsErrorMessage()
    {
        bool receivedResult = false;
        string? finalResponse = null;
        string? errorMessage = null;

        bool parsed = AgyClientService.ProcessNdjsonLine(
            AiProvider.Gemini,
            """{"event":"error","message":"Bağlantı kesildi"}""",
            _ => { },
            _ => { },
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false);

        Assert.True(parsed);
        Assert.True(receivedResult);
        Assert.Equal("Bağlantı kesildi", errorMessage);
    }

    [Fact]
    public void ProcessNdjsonLine_ClaudeStreamEventTextDelta_EmitsDeltaAndSessionId()
    {
        string? capturedId = null;
        var deltas = new List<string>();
        bool receivedResult = false;
        string? finalResponse = null;
        string? errorMessage = null;

        bool parsed = AgyClientService.ProcessNdjsonLine(
            AiProvider.Claude,
            """{"type":"stream_event","session_id":"cl-42","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"Merhaba"}}}""",
            id => capturedId = id,
            delta => deltas.Add(delta),
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false);

        Assert.True(parsed);
        Assert.Equal("cl-42", capturedId);
        Assert.Equal(["Merhaba"], deltas);
    }

    [Fact]
    public void ProcessNdjsonLine_ClaudeResultNormalAndError_HandlesBothCases()
    {
        var deltas = new List<string>();
        bool receivedResult = false;
        string? finalResponse = null;
        string? errorMessage = null;

        bool parsedNormal = AgyClientService.ProcessNdjsonLine(
            AiProvider.Claude,
            """{"type":"result","session_id":"cl-1","result":"Sonuç metni","is_error":false}""",
            _ => { },
            delta => deltas.Add(delta),
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false);

        Assert.True(parsedNormal);
        Assert.True(receivedResult);
        Assert.Equal("Sonuç metni", finalResponse);
        Assert.Equal(["Sonuç metni"], deltas);
        Assert.Null(errorMessage);

        receivedResult = false;
        finalResponse = null;
        errorMessage = null;

        bool parsedError = AgyClientService.ProcessNdjsonLine(
            AiProvider.Claude,
            """{"type":"result","result":"Yetkisiz erişim","is_error":true}""",
            _ => { },
            _ => { },
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false);

        Assert.True(parsedError);
        Assert.True(receivedResult);
        Assert.Equal("Yetkisiz erişim", errorMessage);
    }

    [Fact]
    public void ProcessNdjsonLine_CodexEvents_HandleThreadStartedDeltaCompletedAndFailed()
    {
        string? capturedId = null;
        var deltas = new List<string>();
        bool receivedResult = false;
        string? finalResponse = null;
        string? errorMessage = null;

        Assert.True(AgyClientService.ProcessNdjsonLine(
            AiProvider.ChatGpt,
            """{"type":"thread.started","thread_id":"thr-7"}""",
            id => capturedId = id,
            delta => deltas.Add(delta),
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false));
        Assert.Equal("thr-7", capturedId);

        Assert.True(AgyClientService.ProcessNdjsonLine(
            AiProvider.ChatGpt,
            """{"type":"item.agent_message.delta","delta":"Kod hazır"}""",
            _ => { },
            delta => deltas.Add(delta),
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false));
        Assert.Equal(["Kod hazır"], deltas);

        Assert.True(AgyClientService.ProcessNdjsonLine(
            AiProvider.ChatGpt,
            """{"type":"turn.completed"}""",
            _ => { },
            _ => { },
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => true));
        Assert.True(receivedResult);
        Assert.Null(errorMessage);

        receivedResult = false;
        Assert.True(AgyClientService.ProcessNdjsonLine(
            AiProvider.ChatGpt,
            """{"type":"turn.failed","error":{"message":"Model bulunamadı"}}""",
            _ => { },
            _ => { },
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false));
        Assert.True(receivedResult);
        Assert.Equal("Model bulunamadı", errorMessage);
    }

    [Fact]
    public void ProcessNdjsonLine_NonJsonLine_ReturnsFalse()
    {
        bool receivedResult = false;
        string? finalResponse = null;
        string? errorMessage = null;

        bool parsed = AgyClientService.ProcessNdjsonLine(
            AiProvider.Gemini,
            "Bu geçerli bir JSON satırı değil",
            _ => { },
            _ => { },
            _ => { },
            ref receivedResult,
            ref finalResponse,
            ref errorMessage,
            () => false);

        Assert.False(parsed);
        Assert.False(receivedResult);
        Assert.Null(finalResponse);
        Assert.Null(errorMessage);
    }
}
