using Crm.Api;
using Crm.Application;
using Crm.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi(o => o.AddDocumentTransformer<SecuritySchemesTransformer>());
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddScoped<CurrentAccount>();
builder.Services.AddScoped<ICurrentAccount>(sp => sp.GetRequiredService<CurrentAccount>());

var app = builder.Build();

app.UseExceptionHandler();

// Swagger solo en Desarrollo: en producción no quiero publicar el mapa completo de la API.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "CRM API v1"));
}

app.UseMiddleware<ApiKeyMiddleware>();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
    .WithTags("Sistema")
    .WithName("Health")
    .WithSummary("Estado del servicio.")
    .WithDescription("Responde 200 si el proceso está vivo. No exige API key para que un balanceador o Docker puedan consultarlo.")
    .Produces(StatusCodes.Status200OK);

app.MapAccountEndpoints();
app.MapCustomerEndpoints();
app.MapTaskEndpoints();
app.MapOrderEndpoints();
app.MapWebhookEndpoints();

app.Run();

// Las pruebas de integración necesitan un tipo público para WebApplicationFactory<Program>.
public partial class Program { }
