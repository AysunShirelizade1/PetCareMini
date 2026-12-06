using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.SignalR;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using PetCareMini.Application.Abstracts.Hubs;
using PetCareMini.Application.Abstracts.Services;
using PetCareMini.Infrastructure;
using PetCareMini.Persistence;
using PetCareMini.Persistence.Contexts;
using PetCareMini.Persistence.Seed;
using PetCareMini.Persistence.Services;
using PetCareMini.WebApi;
using PetCareMini.WebApi.Hubs;
using Serilog;
using System.Text;

//  Configure Serilog from appsettings.json
//Log.Logger = new LoggerConfiguration()
//    .ReadFrom.Configuration(new ConfigurationBuilder()
//        .AddJsonFile("appsettings.json")
//        .Build())
//    .CreateLogger();


var builder = WebApplication.CreateBuilder(args);

//  Use Serilog instead of default logger
//  Serilog is a structured logging library that allows you to
//  log events in a structured format,
//  making it easier to analyze and query logs.
builder.Host.UseSerilog((ctx, cfg) => cfg.ReadFrom.Configuration(ctx.Configuration));

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
builder.Services.AddControllers();
builder.Services.AddPersistenceServices(builder.Configuration);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddInfrastructureServices(builder.Configuration);
// SignalR
builder.Services.AddSignalR();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<INotificationHub, NotificationHub>();
// UserIdentifier üçün (JWT claim)
builder.Services.AddSingleton<IUserIdProvider, NameIdentifierUserIdProvider>();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Write your JWT token here: Bearer {token}"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});
//  JWT Authentication
var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("JWT key is not configured");
if (jwtKey.Length < 32)
{
    throw new InvalidOperationException("JWT key must be at least 32 characters long");
}
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})

.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = builder.Configuration["Jwt:Audience"],
        IssuerSigningKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!) //IF value is null , throw an exception
        )
    };
    // SignalR üçün JWT tokeni query string-dən oxumaq
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            if (!string.IsNullOrEmpty(accessToken) &&
                context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
            {
                context.Token = accessToken;
            }
            return Task.CompletedTask;
        }
    };
});



builder.Services.AddAuthorization();
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy
            //.AllowAnyOrigin()
            .WithOrigins("http://localhost:5173", "http://localhost:5174")//  Vue.js frontend URL-ləri
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "PetCareMini.WebApi v1");
        options.RoutePrefix = string.Empty;
    }); 
}
//  Log every HTTP request automatically
//Middeware-lərdən əvvəl SerilogRequestLogging istifadə olunur ki,
//hər bir HTTP sorğusu avtomatik olaraq loglansın.
//Bu, tətbiqin fəaliyyətini izləmək və problemləri diaqnoz etmək üçün faydalıdır.
app.UseSerilogRequestLogging();
app.UseMiddleware<PetCareMini.WebApi.Middlewares.ExceptionMiddleware>();
app.UseHttpsRedirection();
app.UseRouting();
app.UseCors("AllowAll");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<NotificationHub>("/hubs/notifications");


// Seed Data
using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await DbSeeder.SeedAsync(context);
}

app.Run();