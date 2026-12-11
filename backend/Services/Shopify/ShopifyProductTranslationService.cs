using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace backend.Services.Shopify;

/// <summary>
/// Registers Shopify product translations (title / body_html / SEO) for storefront locales.
/// Best-effort: failures are logged and do not fail product creation.
/// </summary>
public sealed class ShopifyProductTranslationService
{
    public static readonly string[] DefaultTargetLocales = [ "en", "ru", "pl", "uk" ];

    private static readonly HashSet<string> TranslatableKeys = new( StringComparer.OrdinalIgnoreCase )
    {
        "title",
        "body_html",
        "meta_title",
        "meta_description",
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly ShopifyGraphqlClient _graphql;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _config;
    private readonly ILogger<ShopifyProductTranslationService> _logger;

    public ShopifyProductTranslationService(
        ShopifyGraphqlClient graphql,
        IHttpClientFactory httpClientFactory,
        IConfiguration config,
        ILogger<ShopifyProductTranslationService> logger )
    {
        _graphql = graphql;
        _httpClientFactory = httpClientFactory;
        _config = config;
        _logger = logger;
    }

    public async Task TryRegisterBookTranslationsAsync(
        string shop,
        string accessToken,
        string productId,
        string title,
        string? bodyHtml,
        string? metaTitle,
        string? metaDescription,
        string? sourceLanguageHint,
        CancellationToken cancellationToken = default )
    {
        string normalizedId = ShopifyIds.NormalizeProductId( productId );
        if (string.IsNullOrWhiteSpace( normalizedId )
            || string.IsNullOrWhiteSpace( title ))
        {
            return;
        }

        try
        {
            await RegisterBookTranslationsAsync(
                shop,
                accessToken,
                normalizedId,
                title,
                bodyHtml,
                metaTitle,
                metaDescription,
                sourceLanguageHint,
                cancellationToken );
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Auto-translate product {ProductId} failed (non-fatal)",
                normalizedId );
        }
    }

    private async Task RegisterBookTranslationsAsync(
        string shop,
        string accessToken,
        string productId,
        string title,
        string? bodyHtml,
        string? metaTitle,
        string? metaDescription,
        string? sourceLanguageHint,
        CancellationToken cancellationToken )
    {
        string productGid = $"gid://shopify/Product/{productId}";
        string workingToken = accessToken;
        Dictionary<string, string> digests = await FetchTranslatableDigestsAsync(
            shop,
            workingToken,
            productGid,
            cancellationToken );

        // Session OAuth token may lag behind Shopify:Scopes; offline Admin token often has the new scopes first.
        if (digests.Count == 0)
        {
            string configToken = (_config["Shopify:AccessToken"] ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace( configToken )
                && !string.Equals( configToken, workingToken, StringComparison.Ordinal ))
            {
                _logger.LogWarning(
                    "translatableResource empty with session token for product {ProductId}; retrying with Shopify:AccessToken",
                    productId );
                workingToken = configToken;
                digests = await FetchTranslatableDigestsAsync(
                    shop,
                    workingToken,
                    productGid,
                    cancellationToken );
            }
        }

        if (digests.Count == 0)
        {
            _logger.LogWarning(
                "No translatable digests for product {ProductId}; skip translations. "
                + "Enable Admin API scopes read_translations/write_translations "
                + "(and read_locales/write_locales) on the Shopify app, then reinstall / re-login.",
                productId );
            return;
        }

        await EnsureTargetLocalesEnabledAsync( shop, workingToken, cancellationToken );

        string sourceLocale = ResolveSourceLocale( sourceLanguageHint );
        Dictionary<string, LocaleTranslation> byLocale = await TranslateBookFieldsAsync(
            title,
            bodyHtml,
            metaTitle,
            metaDescription,
            sourceLocale,
            cancellationToken );
        if (byLocale.Count == 0)
        {
            _logger.LogWarning(
                "LLM returned no translations for product {ProductId}",
                productId );
            return;
        }

        List<Dictionary<string, object?>> translationInputs = new();
        foreach ((string locale, LocaleTranslation t) in byLocale)
        {
            if (string.Equals( locale, sourceLocale, StringComparison.OrdinalIgnoreCase ))
            {
                continue;
            }

            AddIfPresent( translationInputs, digests, "title", locale, t.Title );
            AddIfPresent( translationInputs, digests, "body_html", locale, t.BodyHtml );
            AddIfPresent( translationInputs, digests, "meta_title", locale, t.MetaTitle );
            AddIfPresent( translationInputs, digests, "meta_description", locale, t.MetaDescription );
        }

        if (translationInputs.Count == 0)
        {
            _logger.LogInformation(
                "Nothing to register for product {ProductId} (missing digests or empty LLM fields)",
                productId );
            return;
        }

        (bool ok, JsonDocument? doc, string? error) = await _graphql.TryExecuteAsync(
            shop,
            workingToken,
            TranslationsRegisterMutation,
            new
            {
                resourceId = productGid,
                translations = translationInputs,
            },
            cancellationToken );

        if (!ok || doc is null)
        {
            _logger.LogWarning(
                "translationsRegister failed for product {ProductId}: {Error}",
                productId,
                error );
            return;
        }

        using (doc)
        {
            if (doc.RootElement.TryGetProperty( "data", out JsonElement data )
                && data.TryGetProperty( "translationsRegister", out JsonElement reg )
                && reg.TryGetProperty( "userErrors", out JsonElement userErrors )
                && userErrors.ValueKind == JsonValueKind.Array
                && userErrors.GetArrayLength() > 0)
            {
                _logger.LogWarning(
                    "translationsRegister userErrors for product {ProductId}: {Errors}",
                    productId,
                    userErrors.ToString() );
                return;
            }
        }

        _logger.LogInformation(
            "Registered {Count} translation fields for product {ProductId} ({Locales})",
            translationInputs.Count,
            productId,
            string.Join( ",", byLocale.Keys ) );
    }

