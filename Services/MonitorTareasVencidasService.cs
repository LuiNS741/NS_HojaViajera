using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NS_ERP.Data;
using NS_ERP.Models;
using System.Net;
using System.Text;

namespace NS_ERP.Services
{
    public class MonitorTareasVencidasService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<MonitorTareasVencidasService> _logger;
        private readonly AlertasOptions _options;
        private readonly INeuronaOperativaService _neurona;

        public MonitorTareasVencidasService(
            IServiceScopeFactory scopeFactory,
            ILogger<MonitorTareasVencidasService> logger,
            IOptions<AlertasOptions> options,
            INeuronaOperativaService neurona)
        {
            _scopeFactory = scopeFactory;
            _logger = logger;
            _options = options.Value;
            _neurona = neurona;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.Enabled)
            {
                _logger.LogInformation("Monitor inteligente de tareas deshabilitado.");
                return;
            }

            var intervalo = TimeSpan.FromMinutes(Math.Max(_options.IntervaloRevisionMinutos, 5));

            _logger.LogInformation(
                "Monitor inteligente de tareas iniciado. Intervalo={Intervalo} minutos",
                intervalo.TotalMinutes);

            await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RevisarTareasLiberadasAsync(stoppingToken);
                    await RevisarTareasVencidasAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    // Apagado normal.
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Falló el monitor inteligente de tareas.");
                }

                await Task.Delay(intervalo, stoppingToken);
            }
        }

        private async Task RevisarTareasLiberadasAsync(CancellationToken cancellationToken)
        {
            if (!_options.NotificarTareasLiberadas)
                return;

            using var scope = _scopeFactory.CreateScope();

            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();

            var ahora = DateTime.Now;

            var tareasLiberadas = await context.TareasEjecucion
                .Include(t => t.OrdenFabricacion)
                    .ThenInclude(o => o.Cliente)
                .Include(t => t.OrdenFabricacion)
                    .ThenInclude(o => o.Proyecto)
                .Include(t => t.PlantillaTarea)
                .Where(t =>
                    t.Estatus == "Pendiente" &&
                    !t.NotificacionLiberacionEnviada &&
                    t.FechaAsignacion <= ahora)
                .OrderBy(t => t.FechaAsignacion)
                .Take(_options.MaximoTareasPorRevision)
                .ToListAsync(cancellationToken);

            foreach (var tarea in tareasLiberadas)
            {
                var destinatarios = await ObtenerDestinatariosBaseAsync(context, tarea, cancellationToken);

                if (string.IsNullOrWhiteSpace(destinatarios))
                {
                    tarea.NotificacionLiberacionEnviada = true;

                    RegistrarNotificacion(
                        context,
                        tarea,
                        ahora,
                        "LiberacionSinDestinatario",
                        "",
                        $"Tarea liberada sin destinatario | OF {tarea.OrdenFabricacionId}",
                        true,
                        null);

                    continue;
                }

                var asunto = $"Nueva tarea asignada: {tarea.NombreTarea} | OF {tarea.OrdenFabricacionId}";
                var cuerpo = ConstruirCorreoLiberacion(tarea);

                var resultado = await emailSender.SendAsync(new EmailMessage
                {
                    To = destinatarios,
                    Subject = asunto,
                    HtmlBody = cuerpo,
                    IsHighPriority = false
                }, cancellationToken);

                tarea.NotificacionLiberacionEnviada = true;

                RegistrarNotificacion(
                    context,
                    tarea,
                    ahora,
                    "Liberacion",
                    destinatarios,
                    asunto,
                    resultado.Exitoso,
                    resultado.Error);
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        private async Task RevisarTareasVencidasAsync(CancellationToken cancellationToken)
        {
            if (!_options.NotificarTareasVencidas)
                return;

            using var scope = _scopeFactory.CreateScope();

            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();

            var ahora = DateTime.Now;
            var repetirCada = TimeSpan.FromHours(Math.Max(_options.RepetirCorreoCadaHoras, 1));

            var tareasVencidas = await context.TareasEjecucion
                .Include(t => t.OrdenFabricacion)
                    .ThenInclude(o => o.Cliente)
                .Include(t => t.OrdenFabricacion)
                    .ThenInclude(o => o.Proyecto)
                .Include(t => t.PlantillaTarea)
                .Where(t =>
                    t.Estatus != "Completada" &&
                    t.Estatus != "Cancelada" &&
                    t.FechaPlaneada < ahora)
                .OrderBy(t => t.FechaPlaneada)
                .Take(_options.MaximoTareasPorRevision)
                .ToListAsync(cancellationToken);

            foreach (var tarea in tareasVencidas)
            {
                if (tarea.UltimaNotificacionAtraso.HasValue &&
                    ahora - tarea.UltimaNotificacionAtraso.Value < repetirCada)
                {
                    continue;
                }

                var neurona = _neurona.EvaluarTarea(tarea, ahora, _options);
                var destinatarios = await ObtenerDestinatariosVencimientoAsync(context, tarea, neurona, cancellationToken);

                if (string.IsNullOrWhiteSpace(destinatarios))
                {
                    tarea.HorasRetraso = Math.Max(0, (ahora - tarea.FechaPlaneada).TotalHours);
                    tarea.NivelEscalamiento = Math.Max(tarea.NivelEscalamiento, neurona.NivelMolestia);

                    RegistrarNotificacion(
                        context,
                        tarea,
                        ahora,
                        "VencimientoSinDestinatario",
                        "",
                        $"Tarea vencida sin destinatario | OF {tarea.OrdenFabricacionId}",
                        true,
                        null);

                    continue;
                }

                var horasRetraso = Math.Max(0, (ahora - tarea.FechaPlaneada).TotalHours);
                var asunto = ConstruirAsuntoVencimiento(tarea, neurona);
                var cuerpo = ConstruirCorreoVencimiento(tarea, neurona, horasRetraso);

                var resultado = await emailSender.SendAsync(new EmailMessage
                {
                    To = destinatarios,
                    Subject = asunto,
                    HtmlBody = cuerpo,
                    IsHighPriority = neurona.NivelMolestia >= 3
                }, cancellationToken);

                tarea.NotificacionVencimientoEnviada = true;
                tarea.UltimaNotificacionAtraso = ahora;
                tarea.VecesNotificado += 1;
                tarea.NivelEscalamiento = Math.Max(tarea.NivelEscalamiento, neurona.NivelMolestia);
                tarea.HorasRetraso = horasRetraso;

                RegistrarNotificacion(
                    context,
                    tarea,
                    ahora,
                    $"Vencimiento-{neurona.NivelRiesgo}",
                    destinatarios,
                    asunto,
                    resultado.Exitoso,
                    resultado.Error);
            }

            await context.SaveChangesAsync(cancellationToken);
        }

        private async Task<string> ObtenerDestinatariosBaseAsync(
            AppDbContext context,
            TareaEjecucion tarea,
            CancellationToken cancellationToken)
        {
            var correos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            AgregarCorreos(correos, tarea.UsuarioAsignado);
            AgregarCorreos(correos, tarea.PlantillaTarea?.ResponsableEmail);

            if (correos.Count == 0)
            {
                var usuariosArea = await context.Usuarios
                    .Where(u =>
                        u.EsActivo &&
                        u.Departamento == tarea.Departamento &&
                        !string.IsNullOrWhiteSpace(u.Correo))
                    .Select(u => u.Correo)
                    .ToListAsync(cancellationToken);

                foreach (var correo in usuariosArea)
                    AgregarCorreos(correos, correo);
            }

            return string.Join(';', correos);
        }

        private async Task<string> ObtenerDestinatariosVencimientoAsync(
            AppDbContext context,
            TareaEjecucion tarea,
            ResultadoNeuronaOperativa neurona,
            CancellationToken cancellationToken)
        {
            var correos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            AgregarCorreos(correos, tarea.UsuarioAsignado);
            AgregarCorreos(correos, tarea.PlantillaTarea?.ResponsableEmail);

            if (correos.Count == 0)
            {
                var usuariosArea = await context.Usuarios
                    .Where(u =>
                        u.EsActivo &&
                        u.Departamento == tarea.Departamento &&
                        !string.IsNullOrWhiteSpace(u.Correo))
                    .Select(u => u.Correo)
                    .ToListAsync(cancellationToken);

                foreach (var correo in usuariosArea)
                    AgregarCorreos(correos, correo);
            }

            if (neurona.DebeEscalar || neurona.NivelMolestia >= 3)
            {
                var departamento = await context.Departamentos
                    .AsNoTracking()
                    .FirstOrDefaultAsync(d => d.Nombre == tarea.Departamento, cancellationToken);

                AgregarCorreos(correos, departamento?.JefeCorreo);
                AgregarCorreos(correos, departamento?.CorreosEscalamiento);

                var usuariosEscalamiento = await context.Usuarios
                    .Where(u =>
                        u.EsActivo &&
                        u.Departamento == tarea.Departamento &&
                        (u.EsJefeDepartamento || u.RecibeEscalamiento) &&
                        !string.IsNullOrWhiteSpace(u.Correo))
                    .Select(u => u.Correo)
                    .ToListAsync(cancellationToken);

                foreach (var correo in usuariosEscalamiento)
                    AgregarCorreos(correos, correo);
            }

            if (neurona.NivelMolestia >= 4)
            {
                AgregarCorreos(correos, _options.CorreosEscalamientoGlobal);
            }

            return string.Join(';', correos);
        }

        private static void RegistrarNotificacion(
            AppDbContext context,
            TareaEjecucion tarea,
            DateTime fecha,
            string tipo,
            string destinatarios,
            string asunto,
            bool exitoso,
            string? error)
        {
            context.NotificacionesTareas.Add(new NotificacionTarea
            {
                TareaEjecucionId = tarea.Id,
                FechaEnvio = fecha,
                Tipo = tipo,
                Destinatarios = destinatarios,
                Asunto = asunto,
                Exitoso = exitoso,
                Error = error
            });

            context.BitacoraTareas.Add(new BitacoraTarea
            {
                TareaEjecucionId = tarea.Id,
                FechaRegistro = fecha,
                Usuario = "Sistema",
                Comentario = exitoso
                    ? $"Notificación enviada. Tipo: {tipo}. Destinatarios: {destinatarios}"
                    : $"Error enviando notificación. Tipo: {tipo}. Error: {error}",
                RutaArchivo = null
            });
        }

        private static void AgregarCorreos(HashSet<string> correos, string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor))
                return;

            foreach (var correo in valor.Split(';', ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (correo.Contains('@'))
                    correos.Add(correo);
            }
        }

        private static string ConstruirAsuntoVencimiento(
            TareaEjecucion tarea,
            ResultadoNeuronaOperativa neurona)
        {
            var prefijo = neurona.NivelMolestia switch
            {
                >= 5 => "🚨 CRÍTICO",
                4 => "🔥 ESCALAMIENTO",
                3 => "⚠️ URGENTE",
                2 => "⏰ VENCIDA",
                _ => "Aviso"
            };

            return $"{prefijo}: {tarea.NombreTarea} | OF {tarea.OrdenFabricacionId}";
        }

        private static string ConstruirCorreoLiberacion(TareaEjecucion tarea)
        {
            var cliente = WebUtility.HtmlEncode(tarea.OrdenFabricacion?.Cliente?.Nombre ?? "");
            var proyecto = WebUtility.HtmlEncode(tarea.OrdenFabricacion?.Proyecto?.Nombre ?? "");
            var orden = WebUtility.HtmlEncode(tarea.OrdenFabricacionId);
            var tareaNombre = WebUtility.HtmlEncode(tarea.NombreTarea);
            var departamento = WebUtility.HtmlEncode(tarea.Departamento);
            var fase = WebUtility.HtmlEncode(tarea.Fase ?? "");
            var usuario = WebUtility.HtmlEncode(tarea.UsuarioAsignado ?? "Área responsable");

            return PlantillaCorreoBase(
                titulo: "Nueva tarea liberada",
                subtitulo: "Ya puedes trabajar esta actividad en el ERP.",
                color: "#2563eb",
                icono: "📌",
                contenido: $@"
                    {FilaCorreo("OF", orden)}
                    {FilaCorreo("Cliente", cliente)}
                    {FilaCorreo("Proyecto", proyecto)}
                    {FilaCorreo("Tarea", tareaNombre)}
                    {FilaCorreo("Área", departamento)}
                    {FilaCorreo("Fase", fase)}
                    {FilaCorreo("Responsable", usuario)}
                    {FilaCorreo("Fecha asignación", tarea.FechaAsignacion.ToString("dd/MM/yyyy HH:mm"))}
                    {FilaCorreo("Fecha compromiso", tarea.FechaPlaneada.ToString("dd/MM/yyyy HH:mm"))}
                ",
                pie: "Favor de entrar al ERP, atender la tarea y registrar evidencia si aplica.");
        }

        private static string ConstruirCorreoVencimiento(
            TareaEjecucion tarea,
            ResultadoNeuronaOperativa neurona,
            double horasRetraso)
        {
            var cliente = WebUtility.HtmlEncode(tarea.OrdenFabricacion?.Cliente?.Nombre ?? "");
            var proyecto = WebUtility.HtmlEncode(tarea.OrdenFabricacion?.Proyecto?.Nombre ?? "");
            var orden = WebUtility.HtmlEncode(tarea.OrdenFabricacionId);
            var tareaNombre = WebUtility.HtmlEncode(tarea.NombreTarea);
            var departamento = WebUtility.HtmlEncode(tarea.Departamento);
            var fase = WebUtility.HtmlEncode(tarea.Fase ?? "");
            var responsable = WebUtility.HtmlEncode(tarea.UsuarioAsignado ?? "Sin usuario asignado");
            var diagnostico = WebUtility.HtmlEncode(neurona.Diagnostico);
            var recomendacion = WebUtility.HtmlEncode(neurona.Recomendacion);

            var barra = Math.Min(100, Math.Max(4, neurona.PuntajeRiesgo));

            return PlantillaCorreoBase(
                titulo: $"{neurona.Icono} Tarea vencida - Riesgo {neurona.NivelRiesgo}",
                subtitulo: "Esta tarea ya sobrepasó el tiempo asignado.",
                color: neurona.Color,
                icono: neurona.Icono,
                contenido: $@"
                    <tr>
                        <td colspan='2' style='padding:12px 14px;border:1px solid #e5e7eb;background:#f8fafc'>
                            <div style='font-size:12px;color:#64748b;font-weight:bold;text-transform:uppercase;margin-bottom:6px'>
                                Neurona operativa
                            </div>
                            <div style='font-size:15px;font-weight:bold;color:#111827;margin-bottom:8px'>
                                Puntaje de riesgo: {neurona.PuntajeRiesgo:N1} / Nivel de molestia: {neurona.NivelMolestia}
                            </div>
                            <div style='height:10px;background:#e5e7eb;border-radius:99px;overflow:hidden;margin-bottom:10px'>
                                <div style='width:{barra}%;height:10px;background:{neurona.Color}'></div>
                            </div>
                            <div style='font-size:13px;color:#334155;margin-bottom:4px'>
                                <b>Diagnóstico:</b> {diagnostico}
                            </div>
                            <div style='font-size:13px;color:#334155'>
                                <b>Recomendación:</b> {recomendacion}
                            </div>
                        </td>
                    </tr>
                    {FilaCorreo("OF", orden)}
                    {FilaCorreo("Cliente", cliente)}
                    {FilaCorreo("Proyecto", proyecto)}
                    {FilaCorreo("Tarea", tareaNombre)}
                    {FilaCorreo("Área", departamento)}
                    {FilaCorreo("Fase", fase)}
                    {FilaCorreo("Responsable", responsable)}
                    {FilaCorreo("Vencía", tarea.FechaPlaneada.ToString("dd/MM/yyyy HH:mm"))}
                    {FilaCorreo("Retraso", $"{horasRetraso:N1} horas")}
                    {FilaCorreo("Veces notificado", tarea.VecesNotificado.ToString())}
                    {FilaCorreo("Escalamiento", neurona.DebeEscalar ? "Sí" : "No")}
                ",
                pie: "Favor de entrar al ERP, cerrar la tarea o registrar avance/motivo de retraso.");
        }

        private static string PlantillaCorreoBase(
            string titulo,
            string subtitulo,
            string color,
            string icono,
            string contenido,
            string pie)
        {
            return $@"
<!doctype html>
<html>
<body style='margin:0;background:#f1f5f9;padding:24px;font-family:Arial,Helvetica,sans-serif;color:#111827'>
    <div style='max-width:760px;margin:0 auto;background:#ffffff;border-radius:18px;overflow:hidden;border:1px solid #e5e7eb;box-shadow:0 18px 45px rgba(15,23,42,.12)'>
        <div style='background:linear-gradient(135deg,{color},#0f172a);padding:24px 28px;color:#ffffff'>
            <div style='font-size:34px;line-height:1;margin-bottom:10px'>{icono}</div>
            <h1 style='margin:0;font-size:24px;line-height:1.2'>{WebUtility.HtmlEncode(titulo)}</h1>
            <p style='margin:8px 0 0;font-size:14px;opacity:.88'>{WebUtility.HtmlEncode(subtitulo)}</p>
        </div>

        <div style='padding:24px 28px'>
            <table style='width:100%;border-collapse:collapse;font-size:14px'>
                {contenido}
            </table>

            <div style='margin-top:20px;padding:14px 16px;border-radius:14px;background:#eff6ff;border:1px solid #bfdbfe;color:#1e3a8a;font-size:14px'>
                {WebUtility.HtmlEncode(pie)}
            </div>
        </div>

        <div style='padding:14px 28px;background:#f8fafc;border-top:1px solid #e5e7eb;color:#64748b;font-size:12px'>
            NS Group ERP · Notificación automática · No responder este correo
        </div>
    </div>
</body>
</html>";
        }

        private static string FilaCorreo(string etiqueta, string valor)
        {
            return $@"
<tr>
    <td style='width:210px;padding:10px 12px;border:1px solid #e5e7eb;background:#f8fafc;color:#64748b;font-weight:bold'>
        {WebUtility.HtmlEncode(etiqueta)}
    </td>
    <td style='padding:10px 12px;border:1px solid #e5e7eb;color:#111827'>
        {valor}
    </td>
</tr>";
        }
    }
}