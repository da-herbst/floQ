using floQ.Domain.Billing;
using floQ.Web.Services.Documents;
using Microsoft.AspNetCore.Mvc;

namespace floQ.Web.Api.V1;

/// <summary>Belegnummern des Tenants (/api/v1/number-configs): Format und nächste
/// Nummer je Beleg, jeweils für das laufende Jahr.</summary>
public static class NumberConfigApi
{
    private record ApiEnvelope(bool Success, object? Data, string? ErrorMessage);

    public static void MapNumberConfigApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/number-configs").RequireAuthorization();

        api.MapGet("/", async (IDocumentEngine engine, CancellationToken ct) => await ListAsync(engine, ct));

        api.MapPut("/", async (IDocumentEngine engine, [FromBody] List<NumberConfigInput> inputs, CancellationToken ct) =>
        {
            var errors = await engine.SaveNumberConfigsAsync(inputs, ct);
            return errors.Count == 0
                ? await ListAsync(engine, ct)
                : Results.Json(new ApiEnvelope(false, null, string.Join(" ", errors)), statusCode: 400);
        });
    }

    private static async Task<IResult> ListAsync(IDocumentEngine engine, CancellationToken ct)
        => Results.Json(new ApiEnvelope(true, (await engine.GetNumberConfigsAsync(ct)).Select(c => new
        {
            c.DocumentType,
            Label = DocumentEngine.NumberConfigLabel(c.DocumentType),
            c.Year,
            c.Prefix,
            c.YearDigits,
            c.Separator,
            c.SequencePadding,
            NextSequence = c.CurrentCounter + 1,
            NextNumber = c.Format(c.CurrentCounter + 1)
        }), null));
}
