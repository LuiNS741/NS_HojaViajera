using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace NS_ERP.Models
{
    public class Departamento
    {
        [Key] public int Id { get; set; }
        [Required] public string Nombre { get; set; } = string.Empty;
        public string? JefeCorreo { get; set; }
        public string? CorreosEscalamiento { get; set; }
    }

    public class Usuario
    {
        [Key] public int Id { get; set; }

        [Required] public string Nombre { get; set; } = string.Empty;
        [Required] public string Correo { get; set; } = string.Empty;
        [Required] public string Password { get; set; } = "123";
        [Required] public string Departamento { get; set; } = string.Empty;

        public string Rol { get; set; } = "Usuario";
        public bool EsActivo { get; set; } = true;
        public bool EsJefeDepartamento { get; set; }
        public bool RecibeEscalamiento { get; set; }
        public bool PuedeVerMetricas { get; set; }
        public bool PuedeConfigurarAlertas { get; set; }
        public bool PuedeAltaOF { get; set; }
        public bool PuedeCancelarOF { get; set; }

        // TI ya no es administrador por default.
        // Solo SuperAdmin / Administrador / permiso explícito de configuración.
        public bool EsAdmin =>
            string.Equals(Rol, "SuperAdmin", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Rol, "Administrador", StringComparison.OrdinalIgnoreCase) ||
            PuedeConfigurarAlertas;
    }

    public class Cliente
    {
        [Key] public int Id { get; set; }
        public string Nombre { get; set; }

        // RELACIÓN: Un Cliente tiene muchos Proyectos
        public virtual ICollection<Proyecto> Proyectos { get; set; }
    }

    public class Proyecto
    {
        [Key] public int Id { get; set; }
        public string Nombre { get; set; }

        // RELACIÓN: Llave Foránea hacia Cliente
        public int ClienteId { get; set; }
        [ForeignKey("ClienteId")]
        public virtual Cliente Cliente { get; set; }
    }

    public class PlantillaTarea
    {
        [Key] public string Id { get; set; }
        public string NombreTarea { get; set; }
        public int OrdenSecuencial { get; set; }
        public double DuracionHoras { get; set; }
        public string? DependeDe_ID { get; set; }
        public string Ruta { get; set; }
        public string? ResponsableEmail { get; set; }
        public string DepartamentoDefault { get; set; } = string.Empty;
        public bool RequiereEvidencia { get; set; }
        public bool NotificarAlLiberar { get; set; } = true;
        public int NivelEscalamientoInicial { get; set; } = 1;
        public string? TipoCondicion { get; set; }
        public string? ValorCondicion { get; set; }
        public string? SiguienteSiCumple { get; set; }
        public string? SiguienteSiNoCumple { get; set; }
        // RELACIÓN: Una plantilla se usa en muchas tareas de ejecución
        public virtual ICollection<TareaEjecucion> TareasEjecucion { get; set; }
        public string? Fase { get; set; }
    }

    public class OrdenFabricacion
    {
        [Key]
        public string Id { get; set; }

        // LLAVES FORÁNEAS (Los números)
        public int ClienteId { get; set; }
        public int ProyectoId { get; set; }

        // PROPIEDADES DE NAVEGACIÓN (Los objetos)
        [ForeignKey("ClienteId")]
        public virtual Cliente Cliente { get; set; }

        [ForeignKey("ProyectoId")]
        public virtual Proyecto Proyecto { get; set; }

        public string TipoProceso { get; set; }
        public string DepartamentoOrigen { get; set; }
        public DateTime FechaRegistro { get; set; }
        public string EstadoGlobal { get; set; }

        public virtual ICollection<TareaEjecucion> TareasEjecucion { get; set; }
    }
    public class TareaEjecucion
    {
        [Key] public int Id { get; set; }

        // RELACIÓN: Llave Foránea hacia OrdenFabricacion
        [Required]
        public string OrdenFabricacionId { get; set; }
        [ForeignKey("OrdenFabricacionId")]
        public virtual OrdenFabricacion OrdenFabricacion { get; set; }

        // RELACIÓN: Llave Foránea hacia PlantillaTarea
        [Required]
        public string PlantillaTareaId { get; set; }
        [ForeignKey("PlantillaTareaId")]
        public virtual PlantillaTarea PlantillaTarea { get; set; }
        public bool RequiereEvidencia { get; set; }
        public string NombreTarea { get; set; }
        public string Departamento { get; set; }
        public string Estatus { get; set; }
        public DateTime FechaAsignacion { get; set; }
        public DateTime FechaPlaneada { get; set; }
        public DateTime? FechaInicioReal { get; set; }
        public DateTime? FechaCompletada { get; set; }
        public double DuracionProgramadaHoras { get; set; }
        public double? DuracionRealHoras { get; set; }
        public double? HorasRetraso { get; set; }
        public bool NotificacionLiberacionEnviada { get; set; }
        public bool NotificacionVencimientoEnviada { get; set; }
        public DateTime? UltimaNotificacionAtraso { get; set; }
        public int VecesNotificado { get; set; }
        public int NivelEscalamiento { get; set; }
        public string? MotivoRetraso { get; set; }
        public string? ComentarioCierre { get; set; }
        public string? UsuarioCompleto { get; set; }
        public string? UsuarioAsignado { get; set; }
        public string? NotasEvidencia { get; set; }
        public string? RutaEvidencia { get; set; }
        public string? Fase { get; set; }
    }



    public class BitacoraTarea
    {
        public int Id { get; set; }
        public int TareaEjecucionId { get; set; }
        public DateTime FechaRegistro { get; set; }
        public string Usuario { get; set; } = string.Empty;
        public string Comentario { get; set; } = string.Empty;
        public string? RutaArchivo { get; set; }
    }

    public class NotificacionTarea
    {
        [Key] public int Id { get; set; }
        public int TareaEjecucionId { get; set; }
        [ForeignKey("TareaEjecucionId")]
        public virtual TareaEjecucion TareaEjecucion { get; set; }
        public DateTime FechaEnvio { get; set; }
        public string Tipo { get; set; } = string.Empty;
        public string Destinatarios { get; set; } = string.Empty;
        public string Asunto { get; set; } = string.Empty;
        public bool Exitoso { get; set; }
        public string? Error { get; set; }
    }


}