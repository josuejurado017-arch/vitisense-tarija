using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using VitiSense.Api.Data;
using VitiSense.Api.DTOs;
using VitiSense.Api.Models;

namespace VitiSense.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly VitiSenseDbContext _context;
    private readonly IConfiguration _config;
    private readonly ILogger<AuthController> _logger;

    public AuthController(VitiSenseDbContext context, IConfiguration config, ILogger<AuthController> logger)
    {
        _context = context;
        _config = config;
        _logger = logger;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<LoginResponseDto>> Login([FromBody] LoginRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { message = "Email y contraseña son obligatorios." });
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var usuario = await _context.Usuarios
            .FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail);

        if (usuario == null || !BCrypt.Net.BCrypt.Verify(request.Password, usuario.PasswordHash))
        {
            _logger.LogWarning("Intento de login fallido para el email: {Email}", request.Email);
            return Unauthorized(new { message = "Credenciales inválidas. Verifique su email y contraseña." });
        }

        if (!usuario.Activo)
        {
            _logger.LogWarning("Intento de acceso con usuario desactivado: {Email}", request.Email);
            return Unauthorized(new { message = "Esta cuenta de usuario se encuentra desactivada." });
        }

        usuario.UltimoAccesoUtc = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        var jwtKey = _config["Jwt:Key"] ?? "VitiSenseTarijaTacticalAgroSecretKey2026SecureJWTKeyValleCentralTolomosaUriondo!";
        var jwtIssuer = _config["Jwt:Issuer"] ?? "VitiSenseTarija";
        var jwtAudience = _config["Jwt:Audience"] ?? "VitiSenseApp";
        var expiresHours = double.TryParse(_config["Jwt:ExpiresHours"], out var h) ? h : 24.0;
        var expirationUtc = DateTime.UtcNow.AddHours(expiresHours);

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, usuario.Id.ToString()),
            new(ClaimTypes.Email, usuario.Email),
            new(ClaimTypes.Name, usuario.NombreCompleto),
            new(ClaimTypes.Role, usuario.Rol),
            new("matricula", usuario.MatriculaProfesional ?? string.Empty)
        };

        var token = new JwtSecurityToken(
            issuer: jwtIssuer,
            audience: jwtAudience,
            claims: claims,
            expires: expirationUtc,
            signingCredentials: creds
        );

        var tokenString = new JwtSecurityTokenHandler().WriteToken(token);

        var response = new LoginResponseDto
        {
            Token = tokenString,
            ExpiracionUtc = expirationUtc,
            Usuario = new UsuarioDto
            {
                Id = usuario.Id,
                NombreCompleto = usuario.NombreCompleto,
                Email = usuario.Email,
                Rol = usuario.Rol,
                MatriculaProfesional = usuario.MatriculaProfesional,
                Activo = usuario.Activo,
                UltimoAccesoUtc = usuario.UltimoAccesoUtc
            }
        };

        _logger.LogInformation("Usuario autenticado: {Email} ({Rol})", usuario.Email, usuario.Rol);
        return Ok(response);
    }

    [HttpGet("perfil")]
    [Authorize]
    public async Task<ActionResult<UsuarioDto>> ObtenerPerfil()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out var userId))
        {
            return Unauthorized(new { message = "Token de autenticación inválido." });
        }

        var usuario = await _context.Usuarios.FindAsync(userId);
        if (usuario == null)
        {
            return NotFound(new { message = "Usuario no encontrado." });
        }

        return Ok(new UsuarioDto
        {
            Id = usuario.Id,
            NombreCompleto = usuario.NombreCompleto,
            Email = usuario.Email,
            Rol = usuario.Rol,
            MatriculaProfesional = usuario.MatriculaProfesional,
            Activo = usuario.Activo,
            UltimoAccesoUtc = usuario.UltimoAccesoUtc
        });
    }
}
