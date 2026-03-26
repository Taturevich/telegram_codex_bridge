using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TelegramCodexBridge.Models;
using TelegramCodexBridge.Options;

namespace TelegramCodexBridge.Services;

public sealed class TelegramBotApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string TelegramApiBaseUrl = "https://api.telegram.org/";

    private readonly HttpClient _httpClient;
    private readonly BridgeOptions _options;

    public TelegramBotApiClient(HttpClient httpClient, IOptions<BridgeOptions> options)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _httpClient.BaseAddress = new Uri(TelegramApiBaseUrl);
    }

    public async Task<IReadOnlyList<TelegramUpdate>> GetUpdatesAsync(
        int offset,
        CancellationToken cancellationToken,
        int? limit = null,
        int? timeoutSeconds = null)
    {
        var timeout = timeoutSeconds ?? _options.Telegram.PollingTimeoutSeconds;
        var query = $"getUpdates?offset={offset}&timeout={timeout}";
        if (limit is not null)
        {
            query += $"&limit={limit.Value}";
        }

        var response = await _httpClient.GetAsync(
            BuildMethodUrl(query),
            cancellationToken);
        await EnsureTelegramSuccessAsync(response, cancellationToken);

        var envelope = await response.Content.ReadFromJsonAsync<TelegramUpdateEnvelope>(JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("Telegram getUpdates returned an empty body.");

        return envelope.Result;
    }

    public async Task<int> DrainPendingUpdatesAsync(CancellationToken cancellationToken)
    {
        var offset = 0;

        while (true)
        {
            var updates = await GetUpdatesAsync(offset, cancellationToken, limit: 100, timeoutSeconds: 0);
            if (updates.Count == 0)
            {
                return offset;
            }

            offset = updates.Max(x => x.UpdateId) + 1;

            if (updates.Count < 100)
            {
                return offset;
            }
        }
    }

    public async Task<long> SendMessageAsync(long chatId, string text, CancellationToken cancellationToken)
    {
        var payload = new
        {
            chat_id = chatId,
            text
        };

        var response = await _httpClient.PostAsJsonAsync(BuildMethodUrl("sendMessage"), payload, JsonOptions, cancellationToken);
        await EnsureTelegramSuccessAsync(response, cancellationToken);

        var envelope = await response.Content.ReadFromJsonAsync<TelegramApiResponse<TelegramMessage>>(JsonOptions, cancellationToken)
            ?? throw new InvalidOperationException("Telegram sendMessage returned an empty body.");

        return envelope.Result?.MessageId
            ?? throw new InvalidOperationException("Telegram sendMessage did not return a message id.");
    }

    public async Task EditMessageAsync(long chatId, long messageId, string text, CancellationToken cancellationToken)
    {
        var payload = new
        {
            chat_id = chatId,
            message_id = messageId,
            text
        };

        var response = await _httpClient.PostAsJsonAsync(BuildMethodUrl("editMessageText"), payload, JsonOptions, cancellationToken);
        await EnsureTelegramSuccessAsync(response, cancellationToken);
    }

    private string BuildMethodUrl(string methodWithQuery)
    {
        var token = _options.Telegram.BotToken?.Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidOperationException("Bridge:Telegram:BotToken is not configured.");
        }

        return $"/bot{token}/{methodWithQuery}";
    }

    private static async Task EnsureTelegramSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        throw new HttpRequestException(
            $"Telegram API returned {(int)response.StatusCode} ({response.ReasonPhrase}). Body: {body}");
    }
}
