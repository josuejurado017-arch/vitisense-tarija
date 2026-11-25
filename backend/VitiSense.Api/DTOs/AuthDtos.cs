namespace VitiSense.Api.DTOs;

public class LoginRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class UsuarioDto
{
    public int Id { get; set; }
    public string NombreCompleto { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Rol { get; set; } = string.Empty;
    public string? MatriculaProfesional { get; set; }
    public bool Activo { get; set; }
    public DateTime? UltimoAccesoUtc { get; set; }
}

public class LoginResponseDto
{
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiracionUtc { get; set; }
    public UsuarioDto Usuario { get; set; } = null!;
}
