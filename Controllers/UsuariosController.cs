using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using NS_ERP.Data;
using NS_ERP.Models;
using NS_ERP.Services;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace NS_ERP.Controllers
{
    public class LoginRequest
    {
        public string Correo { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }

    public class CambiarPasswordRequest
    {
        public string Correo { get; set; } = string.Empty;
        public string PasswordActual { get; set; } = string.Empty;
        public string PasswordNueva { get; set; } = string.Empty;
    }

    public class RecuperarPasswordRequest
    {
        public string Correo { get; set; } = string.Empty;
    }

    public class UsuariosController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IEmailSender _emailSender;

        public UsuariosController(AppDbContext context, IEmailSender emailSender)
        {
            _context = context;
            _emailSender = emailSender;
        }

        // ============================================================
        // LOGIN / SEGURIDAD
        // ============================================================

        [HttpPost("Usuarios/LoginJson")]
        public async Task<IActionResult> LoginJson([FromBody] LoginRequest creds)
        {
            return await LoginApi(creds);
        }

        [HttpPost("api/usuarios/login")]
        public async Task<IActionResult> LoginApi([FromBody] LoginRequest creds)
        {
            var correo = (creds.Correo ?? string.Empty).Trim();

            var user = await _context.Usuarios
                .FirstOrDefaultAsync(u => u.Correo == correo && u.EsActivo);

            if (user == null || !VerificarPassword(creds.Password, user.Password))
            {
                return Unauthorized(new
                {
                    ok = false,
                    mensaje = "Correo o contraseña incorrectos."
                });
            }

            var permisos = ConstruirPermisosUsuario(user);

            return Ok(new
            {
                ok = true,

                user.Id,
                user.Nombre,
                user.Correo,
                user.Departamento,
                user.Rol,
                user.EsActivo,
                user.EsJefeDepartamento,
                user.RecibeEscalamiento,
                user.PuedeVerMetricas,
                user.PuedeConfigurarAlertas,
                user.PuedeAltaOF,
                user.PuedeCancelarOF,

                EsAdmin = permisos.PuedeAdministrarSistema,
                permisos.EsSuperAdmin,
                permisos.PuedeAdministrarSistema,
                permisos.PuedeVerCatalogos,
                permisos.PuedeVerTableroGlobal,
                permisos.PuedeVerHojasViajeras,
                permisos.PuedeCrearOF,
                permisos.DebeCambiarPassword
            });
        }

        [HttpPost("api/usuarios/cambiar-password")]
        public async Task<IActionResult> CambiarPasswordApi([FromBody] CambiarPasswordRequest req)
        {
            var correo = (req.Correo ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(correo))
                return BadRequest(new { ok = false, mensaje = "Correo requerido." });

            if (string.IsNullOrWhiteSpace(req.PasswordActual))
                return BadRequest(new { ok = false, mensaje = "Contraseña actual requerida." });

            var nueva = (req.PasswordNueva ?? string.Empty).Trim();

            if (!PasswordCumpleReglas(nueva, out var mensajeRegla))
                return BadRequest(new { ok = false, mensaje = mensajeRegla });

            var user = await _context.Usuarios
                .FirstOrDefaultAsync(u => u.Correo == correo && u.EsActivo);

            if (user == null)
                return NotFound(new { ok = false, mensaje = "Usuario no encontrado." });

            if (!VerificarPassword(req.PasswordActual, user.Password))
                return BadRequest(new { ok = false, mensaje = "La contraseña actual no coincide." });

            user.Password = CrearHashPassword(nueva);

            await _context.SaveChangesAsync();

            return Ok(new
            {
                ok = true,
                mensaje = "Contraseña actualizada correctamente. Vuelve a iniciar sesión."
            });
        }

        [HttpPost("api/usuarios/recuperar-password")]
        public async Task<IActionResult> RecuperarPasswordApi([FromBody] RecuperarPasswordRequest req)
        {
            var correo = (req.Correo ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(correo) || !correo.Contains("@"))
                return BadRequest(new { ok = false, mensaje = "Captura un correo válido." });

            var user = await _context.Usuarios
                .FirstOrDefaultAsync(u => u.Correo == correo && u.EsActivo);

            // Respuesta genérica para no revelar si el correo existe.
            // Si el usuario no existe, no generamos nada y no informamos detalles.
            if (user == null)
            {
                return Ok(new
                {
                    ok = true,
                    mensaje = "Si el correo existe y está activo, se enviará una contraseña temporal.",
                    correoEnviado = true,
                    errorCorreo = (string?)null
                });
            }

            var temporal = GenerarPasswordTemporal();

            // TEMP permite saber que debe cambiar contraseña al iniciar sesión.
            user.Password = "TEMP:" + temporal;

            await _context.SaveChangesAsync();

            var html = $@"
<div style='font-family:Arial,sans-serif;color:#111827;line-height:1.5'>
    <h2 style='color:#1e293b'>Recuperación de acceso - NS Group ERP</h2>
    <p>Hola <b>{WebUtility.HtmlEncode(user.Nombre)}</b>,</p>
    <p>Se generó una contraseña temporal para tu cuenta.</p>
    <div style='padding:14px 18px;border-radius:12px;background:#eff6ff;border:1px solid #bfdbfe;margin:16px 0;font-size:20px;font-weight:bold;color:#1d4ed8'>
        {WebUtility.HtmlEncode(temporal)}
    </div>
    <p>Ingresa con esta contraseña y el sistema te pedirá cambiarla.</p>
    <p>Si no solicitaste este cambio, avisa a administración.</p>
</div>";

            var resultado = await _emailSender.SendAsync(new EmailMessage
            {
                To = user.Correo,
                Subject = "Recuperación de contraseña - NS Group ERP",
                HtmlBody = html,
                TextBody = $"Tu contraseña temporal es: {temporal}"
            });

            return Ok(new
            {
                ok = true,
                mensaje = resultado.Exitoso
                    ? "Se envió una contraseña temporal al correo registrado."
                    : "Se generó la contraseña temporal, pero no se pudo enviar el correo.",
                correoEnviado = resultado.Exitoso,
                errorCorreo = resultado.Error
            });
        }

        // ============================================================
        // API USUARIOS
        // ============================================================

        [HttpGet("Usuarios/Datos")]
        public async Task<IActionResult> Datos()
        {
            return await GetUsuariosApi();
        }

        [HttpGet("api/usuarios")]
        public async Task<IActionResult> GetUsuariosApi()
        {
            var usuarios = await _context.Usuarios
                .OrderBy(u => u.Departamento)
                .ThenBy(u => u.Nombre)
                .Select(u => new
                {
                    u.Id,
                    u.Nombre,
                    u.Correo,
                    u.Departamento,
                    u.Rol,
                    u.EsActivo,
                    u.EsJefeDepartamento,
                    u.RecibeEscalamiento,
                    u.PuedeVerMetricas,
                    u.PuedeConfigurarAlertas,
                    u.PuedeAltaOF,
                    u.PuedeCancelarOF,
                    u.EsAdmin
                })
                .ToListAsync();

            return Ok(usuarios);
        }

        [HttpPost("api/usuarios")]
        public async Task<IActionResult> CrearUsuarioApi([FromBody] Usuario usuario)
        {
            if (string.IsNullOrWhiteSpace(usuario.Nombre) || string.IsNullOrWhiteSpace(usuario.Correo))
                return BadRequest("Nombre y correo son obligatorios.");

            if (await _context.Usuarios.AnyAsync(u => u.Correo == usuario.Correo))
                return Conflict("Ya existe un usuario con ese correo.");

            usuario.EsActivo = true;

            if (string.IsNullOrWhiteSpace(usuario.Rol))
                usuario.Rol = "Usuario";

            if (string.IsNullOrWhiteSpace(usuario.Password))
            {
                // Contraseña temporal inicial.
                usuario.Password = "123";
            }
            else if (!usuario.Password.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase) &&
                     !usuario.Password.StartsWith("TEMP:", StringComparison.OrdinalIgnoreCase))
            {
                usuario.Password = CrearHashPassword(usuario.Password);
            }

            AplicarPermisosPorRol(usuario);

            _context.Usuarios.Add(usuario);
            await _context.SaveChangesAsync();

            usuario.Password = string.Empty;

            return Ok(usuario);
        }

        [HttpPut("api/usuarios/{id}")]
        public async Task<IActionResult> ActualizarUsuarioApi(int id, [FromBody] Usuario usuario)
        {
            var actual = await _context.Usuarios.FindAsync(id);

            if (actual == null)
                return NotFound();

            actual.Nombre = usuario.Nombre;
            actual.Correo = usuario.Correo;
            actual.Departamento = usuario.Departamento;

            if (!string.IsNullOrWhiteSpace(usuario.Password))
            {
                actual.Password =
                    usuario.Password.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase) ||
                    usuario.Password.StartsWith("TEMP:", StringComparison.OrdinalIgnoreCase)
                        ? usuario.Password
                        : CrearHashPassword(usuario.Password);
            }

            actual.Rol = string.IsNullOrWhiteSpace(usuario.Rol) ? actual.Rol : usuario.Rol;

            actual.EsActivo = usuario.EsActivo;
            actual.EsJefeDepartamento = usuario.EsJefeDepartamento;
            actual.RecibeEscalamiento = usuario.RecibeEscalamiento;
            actual.PuedeVerMetricas = usuario.PuedeVerMetricas;
            actual.PuedeConfigurarAlertas = usuario.PuedeConfigurarAlertas;
            actual.PuedeAltaOF = usuario.PuedeAltaOF;
            actual.PuedeCancelarOF = usuario.PuedeCancelarOF;

            AplicarPermisosPorRol(actual);

            await _context.SaveChangesAsync();

            actual.Password = string.Empty;

            return Ok(actual);
        }

        [HttpDelete("api/usuarios/{id}")]
        public async Task<IActionResult> EliminarUsuarioApi(int id)
        {
            var usuario = await _context.Usuarios.FindAsync(id);

            if (usuario == null)
                return NotFound();

            _context.Usuarios.Remove(usuario);
            await _context.SaveChangesAsync();

            return Ok();
        }

        // ============================================================
        // PERMISOS
        // ============================================================


        private static void AplicarPermisosPorRol(Usuario usuario)
        {
            var rol = (usuario.Rol ?? string.Empty).Trim();

            if (rol.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
                rol.Equals("Administrador", StringComparison.OrdinalIgnoreCase))
            {
                usuario.EsActivo = true;
                usuario.PuedeAltaOF = true;
                usuario.PuedeCancelarOF = true;
                usuario.PuedeVerMetricas = true;
                usuario.PuedeConfigurarAlertas = true;
                usuario.RecibeEscalamiento = true;
                usuario.EsJefeDepartamento = true;
            }
            else if (rol.Equals("Gerencia", StringComparison.OrdinalIgnoreCase))
            {
                usuario.PuedeAltaOF = false;
                usuario.PuedeCancelarOF = false;
                usuario.PuedeVerMetricas = true;
                usuario.PuedeConfigurarAlertas = false;
                usuario.RecibeEscalamiento = true;
            }
            else if (rol.Equals("JefeArea", StringComparison.OrdinalIgnoreCase) ||
                     rol.Equals("JefeÁrea", StringComparison.OrdinalIgnoreCase))
            {
                usuario.PuedeAltaOF = false;
                usuario.PuedeCancelarOF = false;
                usuario.EsJefeDepartamento = true;
                usuario.PuedeVerMetricas = true;
                usuario.PuedeConfigurarAlertas = false;
                usuario.RecibeEscalamiento = true;
            }
            else if (rol.Equals("TI", StringComparison.OrdinalIgnoreCase))
            {
                // TI es área operativa, no administrador por default.
                usuario.PuedeAltaOF = true;
                usuario.PuedeCancelarOF = false;
                usuario.PuedeVerMetricas = true;
                usuario.PuedeConfigurarAlertas = false;
                usuario.RecibeEscalamiento = true;
            }
            else
            {
                usuario.PuedeAltaOF = false;
                usuario.PuedeCancelarOF = false;
                usuario.PuedeVerMetricas = false;
                usuario.PuedeConfigurarAlertas = false;
                usuario.RecibeEscalamiento = false;
            }
        }

        private static PermisosUsuario ConstruirPermisosUsuario(Usuario user)
        {
            var rol = (user.Rol ?? string.Empty).Trim();

            var esSuperAdmin =
                rol.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
                rol.Equals("Administrador", StringComparison.OrdinalIgnoreCase) ||
                user.PuedeConfigurarAlertas;

            var esGerencia =
                rol.Equals("Gerencia", StringComparison.OrdinalIgnoreCase);

            var debeCambiar =
                string.Equals(user.Password, "123", StringComparison.OrdinalIgnoreCase) ||
                (user.Password ?? "").StartsWith("TEMP:", StringComparison.OrdinalIgnoreCase);

            return new PermisosUsuario
            {
                EsSuperAdmin = esSuperAdmin,
                PuedeAdministrarSistema = esSuperAdmin,
                PuedeVerCatalogos = esSuperAdmin,
                PuedeVerTableroGlobal = esSuperAdmin || esGerencia || user.PuedeVerMetricas,
                PuedeVerHojasViajeras = esSuperAdmin || esGerencia || user.EsJefeDepartamento || user.PuedeAltaOF,
                PuedeCrearOF = esSuperAdmin || user.PuedeAltaOF,
                DebeCambiarPassword = debeCambiar
            };
        }

        // ============================================================
        // PASSWORD
        // ============================================================

        private static bool VerificarPassword(string ingresada, string almacenada)
        {
            ingresada ??= string.Empty;
            almacenada ??= string.Empty;

            if (almacenada.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(
                    almacenada,
                    CrearHashPassword(ingresada),
                    StringComparison.OrdinalIgnoreCase);
            }

            if (almacenada.StartsWith("TEMP:", StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(
                    almacenada.Substring(5),
                    ingresada,
                    StringComparison.Ordinal);
            }

            // Compatibilidad con contraseñas existentes en texto plano.
            return string.Equals(almacenada, ingresada, StringComparison.Ordinal);
        }

        private static string CrearHashPassword(string password)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(password ?? string.Empty));
            return "SHA256:" + Convert.ToHexString(bytes);
        }

        private static bool PasswordCumpleReglas(string password, out string mensaje)
        {
            if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            {
                mensaje = "La nueva contraseña debe tener al menos 8 caracteres.";
                return false;
            }

            if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
            {
                mensaje = "La nueva contraseña debe incluir letras y números.";
                return false;
            }

            mensaje = string.Empty;
            return true;
        }

        private static string GenerarPasswordTemporal()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
            var bytes = RandomNumberGenerator.GetBytes(10);
            var sb = new StringBuilder();

            foreach (var b in bytes)
                sb.Append(chars[b % chars.Length]);

            sb.Append("7a");

            return sb.ToString();
        }

        private class PermisosUsuario
        {
            public bool EsSuperAdmin { get; set; }
            public bool PuedeAdministrarSistema { get; set; }
            public bool PuedeVerCatalogos { get; set; }
            public bool PuedeVerTableroGlobal { get; set; }
            public bool PuedeVerHojasViajeras { get; set; }
            public bool PuedeCrearOF { get; set; }
            public bool DebeCambiarPassword { get; set; }
        }

        // ============================================================
        // VISTAS MVC
        // ============================================================

        public async Task<IActionResult> Index()
        {
            return View(await _context.Usuarios.ToListAsync());
        }

        public async Task<IActionResult> Details(int? id)
        {
            if (id == null)
                return NotFound();

            var usuario = await _context.Usuarios.FirstOrDefaultAsync(m => m.Id == id);

            if (usuario == null)
                return NotFound();

            return View(usuario);
        }

        public IActionResult Create()
        {
            ViewBag.Departamentos = new SelectList(_context.Departamentos, "Nombre", "Nombre");
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            [Bind("Id,Nombre,Correo,Departamento,Password,Rol,EsActivo,EsJefeDepartamento,RecibeEscalamiento,PuedeVerMetricas,PuedeConfigurarAlertas,PuedeAltaOF,PuedeCancelarOF")] Usuario usuario)
        {
            if (ModelState.IsValid)
            {
                if (!string.IsNullOrWhiteSpace(usuario.Password) &&
                    !usuario.Password.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase) &&
                    !usuario.Password.StartsWith("TEMP:", StringComparison.OrdinalIgnoreCase))
                {
                    usuario.Password = CrearHashPassword(usuario.Password);
                }

                AplicarPermisosPorRol(usuario);

                _context.Add(usuario);
                await _context.SaveChangesAsync();

                return RedirectToAction(nameof(Index));
            }

            ViewBag.Departamentos = new SelectList(_context.Departamentos, "Nombre", "Nombre", usuario.Departamento);
            return View(usuario);
        }

        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
                return NotFound();

            var usuario = await _context.Usuarios.FindAsync(id);

            if (usuario == null)
                return NotFound();

            ViewBag.Departamentos = new SelectList(_context.Departamentos, "Nombre", "Nombre", usuario.Departamento);

            return View(usuario);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(
            int id,
            [Bind("Id,Nombre,Correo,Departamento,Password,Rol,EsActivo,EsJefeDepartamento,RecibeEscalamiento,PuedeVerMetricas,PuedeConfigurarAlertas,PuedeAltaOF,PuedeCancelarOF")] Usuario usuario)
        {
            if (id != usuario.Id)
                return NotFound();

            if (ModelState.IsValid)
            {
                var actual = await _context.Usuarios.FindAsync(id);

                if (actual == null)
                    return NotFound();

                actual.Nombre = usuario.Nombre;
                actual.Correo = usuario.Correo;
                actual.Departamento = usuario.Departamento;
                actual.Rol = usuario.Rol;

                if (false)
                    actual.Rol = "SuperAdmin";

                actual.EsActivo = usuario.EsActivo;
                actual.EsJefeDepartamento = usuario.EsJefeDepartamento;
                actual.RecibeEscalamiento = usuario.RecibeEscalamiento;
                actual.PuedeVerMetricas = usuario.PuedeVerMetricas;
                actual.PuedeConfigurarAlertas = usuario.PuedeConfigurarAlertas;
                actual.PuedeAltaOF = usuario.PuedeAltaOF;
                actual.PuedeCancelarOF = usuario.PuedeCancelarOF;

                if (!string.IsNullOrWhiteSpace(usuario.Password))
                {
                    actual.Password =
                        usuario.Password.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase) ||
                        usuario.Password.StartsWith("TEMP:", StringComparison.OrdinalIgnoreCase)
                            ? usuario.Password
                            : CrearHashPassword(usuario.Password);
                }

                AplicarPermisosPorRol(actual);

                await _context.SaveChangesAsync();

                return RedirectToAction(nameof(Index));
            }

            ViewBag.Departamentos = new SelectList(_context.Departamentos, "Nombre", "Nombre", usuario.Departamento);

            return View(usuario);
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var usuario = await _context.Usuarios.FindAsync(id);

            if (usuario != null)
                _context.Usuarios.Remove(usuario);

            await _context.SaveChangesAsync();

            return RedirectToAction(nameof(Index));
        }
    }
}
