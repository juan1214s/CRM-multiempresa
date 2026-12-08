using Crm.Application;

namespace Crm.Api;

public static class CustomerEndpoints
{
    public static IEndpointRouteBuilder MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/customers").WithTags("Clientes");

        group.MapPost("/", async (CreateCustomerRequest request, CustomerService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(request, ct);
                return Results.Created($"/api/customers/{created.Id}", created);
            })
            .WithName("CreateCustomer")
            .WithSummary("Registra un cliente.")
            .WithDescription(
                "Normaliza el email (sin espacios, en minúsculas) y exige que sea único dentro de la empresa entre clientes no borrados. " +
                "El cliente nace activo. Valida nombre, apellido y teléfono, y el tracking (máximo 20 claves). Levanta customer.created.")
            .Produces<CustomerDetailResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/", async ([AsParameters] CustomerSearchRequest search, CustomerService service, CancellationToken ct) =>
                Results.Ok(await service.ListAsync(search, ct)))
            .WithName("ListCustomers")
            .WithSummary("Lista paginada de clientes con filtros.")
            .WithDescription(
                "Devuelve solo clientes de la empresa de la API key que no estén borrados, del más nuevo al más viejo. " +
                "Filtros opcionales que se combinan con Y: text (email, nombre o apellido a la vez), q (dígitos = id, con @ = email, " +
                "si no = apellido), firstName, lastName y email (parciales, sin distinguir mayúsculas), phone (compara solo dígitos), " +
                "tag, status (active o blocked), marketingConsent (true o false) y trackingKey + trackingValue, que van siempre juntos. " +
                "createdFrom/createdTo, updatedFrom/updatedTo y lastOrderFrom/lastOrderTo filtran por fecha de alta, de modificación " +
                "y de última compra (ISO 8601 con zona; from incluido, to excluido; sin órdenes no hay última compra). " +
                "minSpent y maxSpent acotan el total gastado (órdenes paid, shipped y delivered), ambos incluidos; sin compras cuenta 0. " +
                "Responde 400 si un texto está vacío o supera 100 caracteres, phone no tiene dígitos, un rango está invertido, " +
                "minSpent es mayor que maxSpent o alguno es negativo, o se envía solo una mitad del tracking. " +
                "page empieza en 1; pageSize vale 20 por defecto y como máximo 100 (un valor mayor se reduce a 100). No levanta eventos.")
            .Produces<PagedResult<CustomerSummaryResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/{id:long}", async (long id, CustomerService service, CancellationToken ct) =>
                Results.Ok(await service.GetAsync(id, ct)))
            .WithName("GetCustomer")
            .WithSummary("Detalle de un cliente.")
            .WithDescription(
                "Incluye tracking y direcciones. Un cliente de otra empresa, borrado o inexistente responde 404. No levanta eventos.")
            .Produces<CustomerDetailResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{id:long}", async (long id, UpdateCustomerRequest request, CustomerService service, CancellationToken ct) =>
                Results.Ok(await service.UpdateAsync(id, request, ct)))
            .WithName("UpdateCustomer")
            .WithSummary("Actualiza nombre, apellido y teléfono.")
            .WithDescription(
                "Reemplaza los tres campos: uno ausente o vacío queda en null. El email no se cambia por aquí. " +
                "Levanta customer.updated solo si algo cambió.")
            .Produces<CustomerDetailResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{id:long}/tracking", async (long id, ReplaceTrackingRequest request, CustomerService service, CancellationToken ct) =>
                Results.Ok(await service.ReplaceTrackingAsync(id, request, ct)))
            .WithName("ReplaceCustomerTracking")
            .WithSummary("Reemplaza el tracking completo del cliente.")
            .WithDescription(
                "Las claves que no vengan se borran; un objeto vacío deja el tracking vacío. Máximo 20 claves de hasta 50 caracteres " +
                "y valores de hasta 500. Levanta customer.tracking_updated solo si el contenido cambió.")
            .Produces<CustomerDetailResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{id:long}",async (long id, CustomerService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(id, ct);
                return Results.NoContent();
            })
            .WithName("DeleteCustomer")
            .WithSummary("Borra un cliente (borrado lógico).")
            .WithDescription(
                "Marca deleted_at: el cliente desaparece de la API y su email queda libre para registrarse de nuevo, " +
                "pero la fila y su historial se conservan. Borrar dos veces responde 404. Levanta customer.deleted.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:long}/addresses", async (long id, AddAddressRequest request, CustomerService service, CancellationToken ct) =>
            {
                var address = await service.AddAddressAsync(id, request, ct);
                return Results.Created($"/api/customers/{id}", address);
            })
            .WithName("AddCustomerAddress")
            .WithSummary("Agrega una dirección al cliente.")
            .WithDescription(
                "type es shipping o billing; line1, city y country son obligatorios; country es ISO de 2 letras. " +
                "Si isDefault es true, la dirección por defecto anterior del mismo tipo deja de serlo. Levanta customer.address_added.")
            .Produces<AddressResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:long}/notes", async (long id, AddNoteRequest request, CustomerService service, CancellationToken ct) =>
            {
                var note = await service.AddNoteAsync(id, request, ct);
                return Results.Created($"/api/customers/{id}", note);
            })
            .WithTags("Etiquetas y notas")
            .WithName("AddCustomerNote")
            .WithSummary("Agrega una nota interna al cliente.")
            .WithDescription("body es obligatorio, de 1 a 5000 caracteres; author es opcional, máximo 100. Levanta customer.note_added.")
            .Produces<NoteResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:long}/tags", async (long id, AddTagRequest request, CustomerService service, CancellationToken ct) =>
                Results.Ok(await service.AddTagAsync(id, request, ct)))
            .WithTags("Etiquetas y notas")
            .WithName("AddCustomerTag")
            .WithSummary("Pone una etiqueta al cliente.")
            .WithDescription(
                "El nombre se guarda en minúsculas; si la etiqueta no existe en la empresa, se crea. Es idempotente: " +
                "ponerla dos veces responde igual y no registra un segundo evento. Devuelve las etiquetas del cliente. " +
                "Levanta customer.tag_added solo cuando el cliente no la tenía.")
            .Produces<IReadOnlyList<string>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:long}/tags/{name}", async (long id, string name, CustomerService service, CancellationToken ct) =>
            {
                await service.RemoveTagAsync(id, name, ct);
                return Results.NoContent();
            })
            .WithTags("Etiquetas y notas")
            .WithName("RemoveCustomerTag")
            .WithSummary("Quita una etiqueta al cliente.")
            .WithDescription(
                "Sin distinguir mayúsculas. Es idempotente: quitar una etiqueta que el cliente no tiene responde 204 igual. " +
                "La etiqueta sigue existiendo en la empresa. Levanta customer.tag_removed solo si el cliente la tenía.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:long}/block", async (long id, CustomerService service, CancellationToken ct) =>
                Results.Ok(await service.BlockAsync(id, ct)))
            .WithName("BlockCustomer")
            .WithSummary("Bloquea al cliente.")
            .WithDescription("Cambia el estado a blocked. Bloquear a un cliente ya bloqueado no hace nada. Levanta customer.blocked solo si cambió.")
            .Produces<CustomerDetailResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:long}/unblock", async (long id, CustomerService service, CancellationToken ct) =>
                Results.Ok(await service.UnblockAsync(id, ct)))
            .WithName("UnblockCustomer")
            .WithSummary("Desbloquea al cliente.")
            .WithDescription("Cambia el estado a active. Desbloquear a un cliente activo no hace nada. Levanta customer.unblocked solo si cambió.")
            .Produces<CustomerDetailResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapGet("/api/tags", async (TagService service, CancellationToken ct) => Results.Ok(await service.ListAsync(ct)))
            .WithTags("Etiquetas y notas")
            .WithName("ListTags")
            .WithSummary("Etiquetas de la empresa.")
            .WithDescription("Todas las etiquetas creadas en la empresa, en orden alfabético, aunque ya ningún cliente las tenga. No levanta eventos.")
            .Produces<IReadOnlyList<TagResponse>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapGet("/{id:long}/timeline",async (long id, int? page, int? pageSize, TimelineService service, CancellationToken ct) =>
                Results.Ok(await service.GetForCustomerAsync(id, page, pageSize, ct)))
            .WithName("GetCustomerTimeline")
            .WithSummary("Historial del cliente, lo más nuevo primero.")
            .WithDescription(
                "Cada ítem trae id, type (área.acción, por ejemplo customer.created), data y createdAt. " +
                "Los eventos se guardan en la misma transacción que el cambio que los produjo y nunca se modifican. " +
                "page empieza en 1; pageSize vale 20 por defecto y como máximo 100. " +
                "Un cliente borrado, inexistente o de otra empresa responde 404. No levanta eventos.")
            .Produces<PagedResult<TimelineItemResponse>>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