    private async Task<Dictionary<string, string>> FetchTranslatableDigestsAsync(
        string shop,
        string accessToken,
        string productGid,
        CancellationToken cancellationToken )
    {
        Dictionary<string, string> digests = new( StringComparer.OrdinalIgnoreCase );
        (bool ok, JsonDocument? doc, string? error) = await _graphql.TryExecuteAsync(
            shop,
            accessToken,
            TranslatableResourceQuery,
            new { resourceId = productGid },
            cancellationToken );

        if (!ok || doc is null)
        {
            _logger.LogWarning(
                "translatableResource failed for {ProductGid}: {Error}",
                productGid,
                error );
            return digests;
        }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty( "data", out JsonElement data )
                || !data.TryGetProperty( "translatableResource", out JsonElement resource )
                || resource.ValueKind != JsonValueKind.Object)
            {
                return digests;
            }

            if (resource.TryGetProperty( "translatableContent", out JsonElement content )
                && content.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in content.EnumerateArray())
                {
                    string key = item.TryGetProperty( "key", out JsonElement keyEl )
                        ? (keyEl.GetString() ?? string.Empty).Trim()
                        : string.Empty;
                    string digest = item.TryGetProperty( "digest", out JsonElement digestEl )
                        ? (digestEl.GetString() ?? string.Empty).Trim()
                        : string.Empty;
                    if (TranslatableKeys.Contains( key ) && !string.IsNullOrWhiteSpace( digest ))
                    {
                        digests[key] = digest;
                    }
                }
            }
        }

        return digests;
    }

    private async Task EnsureTargetLocalesEnabledAsync(
        string shop,
        string accessToken,
        CancellationToken cancellationToken )
    {
        (bool ok, JsonDocument? doc, string? error) = await _graphql.TryExecuteAsync(
            shop,
            accessToken,
            ShopLocalesQuery,
            cancellationToken: cancellationToken );
        if (!ok || doc is null)
        {
            _logger.LogDebug(
                "shopLocales query failed (optional): {Error}",
                error );
            return;
        }

        HashSet<string> enabled = new( StringComparer.OrdinalIgnoreCase );
        using (doc)
        {
            if (doc.RootElement.TryGetProperty( "data", out JsonElement data )
                && data.TryGetProperty( "shopLocales", out JsonElement locales )
                && locales.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement locale in locales.EnumerateArray())
                {
                    string code = locale.TryGetProperty( "locale", out JsonElement codeEl )
                        ? (codeEl.GetString() ?? string.Empty).Trim()
                        : string.Empty;
                    bool published = !locale.TryGetProperty( "published", out JsonElement pubEl )
                        || pubEl.ValueKind != JsonValueKind.False;
                    if (!string.IsNullOrWhiteSpace( code ) && published)
                    {
                        enabled.Add( code );
                    }
                }
            }
        }

        foreach (string locale in DefaultTargetLocales)
        {
            if (enabled.Contains( locale ))
            {
                continue;
            }

            (bool enableOk, JsonDocument? enableDoc, string? enableError) =
                await _graphql.TryExecuteAsync(
                    shop,
                    accessToken,
                    ShopLocaleEnableMutation,
                    new { locale },
                    cancellationToken );
            if (!enableOk || enableDoc is null)
            {
                _logger.LogWarning(
                    "shopLocaleEnable({Locale}) failed: {Error}. Enable the locale in Shopify Admin → Settings → Languages.",
                    locale,
                    enableError );
                enableDoc?.Dispose();
                continue;
            }

            using (enableDoc)
            {
                if (enableDoc.RootElement.TryGetProperty( "data", out JsonElement data )
                    && data.TryGetProperty( "shopLocaleEnable", out JsonElement en )
                    && en.TryGetProperty( "userErrors", out JsonElement errs )
                    && errs.ValueKind == JsonValueKind.Array
                    && errs.GetArrayLength() > 0)
                {
                    _logger.LogWarning(
                        "shopLocaleEnable({Locale}) userErrors: {Errors}",
                        locale,
                        errs.ToString() );
                }
                else
                {
                    _logger.LogInformation( "Enabled Shopify shop locale {Locale}", locale );
                }
            }
        }
    }

    private async Task<Dictionary<string, LocaleTranslation>> TranslateBookFieldsAsync(
        string title,
        string? bodyHtml,
        string? metaTitle,
        string? metaDescription,
        string sourceLocale,
        CancellationToken cancellationToken )
    {
        string openAiKey = (_config["OpenAI:ApiKey"] ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace( openAiKey ))
        {
            try
            {
                Dictionary<string, LocaleTranslation>? fromOpenAi =
                    await TranslateWithOpenAiAsync(
                        openAiKey,
                        title,
                        bodyHtml,
                        metaTitle,
                        metaDescription,
                        sourceLocale,
                        cancellationToken );
                if (fromOpenAi is { Count: > 0 })
                {
                    return fromOpenAi;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning( ex, "OpenAI book translation failed; trying Groq." );
            }
        }

        string groqKey = (_config["Groq:ApiKey"] ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace( groqKey ))
        {
            try
            {
                Dictionary<string, LocaleTranslation>? fromGroq =
                    await TranslateWithGroqAsync(
                        groqKey,
                        title,
                        bodyHtml,
                        metaTitle,
                        metaDescription,
                        sourceLocale,
                        cancellationToken );
                if (fromGroq is { Count: > 0 })
                {
                    return fromGroq;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning( ex, "Groq book translation failed." );
            }
        }

        return new Dictionary<string, LocaleTranslation>( StringComparer.OrdinalIgnoreCase );
    }

    private async Task<Dictionary<string, LocaleTranslation>?> TranslateWithOpenAiAsync(
        string apiKey,
        string title,
        string? bodyHtml,
        string? metaTitle,
        string? metaDescription,
        string sourceLocale,
        CancellationToken cancellationToken )
    {
        string model = (_config["OpenAI:Model"] ?? "gpt-5.6-terra").Trim();
        if (string.IsNullOrWhiteSpace( model ))
        {
            model = "gpt-5.6-terra";
        }

        object payload = new
        {
            model,
            temperature = 0.2,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new { role = "system", content = BuildSystemPrompt( sourceLocale ) },
                new { role = "user", content = BuildUserPrompt( title, bodyHtml, metaTitle, metaDescription ) },
            },
        };

        string body = await SendChatAsync(
            "OpenAI",
            "https://api.openai.com/v1/chat/completions",
            apiKey,
            payload,
            cancellationToken );
        return ParseTranslationsResponse( body );
    }

    private async Task<Dictionary<string, LocaleTranslation>?> TranslateWithGroqAsync(
        string apiKey,
        string title,
        string? bodyHtml,
        string? metaTitle,
        string? metaDescription,
        string sourceLocale,
        CancellationToken cancellationToken )
    {
        string model = (_config["Groq:Model"] ?? "openai/gpt-oss-20b").Trim();
        object payload = new
        {
            model,
            temperature = 0.2,
            response_format = new { type = "json_object" },
            messages = new object[]
            {
                new { role = "system", content = BuildSystemPrompt( sourceLocale ) },
                new { role = "user", content = BuildUserPrompt( title, bodyHtml, metaTitle, metaDescription ) },
            },
        };

        string body = await SendChatAsync(
            "Groq",
            "https://api.groq.com/openai/v1/chat/completions",
            apiKey,
            payload,
            cancellationToken );
        return ParseTranslationsResponse( body );
    }

    private async Task<string> SendChatAsync(
        string clientName,
        string url,
        string apiKey,
        object payload,
        CancellationToken cancellationToken )
    {
        HttpClient client = _httpClientFactory.CreateClient( clientName );
        using HttpRequestMessage request = new( HttpMethod.Post, url );
        request.Headers.Authorization = new AuthenticationHeaderValue( "Bearer", apiKey );
        request.Content = new StringContent(
            JsonSerializer.Serialize( payload ),
            Encoding.UTF8,
            "application/json" );

        using HttpResponseMessage response = await client.SendAsync( request, cancellationToken );
        string body = await response.Content.ReadAsStringAsync( cancellationToken );
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"{clientName} translation HTTP {(int)response.StatusCode}: "
                + Truncate( body, 240 ) );
        }

        return body;
    }

    private static string BuildSystemPrompt( string sourceLocale )
    {
        string sourceName = sourceLocale switch
        {
            "ru" => "Russian",
            "pl" => "Polish",
            "en" => "English",
            "uk" => "Ukrainian",
            _ => "Belarusian",
        };

        return
            "You translate bookstore product copy for Kirma.sh.\n"
            + $"Source language: {sourceName} (locale \"{sourceLocale}\").\n"
            + "Translate into English (en), Russian (ru), Polish (pl), and Ukrainian (uk).\n"
            + "Keep HTML tags and structure in body_html unchanged; translate only text nodes.\n"
            + "Keep book titles natural for each language; do not transliterate into Latin unless the target is English.\n"
            + "Keep proper names when commonly left untranslated; otherwise use the natural form in the target language.\n"
            + "meta_title max ~60 characters; meta_description max ~155 characters; keep \"| Kirma.sh\" suffix on meta_title when present.\n"
            + "Return ONLY JSON with keys en, ru, pl, uk. Each value is an object with optional fields:\n"
            + "title, body_html, meta_title, meta_description.\n"
            + "Example: {\"en\":{\"title\":\"...\",\"body_html\":\"...\",\"meta_title\":\"...\",\"meta_description\":\"...\"},\"ru\":{},\"pl\":{},\"uk\":{}}\n"
            + "Omit a field if the source for that field is empty.";
    }

    private static string BuildUserPrompt(
        string title,
        string? bodyHtml,
        string? metaTitle,
        string? metaDescription )
    {
        return
            $"""
            title: {title}
            body_html: {Truncate( bodyHtml, 6000 ) ?? ""}
            meta_title: {metaTitle ?? ""}
            meta_description: {metaDescription ?? ""}
            """;
    }

    private static Dictionary<string, LocaleTranslation>? ParseTranslationsResponse( string chatBody )
    {
        using JsonDocument doc = JsonDocument.Parse( chatBody );
        if (!doc.RootElement.TryGetProperty( "choices", out JsonElement choices )
            || choices.ValueKind != JsonValueKind.Array
            || choices.GetArrayLength() == 0)
        {
            return null;
        }

        JsonElement message = choices[0].GetProperty( "message" );
        string? content = message.TryGetProperty( "content", out JsonElement contentEl )
            ? contentEl.GetString()
            : null;
        if (string.IsNullOrWhiteSpace( content ))
        {
            return null;
        }

        string json = ExtractJsonObject( content );
        using JsonDocument parsed = JsonDocument.Parse( json );
        Dictionary<string, LocaleTranslation> result = new( StringComparer.OrdinalIgnoreCase );

        foreach (string locale in DefaultTargetLocales)
        {
            if (!parsed.RootElement.TryGetProperty( locale, out JsonElement block )
                || block.ValueKind != JsonValueKind.Object)
            {
                // Some models return locale names instead of codes.
                string alt = locale switch
                {
                    "en" => "english",
                    "ru" => "russian",
                    "pl" => "polish",
                    "uk" => "ukrainian",
                    _ => locale,
                };
                if (!parsed.RootElement.TryGetProperty( alt, out block )
                    || block.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
            }

            LocaleTranslation t = new(
                ReadString( block, "title" ),
                ReadString( block, "body_html" ) ?? ReadString( block, "bodyHtml" ),
                ReadString( block, "meta_title" ) ?? ReadString( block, "metaTitle" ),
                ReadString( block, "meta_description" ) ?? ReadString( block, "metaDescription" ) );
            if (string.IsNullOrWhiteSpace( t.Title )
                && string.IsNullOrWhiteSpace( t.BodyHtml )
                && string.IsNullOrWhiteSpace( t.MetaTitle )
                && string.IsNullOrWhiteSpace( t.MetaDescription ))
            {
                continue;
            }

            result[locale] = t;
        }

        return result;
    }

    private static void AddIfPresent(
        List<Dictionary<string, object?>> inputs,
        Dictionary<string, string> digests,
        string key,
        string locale,
        string? value )
    {
        if (string.IsNullOrWhiteSpace( value ))
        {
            return;
        }

        if (!digests.TryGetValue( key, out string? digest )
            || string.IsNullOrWhiteSpace( digest ))
        {
            return;
        }

        inputs.Add( new Dictionary<string, object?>
        {
            ["key"] = key,
            ["locale"] = locale,
            ["value"] = value.Trim(),
            ["translatableContentDigest"] = digest,
        } );
    }

    private static string ResolveSourceLocale( string? languageHint )
    {
        string raw = (languageHint ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace( raw ))
        {
            return "be";
        }

        if (raw is "en" or "eng" || raw.Contains( "англ", StringComparison.Ordinal )
            || raw.Contains( "english", StringComparison.Ordinal ))
        {
            return "en";
        }

        if (raw is "ru" or "rus" || raw.Contains( "рус", StringComparison.Ordinal )
            || raw.Contains( "russian", StringComparison.Ordinal ))
        {
            return "ru";
        }

        if (raw is "pl" or "pol" || raw.Contains( "пол", StringComparison.Ordinal )
            || raw.Contains( "polish", StringComparison.Ordinal ))
        {
            return "pl";
        }

        if (raw is "uk" or "ukr" || raw.Contains( "укр", StringComparison.Ordinal )
            || raw.Contains( "ukrain", StringComparison.Ordinal ))
        {
            return "uk";
        }

        return "be";
    }

    private static string? ReadString( JsonElement obj, string name )
    {
        if (!obj.TryGetProperty( name, out JsonElement el ))
        {
            return null;
        }

        return el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString();
    }

    private static string ExtractJsonObject( string content )
    {
        string trimmed = content.Trim();
        Match fence = Regex.Match(
            trimmed,
            @"```(?:json)?\s*(\{[\s\S]*\})\s*```",
            RegexOptions.IgnoreCase );
        if (fence.Success)
        {
            return fence.Groups[1].Value.Trim();
        }

        int start = trimmed.IndexOf( '{' );
        int end = trimmed.LastIndexOf( '}' );
        if (start >= 0 && end > start)
        {
            return trimmed[start..(end + 1)];
        }

        return trimmed;
    }

    private static string? Truncate( string? value, int max )
    {
        if (string.IsNullOrEmpty( value ) || value.Length <= max)
        {
            return value;
        }

        return value[..max];
    }

    private readonly record struct LocaleTranslation(
        string? Title,
        string? BodyHtml,
        string? MetaTitle,
        string? MetaDescription );

    private const string TranslatableResourceQuery = """
        query TranslatableProduct($resourceId: ID!) {
          translatableResource(resourceId: $resourceId) {
            resourceId
            translatableContent {
              key
              value
              digest
              locale
            }
          }
        }
        """;

    private const string TranslationsRegisterMutation = """
        mutation TranslationsRegister($resourceId: ID!, $translations: [TranslationInput!]!) {
          translationsRegister(resourceId: $resourceId, translations: $translations) {
            userErrors { field message }
            translations { key locale value }
          }
        }
        """;

    private const string ShopLocalesQuery = """
        query ShopLocales {
          shopLocales {
            locale
            name
            primary
            published
          }
        }
        """;

    private const string ShopLocaleEnableMutation = """
        mutation ShopLocaleEnable($locale: String!) {
          shopLocaleEnable(locale: $locale) {
            userErrors { field message }
            shopLocale { locale published }
          }
        }
        """;
}
