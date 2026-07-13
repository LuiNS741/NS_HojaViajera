using Microsoft.EntityFrameworkCore;
using NS_ERP.Models;
using Microsoft.Extensions.DependencyInjection;
using System.IO;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Globalization;

namespace NS_ERP.Data
{
    public static class DbSeeder
    {
        private static string[] ParseCsvRow(string line)
        {
            var result = new List<string>();
            bool inQuotes = false;
            var current = new StringBuilder();
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\"') inQuotes = !inQuotes;
                else if (c == ',' && !inQuotes) { result.Add(current.ToString().Trim()); current.Clear(); }
                else current.Append(c);
            }
            result.Add(current.ToString().Trim());
            return result.ToArray();
        }

        public static void Initialize(IServiceProvider serviceProvider)
        {
            try
            {

                            using (var context = new AppDbContext(serviceProvider.GetRequiredService<DbContextOptions<AppDbContext>>()))
                            {
                                // =========================================================================
                                // CORRECCIÓN CLAVE: Se desactiva EnsureCreated para que no bloquee las migraciones.
                                // =========================================================================
                                // context.Database.EnsureCreated(); 

                                string basePath = Path.Combine(Directory.GetCurrentDirectory(), "MigracionCSV");
                                var mxCulture = new CultureInfo("es-MX");

                                // --- 1. BLINDAJE DE TU CUENTA Y DEPARTAMENTO TI ---
                                if (!context.Departamentos.Any(d => d.Nombre == "TI"))
                                {
                                    context.Departamentos.Add(new Departamento { Nombre = "TI" });
                                    context.SaveChanges();
                                }

                                if (!context.Usuarios.Any(u => u.Correo == "erick.cr@nsgroup.com.mx"))
                                {
                                    context.Usuarios.Add(new Usuario { Nombre = "ADMINISTRADOR TI", Correo = "erick.cr@nsgroup.com.mx", Departamento = "TI", Password = "123", PuedeAltaOF = true, PuedeCancelarOF = true });
                                    context.SaveChanges();
                                }

                                // --- 2. NUTRIR USUARIOS Y DEPARTAMENTOS ---
                                string rutaUsuarios = Path.Combine(basePath, "UsuariosApp.csv");
                                if (!context.Usuarios.Any(u => u.Nombre != "ADMINISTRADOR TI") && File.Exists(rutaUsuarios))
                                {
                                    var lineas = File.ReadAllLines(rutaUsuarios).Skip(1);
                                    foreach (var linea in lineas)
                                    {
                                        var v = ParseCsvRow(linea);
                                        if (v.Length >= 5 && !string.IsNullOrEmpty(v[1]))
                                        {
                                            string depto = v[2];
                                            if (!context.Departamentos.Any(d => d.Nombre == depto))
                                            {
                                                context.Departamentos.Add(new Departamento { Nombre = depto });
                                                context.SaveChanges();
                                            }
                                            context.Usuarios.Add(new Usuario
                                            {
                                                Nombre = v[1].Split('@')[0].Replace(".", " ").ToUpper(),
                                                Correo = v[1],
                                                Departamento = depto,
                                                PuedeAltaOF = (v[3].ToLower() == "verdadero" || v[3].ToLower() == "true"),
                                                PuedeCancelarOF = (v[4].ToLower() == "verdadero" || v[4].ToLower() == "true"),
                                                Password = "123"
                                            });
                                        }
                                    }
                                    context.SaveChanges();
                                }

                                // --- 3. NUTRIR MAPA DE TIEMPOS ---
                                string rutaMapa = Path.Combine(basePath, "MAPA DE TIEMPOS.csv");
                                if (!context.PlantillasTareas.Any() && File.Exists(rutaMapa))
                                {
                                    var lineas = File.ReadAllLines(rutaMapa).Skip(1);
                                    foreach (var linea in lineas)
                                    {
                                        var v = ParseCsvRow(linea);
                                        if (v.Length >= 9 && !string.IsNullOrEmpty(v[0]))
                                        {
                                            double.TryParse(v[3], out double horas);
                                            context.PlantillasTareas.Add(new PlantillaTarea
                                            {
                                                Id = v[0],
                                                NombreTarea = v[1],
                                                OrdenSecuencial = int.Parse(v[2]),
                                                DuracionHoras = horas,
                                                DependeDe_ID = string.IsNullOrEmpty(v[4]) ? null : v[4],
                                                Ruta = v[6],
                                                ResponsableEmail = v[7],
                                                DepartamentoDefault = string.IsNullOrEmpty(v[8]) ? "Sin Asignar" : v[8]
                                            });
                                        }
                                    }
                                    context.SaveChanges();
                                }

                                // --- 4. NUTRIR ÓRDENES, CLIENTES Y PROYECTOS ---
                                string rutaOrdenes = Path.Combine(basePath, "Seguimiento Ordenes de Fabricación.csv");
                                if (!context.OrdenesFabricacion.Any() && File.Exists(rutaOrdenes))
                                {
                                    var lineas = File.ReadAllLines(rutaOrdenes).Skip(1);
                                    foreach (var linea in lineas)
                                    {
                                        var v = ParseCsvRow(linea);
                                        if (v.Length >= 9 && !string.IsNullOrEmpty(v[0]))
                                        {
                                            string cliente = v[5]; string proyecto = v[6];

                                            if (!string.IsNullOrEmpty(cliente) && !context.Clientes.Any(c => c.Nombre == cliente)) { context.Clientes.Add(new Cliente { Nombre = cliente }); context.SaveChanges(); }
                                            if (!string.IsNullOrEmpty(proyecto) && !context.Proyectos.Any(p => p.Nombre == proyecto))
                                            {
                                                context.Proyectos.Add(new Proyecto { Nombre = proyecto, ClienteId = context.Clientes.First(c => c.Nombre == cliente).Id });
                                                context.SaveChanges();
                                            }

                                            // CORRECCIÓN: Buscar los IDs generados para inyectarlos como números
                                            var dbCliente = context.Clientes.FirstOrDefault(c => c.Nombre == cliente);
                                            var dbProyecto = context.Proyectos.FirstOrDefault(p => p.Nombre == proyecto);

                                            context.OrdenesFabricacion.Add(new OrdenFabricacion
                                            {
                                                Id = v[0],
                                                ClienteId = dbCliente != null ? dbCliente.Id : 0,    // Se inserta el ID Numérico
                                                ProyectoId = dbProyecto != null ? dbProyecto.Id : 0, // Se inserta el ID Numérico
                                                TipoProceso = v[3],
                                                DepartamentoOrigen = v[4],
                                                EstadoGlobal = v[8],
                                                FechaRegistro = DateTime.Now
                                            });
                                        }
                                    }
                                    context.SaveChanges();
                                }

                                // --- 5. NUTRIR TAREAS ASIGNADAS ---
                                string rutaTareas = Path.Combine(basePath, "Tareas del Proceso.csv");
                                if (!context.TareasEjecucion.Any() && File.Exists(rutaTareas))
                                {
                                    var lineas = File.ReadAllLines(rutaTareas).Skip(1);
                                    foreach (var linea in lineas)
                                    {
                                        var v = ParseCsvRow(linea);
                                        if (v.Length >= 14 && !string.IsNullOrEmpty(v[1]))
                                        {
                                            string ofId = v[1];
                                            if (context.OrdenesFabricacion.Any(o => o.Id == ofId))
                                            {
                                                DateTime.TryParse(v[6], mxCulture, DateTimeStyles.None, out DateTime dAsig);
                                                DateTime.TryParse(v[7], mxCulture, DateTimeStyles.None, out DateTime dPlan);

                                                DateTime? dComp = null;
                                                if (DateTime.TryParse(v[8], mxCulture, DateTimeStyles.None, out DateTime dcParsed)) dComp = dcParsed;

                                                context.TareasEjecucion.Add(new TareaEjecucion
                                                {
                                                    OrdenFabricacionId = ofId,
                                                    PlantillaTareaId = v[2],
                                                    NombreTarea = v[0],
                                                    Departamento = string.IsNullOrEmpty(v[12]) ? "Sin Asignar" : v[12],
                                                    Estatus = v[3],
                                                    FechaAsignacion = dAsig == DateTime.MinValue ? DateTime.Now : dAsig,
                                                    FechaPlaneada = dPlan == DateTime.MinValue ? DateTime.Now.AddDays(1) : dPlan,
                                                    FechaCompletada = dComp,
                                                    UsuarioCompleto = v[5]
                                                });
                                            }
                                        }
                                    }
                                    context.SaveChanges();
                                }
                            }

            }
            catch (Exception ex)
            {
                Console.WriteLine("==============================================================");
                Console.WriteLine("DB SEEDER OMITIDO: no se pudo conectar a SQL Server.");
                Console.WriteLine("La aplicación seguirá arrancando para que puedas corregir la conexión.");
                Console.WriteLine("Detalle: " + ex.Message);
                if (ex.InnerException != null)
                {
                    Console.WriteLine("Detalle interno: " + ex.InnerException.Message);
                }
                Console.WriteLine("Revisa ConnectionStrings:DefaultConnection en appsettings.json y appsettings.Development.json.");
                Console.WriteLine("==============================================================");
            }
        }
    }
}