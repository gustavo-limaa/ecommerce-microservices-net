using Ecommerce.Catalogo.Api.Application.Services;
using Ecommerce.Catalogo.Api.Domain.GlobalErros;
using Ecommerce.Catalogo.Api.Domain.Interfaces;
using Ecommerce.Catalogo.Api.Infra.Data;
using Ecommerce.Catalogo.Api.Infra.Repository;
using Ecommerce.Catalogo.Api.Mensageria;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Ecommerce.Catalogo.Api.Mensageria.Services;
using Ecommerce.Catalogo.Api.Mensageria.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// configuração  do jwt
var jwtSecret = builder.Configuration["JwtSettings:Secret"]
    ?? throw new InvalidOperationException("JwtSettings:Secret não configurado!");
var jwtIssuer = builder.Configuration["JwtSettings:Issuer"]
    ?? throw new InvalidOperationException("JwtSettings:Issuer não configurado!");
var jwtAudience = builder.Configuration["JwtSettings:Audience"]
    ?? throw new InvalidOperationException("JwtSettings:Audience não configurado!");

// Controllers & OpenAPI
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

// Global Exception Handler
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
// Mensageria (RabbitMQ)
builder.Services.Configure<RabbitMqSettings>(builder.Configuration.GetSection("RabbitMqSettings"));
builder.Services.AddScoped<IEventProcessor, RabbitMqEventProcessor>();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("A ConnectionString 'DefaultConnection' não foi configurada.");

builder.Services.AddDbContext<CatalogoDbContext>(options =>
    options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 30))));
// Injeção de Dependências de Negócio
builder.Services.AddScoped<ICategoriaRepository, CategoriaRepository>();
builder.Services.AddScoped<IProdutoRepository, ProdutoRepository>();
builder.Services.AddScoped<ICatalogoService, CatalogoService>();
builder.Services.AddAuthentication();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy =>
        policy.RequireRole("Admin"));
});
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            ValidAudience = jwtAudience,
            ValidIssuer = jwtIssuer,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        }; options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = context =>
            {
                Console.WriteLine($"JWT Falhou: {context.Exception.Message}");
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddHealthChecks()
    .AddMySql(connectionString)
    .AddCheck<RabbitMqHealthCheck>("RabbitMQ");

builder.Services.AddMemoryCache();

var app = builder.Build();

app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = _ => false
});

app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    ResponseWriter = HealthChecks.UI.Client.UIResponseWriter.WriteHealthCheckUIResponse
});

using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<CatalogoDbContext>();
    MigrateWithRetry(context);   // <- faltou chamar

    static void MigrateWithRetry(DbContext db, int attempts = 15)
    {
        for (var i = 1; ; i++)
        {
            try { db.Database.Migrate(); return; }
            catch (Exception ex) when (i < attempts)
            {
                Console.WriteLine($"Migrate tentativa {i}/{attempts} falhou: {ex.Message}");
                Thread.Sleep(TimeSpan.FromSeconds(3));
            }
        }
    }
}

// Middlewares
app.UseExceptionHandler();

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

internal partial class Program

{ }