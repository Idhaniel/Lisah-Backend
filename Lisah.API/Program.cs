using Lisah.API.Data;
using Lisah.API.Integrations.Dojah;
using Lisah.API.Integrations.Flutterwave;
using Lisah.API.Integrations.Flutterwave.Dtos;
using Lisah.API.Integrations.Quidax;
using Lisah.API.Interfaces;
using Lisah.API.Services;
using Lisah.API.Utilities;
using Microsoft.AspNetCore.Authentication.JwtBearer;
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
Microsoft.IdentityModel.Logging.IdentityModelEventSource.ShowPII = true;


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
    options.RequireHttpsMetadata = false; // Set to true in production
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
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddSingleton<BvnProtector>();

builder.Services.AddControllers();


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
builder.Services.AddHttpClient<FlutterwaveService>((sp, client)=>
{
    var config = sp.GetRequiredService<IOptions<FlutterwaveOptions>>().Value;
    client.BaseAddress = new Uri(config.BaseUrl);
    client.DefaultRequestHeaders.Authorization =  new AuthenticationHeaderValue("Bearer", config.SecretKey);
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


// CORS 
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins("http://127.0.0.1:5500") // React dev server
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();


app.UseSwagger();
app.UseSwaggerUI();
app.MapScalarApiReference(options =>
{
    options.OpenApiRoutePattern = "/swagger/v1/swagger.json";
});
app.MapOpenApi();
// Configure the HTTP request pipeline.
//if (app.Environment.IsDevelopment())
//{
//    app.UseSwagger();
//    app.UseSwaggerUI();
//    app.MapOpenApi();
//}
app.UseCors("AllowFrontend");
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
