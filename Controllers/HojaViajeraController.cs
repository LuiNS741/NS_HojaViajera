using Microsoft.AspNetCore.Mvc;
using System.Net;

namespace NS_ERP.Controllers
{
    [Route("HojaViajera")]
    public class HojaViajeraController : Controller
    {
        [HttpGet("")]
        public IActionResult Index()
        {
            return RedirectToAction("Index", "OrdenesFabricacion");
        }

        [HttpGet("{id}")]
        public IActionResult Detalle(string id)
        {
            var ordenId = WebUtility.UrlDecode(id ?? "").Trim();

            if (string.IsNullOrWhiteSpace(ordenId))
                return RedirectToAction("Index", "OrdenesFabricacion");

            ViewData["Title"] = "Hoja Viajera";
            ViewData["ActiveMenu"] = "HojasViajeras";
            ViewBag.OrdenId = ordenId;

            return View();
        }
    }
}