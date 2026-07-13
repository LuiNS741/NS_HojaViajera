using Microsoft.EntityFrameworkCore;
using NS_ERP.Models;

namespace NS_ERP.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<Usuario> Usuarios { get; set; }
        public DbSet<Cliente> Clientes { get; set; }
        public DbSet<Proyecto> Proyectos { get; set; }
        public DbSet<PlantillaTarea> PlantillasTareas { get; set; }
        public DbSet<OrdenFabricacion> OrdenesFabricacion { get; set; }
        public DbSet<TareaEjecucion> TareasEjecucion { get; set; }
        public DbSet<Departamento> Departamentos { get; set; }
        public DbSet<BitacoraTarea> BitacoraTareas { get; set; }
        public DbSet<NotificacionTarea> NotificacionesTareas { get; set; }


        // AQUÍ SE AUTOMATIZAN LAS LLAVES FORÁNEAS Y REGLAS DE INTEGRIDAD
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // 1. Relación Cliente -> Proyecto
            // Si eliminas un cliente, se borran sus proyectos en cascada.
            modelBuilder.Entity<Proyecto>()
                .HasOne(p => p.Cliente)
                .WithMany(c => c.Proyectos)
                .HasForeignKey(p => p.ClienteId)
                .OnDelete(DeleteBehavior.Cascade);

            // 2. Relación OrdenFabricacion -> TareasEjecucion
            // Si eliminas una Orden (OF), se destruyen todas sus tareas automáticamente.
            modelBuilder.Entity<TareaEjecucion>()
                .HasOne(t => t.OrdenFabricacion)
                .WithMany(o => o.TareasEjecucion)
                .HasForeignKey(t => t.OrdenFabricacionId)
                .OnDelete(DeleteBehavior.Cascade);

            // 3. Relación PlantillaTarea -> TareasEjecucion
            // Restricción: No te permitirá borrar una Plantilla maestra si hay órdenes históricas que la usaron.
            modelBuilder.Entity<TareaEjecucion>()
                .HasOne(t => t.PlantillaTarea)
                .WithMany(p => p.TareasEjecucion)
                .HasForeignKey(t => t.PlantillaTareaId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<NotificacionTarea>()
                .HasOne(n => n.TareaEjecucion)
                .WithMany()
                .HasForeignKey(n => n.TareaEjecucionId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }
}