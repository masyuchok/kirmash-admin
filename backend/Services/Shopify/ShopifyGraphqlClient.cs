using System.Text;
using System.Text.Json;

namespace backend.Services.Shopify;

public class ShopifyGraphqlClient
{
    private static readonly JsonSerializerOptions GraphqlJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ShopifyGraphqlClient> _logger;

    public ShopifyGraphqlClient( IHttpClientFactory httpClientFactory, ILogger<ShopifyGraphqlClient> logger )
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<JsonDocument> ExecuteAsync(
        string shop,
        string accessToken,
        string query,
        object? variables = null,
        CancellationToken cancellationToken = default )
    {
        (bool success, JsonDocument? document, string? error) = await TryExecuteAsync(
            shop,
            accessToken,
            query,
            variables,
            cancellationToken
        );
        if (!success || document is null)
        {
            throw new InvalidOperationException( error ?? "Shopify GraphQL request failed." );
        }

        return document;
    }

    public async Task<(bool Success, JsonDocument? Document, string? Error)> TryExecuteAsync(
        string shop,
        string accessToken,
        string query,
        object? variables = null,
        CancellationToken cancellationToken = default )
    {
        HttpClient client = _httpClientFactory.CreateClient( "Shopify" );
        string payload = JsonSerializer.Serialize(
            new { query, variables },
            GraphqlJsonOptions );

        const int maxAttempts = 6;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using StringContent content = new( payload, Encoding.UTF8, "application/json" );
            using HttpResponseMessage response = await ShopifyAuthorizedHttp.SendAsync(
                client,
                accessToken,
                HttpMethod.Post,
                ShopifyApi.GraphQlUrl( shop ),
                content
            );

            string body = await response.Content.ReadAsStringAsync( cancellationToken );
            if (!response.IsSuccessStatusCode)
            {
                string httpError = $"Shopify GraphQL HTTP {(int)response.StatusCode}: {(body.Length > 500 ? body[..500] : body)}";
                _logger.LogWarning( "{Error}", httpError );
                return (false, null, httpError);
            }

            JsonDocument document = JsonDocument.Parse( body );
            if (document.RootElement.TryGetProperty( "errors", out JsonElement errorsEl ) &&
                errorsEl.ValueKind == JsonValueKind.Array &&
                errorsEl.GetArrayLength() > 0)
            {
                string error = $"Shopify GraphQL errors: {errorsEl}";
                if (IsThrottled( document ) && attempt < maxAttempts)
                {
                    int delayMs = GetThrottleDelayMs( document, attempt );
                    _logger.LogInformation(
                        "Shopify GraphQL throttled, retry {Attempt} in {DelayMs}ms",
                        attempt,
                        delayMs );
                    document.Dispose();
                    await Task.Delay( delayMs, cancellationToken );
                    continue;
                }

                _logger.LogWarning( "{Error}", error );
                document.Dispose();
                return (false, null, error);
            }

            return (true, document, null);
        }

        return (false, null, "Shopify GraphQL request failed.");
    }

    private static bool IsThrottled( JsonDocument document )
    {
        if (!document.RootElement.TryGetProperty( "errors", out JsonElement errors ) ||
            errors.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (JsonElement error in errors.EnumerateArray())
        {
            if (error.TryGetProperty( "extensions", out JsonElement extensions ) &&
                extensions.TryGetProperty( "code", out JsonElement code ) &&
                code.ValueKind == JsonValueKind.String &&
                string.Equals( code.GetString(), "THROTTLED", StringComparison.OrdinalIgnoreCase ))
            {
                return true;
            }

            if (error.TryGetProperty( "message", out JsonElement message ) &&
                message.ValueKind == JsonValueKind.String &&
                string.Equals( message.GetString(), "Throttled", StringComparison.OrdinalIgnoreCase ))
            {
                return true;
            }
        }

        return false;
    }

    private static int GetThrottleDelayMs( JsonDocument document, int attempt )
    {
        if (document.RootElement.TryGetProperty( "extensions", out JsonElement extensions ) &&
            extensions.TryGetProperty( "cost", out JsonElement cost ) &&
            cost.TryGetProperty( "throttleStatus", out JsonElement status ))
        {
            int requested = ReadInt( cost, "requestedQueryCost" ) ?? 50;
            int available = ReadInt( status, "currentlyAvailable" ) ?? 0;
            double restoreRate = ReadDouble( status, "restoreRate" ) ?? 50;
            int deficit = Math.Max( 0, requested - available );
            int seconds = restoreRate > 0
                ? (int)Math.Ceiling( deficit / restoreRate )
                : 2;
            return Math.Clamp( (seconds + 1) * 1000, 800, 20_000 );
        }

        return Math.Min( 2000 * attempt, 10_000 );
    }

    private static int? ReadInt( JsonElement element, string property )
    {
        if (!element.TryGetProperty( property, out JsonElement value ) ||
            value.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        if (value.TryGetInt32( out int number ))
        {
            return number;
        }

        if (value.TryGetDouble( out double precise ))
        {
            return (int)Math.Ceiling( precise );
        }

        return null;
    }

    private static double? ReadDouble( JsonElement element, string property )
    {
        if (!element.TryGetProperty( property, out JsonElement value ) ||
            value.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        return value.TryGetDouble( out double number ) ? number : null;
    }
}
