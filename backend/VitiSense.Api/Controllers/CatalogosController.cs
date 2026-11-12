using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VitiSense.Api.Data;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ParcelasController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public ParcelasController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var parcelas = await _context.Parcelas
            .AsNoTracking()
            .OrderBy(p => p.Id)
            .ToListAsync();

        return Ok(parcelas);
    }
}

[ApiController]
[Route("api/[controller]")]
public class OperariosController : ControllerBase
{
    private readonly VitiSenseDbContext _context;

    public OperariosController(VitiSenseDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var operarios = await _context.Operarios
            .AsNoTracking()
            .OrderBy(o => o.Nombre)
            .ToListAsync();

        return Ok(operarios);
    }
}
