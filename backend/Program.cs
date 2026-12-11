using backend.Data;
using backend.Services;
using backend.Services.Auth;
using backend.Services.ImageFetch;
using backend.Services.Odoo;
using backend.Services.Shopify;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Text;

var builder = WebApplication.CreateBuilder( args );

// Add services to the container.

// JWT auth
builder.Services.AddAuthentication( JwtBearerDefaults.AuthenticationScheme )
    .AddJwtBearer( options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes( builder.Configuration["Jwt:Secret"]! )
            ),
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                string? cookie = context.Request.Cookies["jwt_token"];
                if (!string.IsNullOrEmpty( cookie ))
                {
                    context.Token = cookie;
                }

                return Task.CompletedTask;
            }
        };
    } );

builder.Services.AddAuthorization( );

const string FrontendCors = "Frontend";
string allowedOrigin = builder.Configuration
    .GetSection( "ClientUrl" )
    .Get<string>( ) ?? string.Empty;

builder.Services.AddCors( options =>
{
    options.AddPolicy( FrontendCors, policy =>
        policy
            .WithOrigins( allowedOrigin )
            .AllowAnyHeader( )
            .AllowAnyMethod( )
            .AllowCredentials( )
    );
} );

builder.Services.AddControllers( );
builder.Services.AddHttpClient( "Shopify" );
builder.Services.AddHttpClient( "Odoo" );
builder.Services.AddHttpClient( "Groq" );
builder.Services.AddHttpClient( "OpenAI", client =>
{
    // Image edits (cover cut-out) can take well over a minute.
    client.Timeout = TimeSpan.FromSeconds( 180 );
} );
builder.Services.AddHttpClient( "Tavily", client =>
{
    // Extract (advanced) can take up to ~45s; search stays quick in practice.
    client.Timeout = TimeSpan.FromSeconds( 60 );
} );
builder.Services.AddHttpClient( "BookLookupPage", client =>
{
    client.Timeout = TimeSpan.FromSeconds( 12 );
    // Real browser UA — Cloudflare often 403s custom bot agents from datacenter IPs.
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36" );
    client.DefaultRequestHeaders.Accept.ParseAdd(
        "text/html,application/xhtml+xml,application/xml;q=0.9,application/json;q=0.8,*/*;q=0.7" );
    client.DefaultRequestHeaders.AcceptLanguage.ParseAdd( "be,ru;q=0.9,en;q=0.8" );
} );
builder.Services.AddHttpClient( "BookLookupImage", client =>
{
    client.Timeout = TimeSpan.FromSeconds( 25 );
    client.DefaultRequestVersion = System.Net.HttpVersion.Version11;
    client.DefaultVersionPolicy = System.Net.Http.HttpVersionPolicy.RequestVersionOrLower;
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36" );
    client.DefaultRequestHeaders.Accept.ParseAdd(
        "image/avif,image/webp,image/apng,image/svg+xml,image/*,*/*;q=0.8" );
    client.DefaultRequestHeaders.AcceptLanguage.ParseAdd( "be,ru;q=0.9,en;q=0.8" );
} )
.ConfigurePrimaryHttpMessageHandler( () => new System.Net.Http.SocketsHttpHandler
{
    AutomaticDecompression = System.Net.DecompressionMethods.All,
    // Manual redirect following so each hop is allowlist-checked (SSRF).
    AllowAutoRedirect = false,
    ConnectTimeout = TimeSpan.FromSeconds( 10 ),
} );
builder.Services.AddHttpClient( "BookLookupJson", client =>
{
    client.Timeout = TimeSpan.FromSeconds( 20 );
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36" );
    client.DefaultRequestHeaders.Accept.ParseAdd( "application/json" );
    client.DefaultRequestHeaders.AcceptLanguage.ParseAdd( "be,ru;q=0.9,en;q=0.8" );
} );
builder.Services.AddHttpClient( RelayRemoteImageFetcher.HttpClientName, client =>
{
    client.Timeout = TimeSpan.FromSeconds( 45 );
} );

