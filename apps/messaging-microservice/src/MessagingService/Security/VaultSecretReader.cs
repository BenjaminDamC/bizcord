using System.Net;
using System.Text.Json;

namespace MessagingService.Security;

/// <summary>
/// Minimal HashiCorp Vault KV v2 reader over the HTTP API. Returns a single
/// string secret from a KV v2 path without logging or returning its value.
/// </summary>
public static class VaultSecretReader
{
    public static async Task<string> ReadSecretAsync(
        string address, string token, string path, string key, CancellationToken ct = default)
    {
        using var client = new HttpClient
        {
            BaseAddress = new Uri(address.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(5)
        };
        client.DefaultRequestHeaders.Add("X-Vault-Token", token);

        using var response = await client.GetAsync($"v1/{path.TrimStart('/')}", ct);
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new InvalidOperationException("Vault denied access: check token, TTL and policy.");
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var value = document.RootElement
            .GetProperty("data").GetProperty("data")
            .GetProperty(key).GetString();

        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"Vault secret '{key}' is missing or empty.");

        return value;
    }
}
