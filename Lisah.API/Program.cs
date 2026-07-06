using Lisah.API.Data;
using Lisah.API.Integrations.Dojah;
using Lisah.API.Integrations.Flutterwave;
using Lisah.API.Integrations.Flutterwave.Dtos;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Interfaces;
using Lisah.API.Services;
using Lisah.API.Utilities;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
if (builder.Environment.IsDevelopment())
{
    // PII in token-validation errors is invaluable while debugging and a liability anywhere else.
    Microsoft.IdentityModel.Logging.IdentityModelEventSource.ShowPII = true;
}


// Temporarily unconfigure the 20 seconds request timeout for debugging purposes.
builder.WebHost.ConfigureKestrel(serverOptions =>
{
    serverOptions.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(2);
    serverOptions.Limits.RequestHeadersTimeout = TimeSpan.FromMinutes(2);
});


// Add services to the container.

// JWT Authentication Service
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
}).AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = !builder.Environment.IsDevelopment(); // HTTPS enforced outside dev
    options.SaveToken = true; // hmmmm 
    options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
    {
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Environment.GetEnvironmentVariable("JWT_KEY") ?? builder.Configuration["JWT-Config:Key"])),
        ValidIssuer = Environment.GetEnvironmentVariable("JWT_ISSUER") ?? builder.Configuration["JWT-Config:Issuer"],
        ValidAudience = Environment.GetEnvironmentVariable("JWT_AUDIENCE") ?? builder.Configuration["JWT-Config:Audience"],
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true
    };
    //options.Events = new JwtBearerEvents
    //{
    //    OnAuthenticationFailed = context =>
    //    {
    //        Console.WriteLine($"AUTH FAILED: {context.Exception.GetType().Name}: {context.Exception.Message}");
    //        return Task.CompletedTask;
    //    },
    //    OnChallenge = context =>
    //    {
    //        Console.WriteLine($"CHALLENGE: {context.Error}, {context.ErrorDescription}");
    //        return Task.CompletedTask;
    //    }
    //};
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("RequireKycComplete", policy =>
    {
        policy.RequireClaim("is_kyc", "true");
    });
});

// Database services
builder.Services.AddDbContext<LisahDbContext>(options =>
{
    options.UseNpgsql(
        Environment.GetEnvironmentVariable("DB_CONNECTION")
        ?? builder.Configuration.GetConnectionString("LisahDatabase"));
    options.AddInterceptors(new LedgerImmutabilityInterceptor());
});

// Helper Services
builder.Services.AddScoped<PasswordHandlerService>();
builder.Services.AddScoped<JwtService>();
builder.Services.AddScoped<OtpService>();
builder.Services.AddScoped<WalletLedgerService>();
builder.Services.AddScoped<AssetLockService>();
builder.Services.AddScoped<TreasuryService>();
builder.Services.AddScoped<WalletProvisioningService>();
builder.Services.AddScoped<TradeSettlementService>();
builder.Services.AddHostedService<MaintenanceWorker>(); // stuck-trade sweeper + nightly ledger integrity
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddSingleton<BvnProtector>();

builder.Services.AddControllers();

// Rate limiting: brute-force/OTP-guessing protection on the auth surface. 10 requests/min per IP
// covers normal sign-in/sign-up flows with room to spare; a credential stuffer hits 429 instantly.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});


// Documentation services
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new Microsoft.OpenApi.OpenApiInfo { Title = "Lisah API", Version = "v1" });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste your JWT here (no 'Bearer ' prefix)."
    });

    options.AddSecurityRequirement(document => new()
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
    var xmlFilename = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFilename);
    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath);
    }
});

// Htto Clients Configuration
// DOJAH
builder.Services.AddHttpClient<DojahService>();


// FLUTTTERWAVE
builder.Services.Configure<FlutterwaveOptions>(
    builder.Configuration.GetSection(FlutterwaveOptions.SectionName)
);
builder.Services.AddHttpClient<FlutterwaveService>((sp, client) =>
{
    var config = sp.GetRequiredService<IOptions<FlutterwaveOptions>>().Value;
    client.BaseAddress = new Uri(config.BaseUrl);
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", config.SecretKey);
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Lisah/1.0");
    client.Timeout = TimeSpan.FromSeconds(30);
}).AddStandardResilienceHandler(options =>
{
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(30);
    options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(60);
});


// QUIDAX
builder.Services.Configure<QuidaxOptions>(builder.Configuration.GetSection(QuidaxOptions.SectionName));
builder.Services.Configure<FeeOptions>(builder.Configuration.GetSection(FeeOptions.SectionName));
builder.Services.Configure<TreasuryOptions>(builder.Configuration.GetSection(TreasuryOptions.SectionName));
builder.Services.AddHttpClient<QuidaxService>((sp, client) =>
{
    var config = sp.GetRequiredService<IOptions<QuidaxOptions>>().Value;
    client.BaseAddress = new Uri(config.BaseUrl);
    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Lisah/1.0");   // same WAF lesson as Flutterwave
    client.Timeout = TimeSpan.FromSeconds(30);
}).AddStandardResilienceHandler(options =>
{
    options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(30);
    options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(60);
});


// CORS: origins come from config ("Cors:AllowedOrigins": ["https://app.lisah.com", ...]) so prod
// domains don't require a code change; falls back to the local dev server.
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
if (corsOrigins is null || corsOrigins.Length == 0)
{
    corsOrigins = new[] { "http://127.0.0.1:5500" };
}
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins(corsOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();

// API docs: dev always; elsewhere only with an explicit opt-in ("ExposeApiDocs": true) — a public
// Swagger page is a free map of your attack surface.
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("ExposeApiDocs"))
{
    app.UseSwagger();
    app.UseSwaggerUI();
    app.MapScalarApiReference(options =>
    {
        options.OpenApiRoutePattern = "/swagger/v1/swagger.json";
    });
    app.MapOpenApi();
}

app.UseCors("AllowFrontend");
app.UseRateLimiter();
//var port = Environment.GetEnvironmentVariable("PORT") ?? "5000";
//app.Urls.Add($"http://*:{port}");

//app.UseHttpsRedirection();
//app.Use(async (context, next) =>
//{
//    var header = context.Request.Headers["Authorization"].ToString();
//    Console.WriteLine($"RAW AUTH HEADER: [{header}]");
//    Console.WriteLine($"LENGTH: {header.Length}");
//    await next();
//});
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Run Migrations at startup
//using (var scope = app.Services.CreateScope())
//{
//    var dbContext = scope.ServiceProvider.GetRequiredService<LisahDbContext>();
//    dbContext.Database.Migrate();
//}

app.Run();