builder.Services.Configure<ImageFetchOptions>( opts =>
{
    builder.Configuration.GetSection( ImageFetchOptions.SectionName ).Bind( opts );
    string? relayUrl = Environment.GetEnvironmentVariable( "IMAGE_FETCH_RELAY_URL" );
    if (!string.IsNullOrWhiteSpace( relayUrl ))
    {
        opts.RelayUrl = relayUrl.Trim();
    }

    string? relayToken = Environment.GetEnvironmentVariable( "IMAGE_FETCH_RELAY_TOKEN" );
    if (!string.IsNullOrWhiteSpace( relayToken ))
    {
        opts.RelayToken = relayToken.Trim();
    }

    string? disableDirect = Environment.GetEnvironmentVariable( "IMAGE_FETCH_DISABLE_DIRECT" );
    if (bool.TryParse( disableDirect, out bool disable ))
    {
        opts.DisableDirect = disable;
    }
} );
builder.Services.AddSingleton<SupplierImageHostAllowlist>();
builder.Services.AddSingleton<DirectRemoteImageFetcher>();
builder.Services.AddSingleton<RelayRemoteImageFetcher>();
builder.Services.AddSingleton<IRemoteImageFetcher, CascadingRemoteImageFetcher>();

builder.Services.AddMemoryCache( );
builder.Services.AddScoped<JwtService>( );
builder.Services.AddScoped<OdooJsonRpcClient>( );
builder.Services.AddScoped<OdooAuthService>( );
builder.Services.AddScoped<OdooBukinistkaSessionResolver>( );
builder.Services.AddScoped<OdooProductService>( );
builder.Services.AddScoped<OdooStockReceiptService>( );
builder.Services.AddScoped<OdooStockDeliveryService>( );
builder.Services.AddScoped<OdooPosSalesReader>( );
builder.Services.AddScoped<OdooOutgoingDeliveryReader>( );
builder.Services.AddScoped<KirmaBukinistkaOfferService>( );
builder.Services.AddScoped<BukinistkaPosShopifySyncService>( );
builder.Services.AddScoped<BukinistkaOdooOutShopifySyncService>( );
builder.Services.AddScoped<BukinistkaPosInvoiceService>( );
builder.Services.AddScoped<BukinistkaShopifyOdooDeliverySyncService>( );
builder.Services.AddScoped<ConsignmentSellerService>( );
builder.Services.AddScoped<ConsignmentTransferService>( );
builder.Services.AddScoped<ConsignmentInvoiceService>( );
builder.Services.AddScoped<BukinistkaInventoryService>( );
builder.Services.AddScoped<BukinistkaSupplyService>( );
builder.Services.AddHostedService<BukinistkaPosSyncHostedService>( );
builder.Services.AddScoped<SupplierService>( );
builder.Services.AddScoped<SupplierInventoryService>( );
builder.Services.AddScoped<ProductLedgerService>( );
builder.Services.AddScoped<InventorySalesCacheService>( );
builder.Services.AddScoped<SupplyService>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<ShopifyGraphqlClient>();
builder.Services.AddScoped<ShopifyInventoryService>();
builder.Services.AddScoped<ShopifyProductTranslationService>();
builder.Services.AddScoped<ShopifyProductCatalogService>();
builder.Services.AddScoped<ShopifyVariantLookupService>();
builder.Services.AddScoped<ShopifyOrderFetchService>();
builder.Services.AddScoped<InvoicePdfTextExtractor>();
builder.Services.AddScoped<InvoiceLineItemParser>();
builder.Services.AddScoped<GroqInvoiceExtractionService>();
builder.Services.AddScoped<InvoiceExpenseExtractionService>();
builder.Services.AddSingleton<BookTempMediaStore>();
builder.Services.AddScoped<TavilySearchService>();
builder.Services.AddSingleton<BookCoverStylizer>();
builder.Services.AddScoped<SupplierPriceListLookupService>();
builder.Services.AddScoped<BookLookupService>();
builder.Services.AddScoped<VatReportProfitService>();
builder.Services.AddScoped<VatReportQueryService>();
builder.Services.AddScoped<VatReportGenerationService>();
builder.Services.AddScoped<VatReportMutationService>();
builder.Services.AddScoped<VatReportLockService>();
builder.Services.AddScoped<VatReportFinanceSyncService>();
builder.Services.AddScoped<VatReportUnpaidLinkService>();
builder.Services.AddScoped<VatReportService>();
builder.Services.AddScoped<FinanceService>();
builder.Services.AddScoped<KirmashService>();
builder.Services.AddHttpContextAccessor();

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>( options =>
{
    options.MultipartBodyLengthLimit = 32 * 1024 * 1024;
    options.ValueLengthLimit = 32 * 1024 * 1024;
} );
builder.WebHost.ConfigureKestrel( options =>
{
    options.Limits.MaxRequestBodySize = 32 * 1024 * 1024;
} );

// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer( );
builder.Services.AddSwaggerGen( );

builder.Services.AddDbContext<AppDbContext>( options =>
    options.UseNpgsql( builder.Configuration.GetConnectionString( "DefaultConnection" ) )
        // SQL-only migrations update the DB; snapshot is kept in sync manually.
        .ConfigureWarnings( w =>
            w.Ignore( Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning ) ) );

var app = builder.Build( );

{
    ImageFetchOptions imageFetchOpts =
        app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ImageFetchOptions>>().Value;
    var imageFetchLogger = app.Services.GetRequiredService<ILoggerFactory>()
        .CreateLogger( "ImageFetchStartup" );
    string? relayHost = null;
    if (!string.IsNullOrWhiteSpace( imageFetchOpts.RelayUrl )
        && Uri.TryCreate( imageFetchOpts.RelayUrl.Trim(), UriKind.Absolute, out Uri? relayUri ))
    {
        relayHost = relayUri.Host;
    }

    bool relayConfigured =
        !string.IsNullOrWhiteSpace( imageFetchOpts.RelayUrl )
        && !string.IsNullOrWhiteSpace( imageFetchOpts.RelayToken );
    imageFetchLogger.LogInformation(
        "ImageFetch startup RelayConfigured={RelayConfigured} RelayUrlHost={RelayUrlHost} DisableDirect={DisableDirect} Fetcher=CascadingRemoteImageFetcher",
        relayConfigured,
        relayHost ?? "(none)",
        imageFetchOpts.DisableDirect );
}

