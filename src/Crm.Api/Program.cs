using Crm.Api;
using Crm.Application;
using Crm.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddAwsConfiguration();

builder.Services.AddOpenApi(o =>
{
    o.AddDocumentTransformer<SecuritySchemesTransformer>();
    o.AddDocumentTransformer<RateLimitResponsesTransformer>();
});
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddStructuredLogging();
builder.Services.AddClientAddress(builder.Configuration);
builder.Services.AddCrmHealthChecks();
builder.Services.AddCrmRateLimiting(builder.Configuration);
builder.AddOpenTelemetryIfConfigured();
builder.AddCrmSecurityHeaders();
builder.Services.AddOriginVerify(builder.Configuration);
builder.Services.AddAWSLambdaHosting(LambdaEventSource.HttpApi);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddScoped<CurrentAccount>();
builder.Services.AddScoped<ICurrentAccount>(sp => sp.GetRequiredService<CurrentAccount>());
builder.Services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentAccount>());

// Solo lee y escribe la cookie. Quién es la empresa lo sigue decidiendo ApiKeyMiddleware.
builder.Services.AddAuthentication(SessionCookie.Scheme)
    .AddCookie(SessionCookie.Scheme, o => SessionCookie.Configure(o, builder.Environment));

var app = builder.Build();

// Primero la IP real (detrás del balanceador), luego el log por petición, que debe ir por fuera
// del manejador de excepciones para registrar también los 500 con su código final.
app.UseForwardedHeaders();
// Las cabeceras de seguridad van tan afuera como se puede: así llegan también a los 401, 404, 429 y 500.
app.UseCrmSecurityHeaders();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseExceptionHandler();
app.UseOriginVerify();

// Swagger solo en Desarrollo: en producción no quiero publicar el mapa completo de la API.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "CRM API v1"));
}

app.UseAuthentication();
app.UseMiddleware<ApiKeyMiddleware>();
// Después de ApiKeyMiddleware: el límite de /api es por API key o por usuario, y hay que saber quién llama.
// Una petición sin credencial ya salió con 401 y no gasta el contador de nadie.
app.UseRateLimiter();

app.MapHealthEndpoints();
app.MapAccountEndpoints();
app.MapAuthEndpoints();
app.MapApiKeyEndpoints();
app.MapUserEndpoints();
app.MapCustomerEndpoints();
app.MapTaskEndpoints();
app.MapOrderEndpoints();
app.MapWebhookEndpoints();

app.Run();

// Las pruebas de integración necesitan un tipo público para WebApplicationFactory<Program>.
public partial class Program { }
