using Microsoft.AspNetCore.Mvc;

namespace CurtainInventory.Web.Controllers;

public class HomeController : Controller
{
    public IActionResult Index() => View();
}
