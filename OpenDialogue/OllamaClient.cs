using System.Net.Http.Json;
using System.Text.Json;

namespace OpenDialogue;

internal sealed record OllamaMessage(string Role, string Content);

internal sealed class OllamaClient : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };

    public async Task<IReadOnlyList<string>> ListModelsAsync(string baseUrl, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(Join(baseUrl, "/api/tags"), cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (!document.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();

        return models.EnumerateArray()
            .Select(item => item.TryGetProperty("name", out var name) ? name.GetString() : null)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Cast<string>()
            .ToArray();
    }

    public async Task<string> GenerateAsync(
        string baseUrl,
        string model,
        IReadOnlyList<OllamaMessage> messages,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            model,
            messages = messages.Select(message => new { role = message.Role, content = message.Content }).ToArray(),
            stream = false,
            options = new { temperature = 0.8 }
        };

        using var response = await _http.PostAsJsonAsync(Join(baseUrl, "/api/chat"), payload, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Ollama returned HTTP {(int)response.StatusCode}: {body}");

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("message", out var message) ||
            !message.TryGetProperty("content", out var content))
            throw new InvalidOperationException("Ollama returned a response without message.content.");

        var result = content.GetString()?.Trim();
        if (string.IsNullOrWhiteSpace(result))
            throw new InvalidOperationException("Ollama returned an empty message.");

        return result;
    }

    private static string Join(string baseUrl, string path)
        => baseUrl.TrimEnd('/') + path;

    public void Dispose() => _http.Dispose();
}
