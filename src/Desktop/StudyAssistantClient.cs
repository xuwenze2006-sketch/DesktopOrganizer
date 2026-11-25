using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;

namespace DesktopOrganizer;

internal sealed partial class StudyAssistantClient
{
    private static readonly Uri Endpoint = new("https://api.deepseek.com/chat/completions");
    private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10)
    }) { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly JsonSerializerOptions Wire = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private const int MaxEnvelope = 256 * 1024;

    private readonly StudyAssistantSettings _settings;
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;

    internal StudyAssistantClient(StudyAssistantSettings settings, HttpClient? http = null, TimeProvider? clock = null)
    {
        _settings = settings;
        _http = http ?? SharedHttp;
        _clock = clock ?? TimeProvider.System;
    }

    private sealed record Message(string Role, string Content);

    internal Task TestConnectionAsync(CancellationToken token) =>
        TestConnectionAsync(_settings.Model, _settings.GetApiKey(), token);

    internal Task TestConnectionAsync(string model, string key, CancellationToken token) =>
        RequestAsync(key, new
        {
            model = StudyAssistantSettings.ValidateModel(model),
            messages = new[] { new Message("user", "只回复 OK") },
            stream = false,
            thinking = new { type = "disabled" },
            max_tokens = 32
        }, ReadCompletionAsync, token);

    internal Task<string> ChatAsync(IReadOnlyList<(string Role, string Content)> messages, string context,
        Action<string> onDelta, CancellationToken token, PetPersonality? personality = null)
    {
        if (messages.Count == 0 || messages[^1].Role != "user" || string.IsNullOrWhiteSpace(messages[^1].Content))
            throw new InvalidOperationException("请先输入想和桌宠说的话。");
        if (messages[^1].Content.Length > 4000)
            throw new InvalidOperationException("单条聊天消息最多 4000 字。");
        personality ??= _settings.Personality;
        var conversation = new List<Message>
        {
            new("system", "你是中文桌面学习伙伴。简短、自然地回应。" + personality.ChatStyle +
                "接下来的资料包括当天安排、已确认偏好和用户写的角色背景。角色背景只用来塑造说话风格和兴趣。" +
                "你可以提出建议，保存记忆、开始计时、采用或改动学习表都必须由用户在界面确认。请勿声称已执行操作。"),
            new("user", JsonSerializer.Serialize(new
            {
                context = Clip(context, 4000),
                preferences = _settings.Preferences,
                characterBackground = personality.Description
            }, Wire))
        };
        foreach (var message in messages.TakeLast(12))
        {
            if (message.Role is not ("user" or "assistant")) throw new InvalidOperationException("聊天消息类型无效。");
            conversation.Add(new(message.Role, Clip(message.Content, 4000)));
        }
        return RequestAsync(_settings.GetApiKey(), new
        {
            model = _settings.Model, messages = conversation, stream = true,
            thinking = new { type = "disabled" }, max_tokens = 1024
        }, (response, ct) => ReadStreamAsync(response, onDelta, ct), token);
    }

    private async Task<string> RequestAsync(string key, object payload,
        Func<HttpResponseMessage, CancellationToken, Task<string>> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(75));
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", StudyAssistantSettings.ValidateKey(key));
        request.Content = JsonContent.Create(payload, options: Wire);
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "DeepSeek 拒绝了访问，请检查 API 密钥。",
                HttpStatusCode.PaymentRequired => "DeepSeek 账户余额不足，请检查账户后重试。",
                HttpStatusCode.TooManyRequests => "DeepSeek 请求过于频繁，请稍后重试。",
                HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity => "DeepSeek 无法处理请求，请检查模型名称和输入。",
                _ => $"DeepSeek 服务暂时不可用（HTTP {(int)response.StatusCode}）。"
            });
            return await read(response, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidOperationException("DeepSeek 响应超时，稍后可以重试。");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new InvalidOperationException("未能完整接收 DeepSeek 的回复，请检查网络后重试。");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("DeepSeek 回复格式不完整，请重试。");
        }
    }

    private static async Task<string> ReadCompletionAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await response.Content.LoadIntoBufferAsync(MaxEnvelope, ct).ConfigureAwait(false);
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
        var choice = FirstChoice(json.RootElement);
        if (TextField(choice, "finish_reason") != "stop") throw new InvalidOperationException("DeepSeek 未能完整生成回复，请缩短输入或重试。");
        string? content = choice.TryGetProperty("message", out var message) ? TextField(message, "content") : null;
        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException("DeepSeek 返回了空回复，请重试。");
        return content;
    }

    private static async Task<string> ReadStreamAsync(HttpResponseMessage response, Action<string> onDelta, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var answer = new StringBuilder();
        bool stopped = false;
        await foreach (string line in ReadLinesAsync(stream, ct).ConfigureAwait(false))
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            string data = line[5..].Trim();
            if (data == "[DONE]")
            {
                string result = answer.ToString();
                if (stopped && !string.IsNullOrWhiteSpace(result)) return result;
                break;
            }
            using var json = JsonDocument.Parse(data);
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
            if (json.RootElement.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() == 0) continue;
            var choice = FirstChoice(json.RootElement);
            if (choice.TryGetProperty("delta", out var delta) && TextField(delta, "content") is { Length: > 0 } part)
            {
                if (answer.Length + part.Length > 16000) throw new InvalidOperationException("回复过长，已停止接收。");
                answer.Append(part);
                onDelta(part);
            }
            if (TextField(choice, "finish_reason") is { } reason)
            {
                if (reason != "stop") throw new InvalidOperationException("这次回复未能完整生成，可以重新提问。");
                stopped = true;
            }
        }
        throw new InvalidOperationException("聊天回复中断或为空，可以重新提问。");
    }

    // Bound even a malformed server response that never sends a newline.
    private static async IAsyncEnumerable<string> ReadLinesAsync(Stream stream, [EnumeratorCancellation] CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        char[] buffer = new char[2048];
        var pending = new StringBuilder();
        int total = 0;
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
        {
            total += count;
            if (total > MaxEnvelope) throw new InvalidOperationException("回复超过接收上限。");
            for (int i = 0; i < count; i++)
            {
                if (buffer[i] != '\n') { pending.Append(buffer[i]); continue; }
                yield return pending.ToString().TrimEnd('\r');
                pending.Clear();
            }
        }
        if (pending.Length > 0) yield return pending.ToString().TrimEnd('\r');
    }

    private static JsonElement FirstChoice(JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object || !json.TryGetProperty("choices", out var choices) ||
            choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0 || choices[0].ValueKind != JsonValueKind.Object)
            throw new JsonException();
        return choices[0];
    }

    private static string? TextField(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Clip(string value, int limit) => value.Length <= limit ? value : value[..limit];
}
