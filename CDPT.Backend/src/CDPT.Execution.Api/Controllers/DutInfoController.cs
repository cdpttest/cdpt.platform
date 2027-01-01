using CDPT.DutContext.Contracts;
using CDPT.Execution.Api.Access;
using CDPT.Execution.Application.DutInfo;
using CDPT.Execution.Application.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CDPT.Execution.Api.Controllers;

[ApiController]
[Route("api/v1/dut-info")]
[Authorize(Policy = ExecutionPolicies.Operator)]
public sealed class DutInfoController(DutInfoProviderFactory providers, IDutInfoLookupStore store) : ControllerBase
{
    [HttpPost("lookups")]
    public async Task<ActionResult<DutInfoLookupResponse>> Lookup([FromBody] DutInfoLookupRequest request, CancellationToken cancellationToken)
    {
        var serial = request.SerialNumber?.Trim();
        var product = request.ProductCode?.Trim();
        if (string.IsNullOrWhiteSpace(serial) || string.IsNullOrWhiteSpace(product))
            throw new ExecutionRequestException(400, "dut_query_invalid", "SerialNumber and ProductCode are required.");
        if (serial.Length > 256 || product.Length > 256)
            throw new ExecutionRequestException(400, "dut_query_invalid", "SerialNumber and ProductCode must be at most 256 characters.");
        var result = await store.LookupAsync(providers.Resolve(), new DutInfoQuery(serial, product), cancellationToken);
        return Ok(result);
    }
}
