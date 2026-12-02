using System.Text.Json;

namespace Crm.Application;

public sealed class TimelineService(ICustomerRepository customers, ITimelineReader timeline)
{
    public async Task<PagedResult<TimelineItemResponse>> GetForCustomerAsync(
        long customerId, int? page, int? pageSize, CancellationToken cancellationToken = default)
    {
        // Se comprueba el cliente aunque los eventos ya tengan filtro por cuenta: sin esto,
        // un cliente ajeno daría una lista vacía (200) en vez de 404, y revelaría poco pero distinto.
        _ = await customers.GetByIdAsync(customerId, cancellationToken)
            ?? throw new NotFoundException($"No existe el cliente {customerId}.");

        var paging = Paging.From(page, pageSize);
        var (items, total) = await timeline.GetForCustomerAsync(customerId, paging, cancellationToken);
        return new PagedResult<TimelineItemResponse>(
            items.Select(e => new TimelineItemResponse(e.Id, e.Type, ParseData(e.Payload), e.CreatedAt)).ToList(),
            paging.Page, paging.PageSize, total);
    }

    private static JsonElement ParseData(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.Clone();
    }
}