using (var scope = app.Services.CreateScope( ))
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>( );
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>( ).CreateLogger( "Startup" );
    try
    {
        logger.LogInformation( "Applying database migrations..." );
        db.Database.Migrate( );
        // Belt-and-suspenders: keep schema usable even if a raw SQL migration
        // was skipped or partially applied on an older deploy.
        db.Database.ExecuteSqlRaw(
            """
            ALTER TABLE "KirmaBukinistkaOffers"
                ADD COLUMN IF NOT EXISTS "OdooProductId" integer NULL;
            ALTER TABLE "KirmaBukinistkaOffers"
                ADD COLUMN IF NOT EXISTS "OdooQuantityBeforeAccept" integer NULL;
            ALTER TABLE "KirmaBukinistkaOffers"
                ADD COLUMN IF NOT EXISTS "AcceptedListPrice" numeric(18,2) NULL;
            ALTER TABLE "KirmaBukinistkaOffers"
                ADD COLUMN IF NOT EXISTS "SyncOnSale" boolean NOT NULL DEFAULT false;
            ALTER TABLE "KirmaBukinistkaOffers"
                ADD COLUMN IF NOT EXISTS "Direction" character varying(32) NOT NULL DEFAULT 'KirmaToBukinistka';
            UPDATE "KirmaBukinistkaOffers"
                SET "Direction" = 'KirmaToBukinistka'
                WHERE "Direction" IS NULL OR TRIM("Direction") = '';
            ALTER TABLE "KirmaBukinistkaOffers"
                ADD COLUMN IF NOT EXISTS "IsAssignment" boolean NOT NULL DEFAULT false;
            ALTER TABLE "KirmaBukinistkaOffers"
                ADD COLUMN IF NOT EXISTS "PeerPriceChangePending" boolean NOT NULL DEFAULT false;
            ALTER TABLE "KirmaBukinistkaOffers"
                ADD COLUMN IF NOT EXISTS "AcceptedAtUtc" timestamp with time zone NULL;
            UPDATE "KirmaBukinistkaOffers"
                SET "AcceptedAtUtc" = "CreatedAtUtc"
                WHERE "Status" = 'Accepted' AND "AcceptedAtUtc" IS NULL;
            CREATE INDEX IF NOT EXISTS "IX_KirmaBukinistkaOffers_PeerPriceChangePending"
                ON "KirmaBukinistkaOffers" ("PeerPriceChangePending");
            CREATE INDEX IF NOT EXISTS "IX_KirmaBukinistkaOffers_Direction_Status_ShopifyProductId"
                ON "KirmaBukinistkaOffers" ("Direction", "Status", "ShopifyProductId");
            CREATE INDEX IF NOT EXISTS "IX_KirmaBukinistkaOffers_Direction_Status_OdooProductId"
                ON "KirmaBukinistkaOffers" ("Direction", "Status", "OdooProductId");

            CREATE TABLE IF NOT EXISTS "KirmaBukinistkaPendingOfferSaleDeductions" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "OfferId" integer NOT NULL,
                "Source" character varying(32) NOT NULL,
                "SourceKey" character varying(128) NOT NULL,
                "Quantity" integer NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_KirmaBukinistkaPendingOfferSaleDeductions" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_KirmaBukinistkaPendingOfferSaleDeductions_Offers"
                    FOREIGN KEY ("OfferId") REFERENCES "KirmaBukinistkaOffers" ("Id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_KirmaBukinistkaPendingOfferSaleDeductions_Source_SourceKey_OfferId"
                ON "KirmaBukinistkaPendingOfferSaleDeductions" ("Source", "SourceKey", "OfferId");
            CREATE INDEX IF NOT EXISTS "IX_KirmaBukinistkaPendingOfferSaleDeductions_OfferId"
                ON "KirmaBukinistkaPendingOfferSaleDeductions" ("OfferId");

            CREATE TABLE IF NOT EXISTS "KirmaBukinistkaPosSales" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "OdooPosOrderId" integer NOT NULL,
                "OdooPosOrderLineId" integer NOT NULL,
                "OdooPosOrderName" character varying(128) NULL,
                "OfferId" integer NULL,
                "OdooProductId" integer NOT NULL,
                "ShopifyProductId" character varying(64) NOT NULL,
                "ShopifyVariantId" character varying(64) NOT NULL DEFAULT '',
                "Quantity" integer NOT NULL,
                "ProductName" character varying(512) NOT NULL,
                "IsOwnStock" boolean NOT NULL DEFAULT false,
                "SoldAtUtc" timestamp with time zone NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_KirmaBukinistkaPosSales" PRIMARY KEY ("Id")
            );
            ALTER TABLE "KirmaBukinistkaPosSales"
                ADD COLUMN IF NOT EXISTS "IsOwnStock" boolean NOT NULL DEFAULT false;
            ALTER TABLE "KirmaBukinistkaPosSales"
                ADD COLUMN IF NOT EXISTS "IsReversed" boolean NOT NULL DEFAULT false;
            ALTER TABLE "KirmaBukinistkaPosSales"
                ADD COLUMN IF NOT EXISTS "IsReturn" boolean NOT NULL DEFAULT false;
            ALTER TABLE "KirmaBukinistkaPosSales"
                ADD COLUMN IF NOT EXISTS "IsInvoiced" boolean NOT NULL DEFAULT false;
            ALTER TABLE "KirmaBukinistkaPosSales"
                ADD COLUMN IF NOT EXISTS "InvoicedAtUtc" timestamp with time zone NULL;
            ALTER TABLE "KirmaBukinistkaPosSales"
                ADD COLUMN IF NOT EXISTS "VatReportRowId" integer NULL;
            CREATE INDEX IF NOT EXISTS "IX_KirmaBukinistkaPosSales_IsInvoiced"
                ON "KirmaBukinistkaPosSales" ("IsInvoiced");
            CREATE TABLE IF NOT EXISTS "KirmaBukinistkaPosSyncStates" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "LastSyncedAtUtc" timestamp with time zone NULL,
                "LastProcessedOrderId" integer NULL,
                CONSTRAINT "PK_KirmaBukinistkaPosSyncStates" PRIMARY KEY ("Id")
            );
            CREATE TABLE IF NOT EXISTS "KirmaBukinistkaOdooOwnStockBuffers" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "OdooProductId" integer NOT NULL,
                "OwnQtyRemaining" integer NOT NULL DEFAULT 0,
                "UpdatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_KirmaBukinistkaOdooOwnStockBuffers" PRIMARY KEY ("Id")
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_KirmaBukinistkaOdooOwnStockBuffers_OdooProductId"
                ON "KirmaBukinistkaOdooOwnStockBuffers" ("OdooProductId");

            CREATE TABLE IF NOT EXISTS "KirmaBukinistkaShopifyDeliverySyncs" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "ShopifyOrderId" character varying(64) NOT NULL,
                "ShopifyOrderNumber" character varying(64) NOT NULL,
                "ShopifyProductId" character varying(64) NOT NULL,
                "ShopifyVariantId" character varying(64) NOT NULL DEFAULT '',
                "OfferId" integer NOT NULL,
                "OdooProductId" integer NOT NULL,
                "Quantity" integer NOT NULL,
                "OdooPickingId" integer NOT NULL,
                "OdooPickingName" character varying(128) NULL,
                "SoldAtUtc" timestamp with time zone NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_KirmaBukinistkaShopifyDeliverySyncs" PRIMARY KEY ("Id")
            );
            ALTER TABLE "KirmaBukinistkaShopifyDeliverySyncs"
                ADD COLUMN IF NOT EXISTS "IsCancelled" boolean NOT NULL DEFAULT false;
            ALTER TABLE "KirmaBukinistkaShopifyDeliverySyncs"
                ADD COLUMN IF NOT EXISTS "CancelledAtUtc" timestamp with time zone NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_KirmaBukinistkaShopifyDeliverySyncs_Order_Product_Offer"
                ON "KirmaBukinistkaShopifyDeliverySyncs" ("ShopifyOrderId", "ShopifyProductId", "ShopifyVariantId", "OfferId");
            CREATE TABLE IF NOT EXISTS "KirmaBukinistkaShopifyDeliverySyncStates" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "LastSyncedAtUtc" timestamp with time zone NULL,
                CONSTRAINT "PK_KirmaBukinistkaShopifyDeliverySyncStates" PRIMARY KEY ("Id")
            );

            CREATE TABLE IF NOT EXISTS "KirmaBukinistkaReceiptDrafts" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "Status" character varying(32) NOT NULL,
                "CreatedByLogin" character varying(256) NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "UpdatedAtUtc" timestamp with time zone NOT NULL,
                "LastError" character varying(2048) NULL,
                "OdooPickingId" integer NULL,
                "OdooPickingName" character varying(128) NULL,
                CONSTRAINT "PK_KirmaBukinistkaReceiptDrafts" PRIMARY KEY ("Id")
            );
            CREATE INDEX IF NOT EXISTS "IX_KirmaBukinistkaReceiptDrafts_Status"
                ON "KirmaBukinistkaReceiptDrafts" ("Status");

            CREATE TABLE IF NOT EXISTS "KirmaBukinistkaReceiptDraftLines" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "ReceiptDraftId" integer NOT NULL,
                "OfferId" integer NOT NULL,
                "OdooProductId" integer NOT NULL,
                "OdooProductName" character varying(512) NOT NULL,
                "ListPrice" numeric(18,2) NULL,
                "ApplyKirmaCostPrice" boolean NULL,
                CONSTRAINT "PK_KirmaBukinistkaReceiptDraftLines" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_KirmaBukinistkaReceiptDraftLines_Drafts"
                    FOREIGN KEY ("ReceiptDraftId")
                    REFERENCES "KirmaBukinistkaReceiptDrafts" ("Id")
                    ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_KirmaBukinistkaReceiptDraftLines_Draft_Offer"
                ON "KirmaBukinistkaReceiptDraftLines" ("ReceiptDraftId", "OfferId");

            ALTER TABLE "Suppliers"
                ADD COLUMN IF NOT EXISTS "PriceListUrl" text NULL;

            CREATE TABLE IF NOT EXISTS "Kirmashes" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "Title" character varying(256) NOT NULL,
                "Description" text NOT NULL DEFAULT '',
                "EventDate" date NOT NULL,
                "Status" character varying(32) NOT NULL DEFAULT 'draft',
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "UpdatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_Kirmashes" PRIMARY KEY ("Id")
            );

            CREATE TABLE IF NOT EXISTS "KirmashLines" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "KirmashId" integer NOT NULL,
                "ShopifyProductId" character varying(64) NOT NULL,
                "ShopifyVariantId" character varying(64) NOT NULL DEFAULT '',
                "Title" character varying(512) NOT NULL,
                "UnitPrice" numeric(12,2) NOT NULL,
                "Quantity" integer NOT NULL,
                CONSTRAINT "PK_KirmashLines" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_KirmashLines_Kirmashes"
                    FOREIGN KEY ("KirmashId") REFERENCES "Kirmashes" ("Id") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_KirmashLines_KirmashId"
                ON "KirmashLines" ("KirmashId");

            CREATE TABLE IF NOT EXISTS "KirmashPriceTags" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "KirmashId" integer NOT NULL,
                "KirmashLineId" integer NOT NULL,
                "Sequence" integer NOT NULL,
                "Title" character varying(512) NOT NULL,
                "UnitPrice" numeric(12,2) NOT NULL,
                "CheckoutUrl" character varying(2048) NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_KirmashPriceTags" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_KirmashPriceTags_Kirmashes"
                    FOREIGN KEY ("KirmashId") REFERENCES "Kirmashes" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_KirmashPriceTags_KirmashLines"
                    FOREIGN KEY ("KirmashLineId") REFERENCES "KirmashLines" ("Id") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_KirmashPriceTags_KirmashId"
                ON "KirmashPriceTags" ("KirmashId");
            CREATE INDEX IF NOT EXISTS "IX_KirmashPriceTags_KirmashLineId"
                ON "KirmashPriceTags" ("KirmashLineId");

            ALTER TABLE "VatReportRows"
                ADD COLUMN IF NOT EXISTS "Comment" character varying(1024) NULL;

            ALTER TABLE "FinanceMovements"
                ADD COLUMN IF NOT EXISTS "IncludeInExpenses" boolean NOT NULL DEFAULT true;

            CREATE TABLE IF NOT EXISTS "ProductVatRates" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "ShopifyProductId" character varying(64) NOT NULL,
                "VatRatePercent" numeric(5,2) NOT NULL DEFAULT 23,
                "UpdatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_ProductVatRates" PRIMARY KEY ("Id")
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_ProductVatRates_ShopifyProductId"
                ON "ProductVatRates" ("ShopifyProductId");

            ALTER TABLE "SupplyProducts"
                ADD COLUMN IF NOT EXISTS "ProductTitle" character varying(512) NOT NULL DEFAULT '';
            ALTER TABLE "SupplyProducts"
                ADD COLUMN IF NOT EXISTS "ProductAuthor" character varying(256) NOT NULL DEFAULT '';

            ALTER TABLE "Supplies"
                ADD COLUMN IF NOT EXISTS "Note" character varying(2000) NOT NULL DEFAULT '';

            CREATE TABLE IF NOT EXISTS "ConsignmentSellers" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "CompanyName" character varying(256) NOT NULL,
                "Nip" character varying(64) NOT NULL DEFAULT '',
                "CountryCode" character varying(8) NOT NULL,
                "Address" character varying(512) NOT NULL DEFAULT '',
                "City" character varying(128) NOT NULL DEFAULT '',
                "PostalCode" character varying(32) NOT NULL DEFAULT '',
                "Email" character varying(256) NULL,
                "Phone" character varying(64) NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "UpdatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_ConsignmentSellers" PRIMARY KEY ("Id")
            );
            CREATE INDEX IF NOT EXISTS "IX_ConsignmentSellers_CompanyName"
                ON "ConsignmentSellers" ("CompanyName");

            CREATE TABLE IF NOT EXISTS "ConsignmentTransfers" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "SellerId" integer NOT NULL,
                "TransferredAtUtc" timestamp with time zone NOT NULL,
                "DecreaseStock" boolean NOT NULL DEFAULT false,
                "Note" character varying(2000) NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_ConsignmentTransfers" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_ConsignmentTransfers_ConsignmentSellers_SellerId"
                    FOREIGN KEY ("SellerId") REFERENCES "ConsignmentSellers" ("Id") ON DELETE RESTRICT
            );
            CREATE INDEX IF NOT EXISTS "IX_ConsignmentTransfers_SellerId"
                ON "ConsignmentTransfers" ("SellerId");
            CREATE INDEX IF NOT EXISTS "IX_ConsignmentTransfers_TransferredAtUtc"
                ON "ConsignmentTransfers" ("TransferredAtUtc");

            CREATE TABLE IF NOT EXISTS "ConsignmentTransferLines" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "TransferId" integer NOT NULL,
                "ShopifyProductId" character varying(64) NOT NULL,
                "ShopifyVariantId" character varying(64) NOT NULL DEFAULT '',
                "ProductName" character varying(512) NOT NULL DEFAULT '',
                "Quantity" integer NOT NULL,
                "UnitPrice" numeric(12,2) NOT NULL DEFAULT 0,
                "RemainingQuantity" integer NOT NULL,
                "OdooProductId" integer NULL,
                CONSTRAINT "PK_ConsignmentTransferLines" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_ConsignmentTransferLines_ConsignmentTransfers_TransferId"
                    FOREIGN KEY ("TransferId") REFERENCES "ConsignmentTransfers" ("Id") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_ConsignmentTransferLines_TransferId"
                ON "ConsignmentTransferLines" ("TransferId");
            CREATE INDEX IF NOT EXISTS "IX_ConsignmentTransferLines_ShopifyProductId"
                ON "ConsignmentTransferLines" ("ShopifyProductId");

            CREATE TABLE IF NOT EXISTS "ConsignmentInvoices" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "SellerId" integer NOT NULL,
                "InvoiceNumber" character varying(128) NOT NULL,
                "InvoiceDateUtc" timestamp with time zone NOT NULL,
                "VatReportId" integer NOT NULL,
                "VatReportRowId" integer NULL,
                "ShopifyOrderId" character varying(128) NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                CONSTRAINT "PK_ConsignmentInvoices" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_ConsignmentInvoices_ConsignmentSellers_SellerId"
                    FOREIGN KEY ("SellerId") REFERENCES "ConsignmentSellers" ("Id") ON DELETE RESTRICT
            );
            CREATE INDEX IF NOT EXISTS "IX_ConsignmentInvoices_SellerId"
                ON "ConsignmentInvoices" ("SellerId");
            CREATE INDEX IF NOT EXISTS "IX_ConsignmentInvoices_VatReportId"
                ON "ConsignmentInvoices" ("VatReportId");

            CREATE TABLE IF NOT EXISTS "ConsignmentInvoiceLines" (
                "Id" integer GENERATED BY DEFAULT AS IDENTITY,
                "InvoiceId" integer NOT NULL,
                "TransferLineId" integer NOT NULL,
                "Quantity" integer NOT NULL,
                "UnitPrice" numeric(12,2) NOT NULL DEFAULT 0,
                "VatRatePercent" numeric(7,2) NOT NULL DEFAULT 0,
                CONSTRAINT "PK_ConsignmentInvoiceLines" PRIMARY KEY ("Id"),
                CONSTRAINT "FK_ConsignmentInvoiceLines_ConsignmentInvoices_InvoiceId"
                    FOREIGN KEY ("InvoiceId") REFERENCES "ConsignmentInvoices" ("Id") ON DELETE CASCADE,
                CONSTRAINT "FK_ConsignmentInvoiceLines_ConsignmentTransferLines_TransferLineId"
                    FOREIGN KEY ("TransferLineId") REFERENCES "ConsignmentTransferLines" ("Id") ON DELETE RESTRICT
            );
            CREATE INDEX IF NOT EXISTS "IX_ConsignmentInvoiceLines_InvoiceId"
                ON "ConsignmentInvoiceLines" ("InvoiceId");
            CREATE INDEX IF NOT EXISTS "IX_ConsignmentInvoiceLines_TransferLineId"
                ON "ConsignmentInvoiceLines" ("TransferLineId");
            """ );
        logger.LogInformation( "Database migrations applied." );
    }
    catch (Exception ex)
    {
        logger.LogCritical( ex, "Database migration failed. Backend will not start." );
        throw;
    }
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment( ))
{
    app.UseSwagger( );
    app.UseSwaggerUI( );
}

app.UseHttpsRedirection( );
app.UseRouting( );

app.UseCors( FrontendCors );
app.UseAuthentication( );
app.UseAuthorization( );

app.MapControllers( );

app.Run( );
