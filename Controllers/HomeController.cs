using Microsoft.AspNetCore.Mvc;

namespace NS_ERP.Controllers
{
    public class HomeController : Controller
    {
        public IActionResult Index()
        {
            return View();
        }
    }
}