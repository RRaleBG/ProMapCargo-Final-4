using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ProMapCargo.Api.Infrastructure.Web;

/// <summary>
/// Web pages by role: a signed-in user without the permissions of an area (e.g. a driver
/// typing /vehicles) goes to his own portal, others to "Pristup odbijen". Administrator sees
/// everything. Ture, Finansije and Navigacija stay open: their data is filtered per user.
/// </summary>
public sealed class RolePageFilter : IAsyncPageFilter
{
    private static readonly string[] Dispatch = ["dispatch.manage", "trips.manage", "orders.manage"];

    private static readonly (string Folder, string[] AnyOf)[] Areas =
    [
        ("/Dispatch/", Dispatch),
        ("/Orders/", ["orders.manage", "dispatch.manage"]),
        ("/Customers/", ["orders.manage", "dispatch.manage", "finance.manage"]),
        ("/Invoices/", ["finance.manage", "orders.manage"]),
        ("/Messages/", Dispatch),
        ("/Mail/", ["mail.use"]),
        ("/Vehicles/", ["vehicles.manage", "dispatch.manage", "trips.manage"]),
        ("/Drivers/", ["drivers.manage", "dispatch.manage", "trips.manage"]),
        ("/Alerts/", ["alerts.manage", "dispatch.manage", "compliance.manage", "finance.manage"]),
        ("/Moderation/", ["alerts.manage", "dispatch.manage", "compliance.manage", "finance.manage"]),
        ("/Audit/", ["audit.read"]),
        ("/Compliance/", ["compliance.manage", "vehicles.manage", "dispatch.manage"]),
        ("/Reports/", ["finance.manage", "dispatch.manage", "audit.read"]),
    ];

    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        var page = context.ActionDescriptor.ViewEnginePath + "/";
        var area = Areas.FirstOrDefault(x => page.StartsWith(x.Folder, StringComparison.OrdinalIgnoreCase));

        if (area.Folder is not null &&
            user.Identity?.IsAuthenticated == true &&
            !user.IsInRole("Administrator") &&
            !(user.IsInRole("Accountant") && (page.StartsWith("/Alerts/") || page.StartsWith("/Moderation/"))) &&
            !area.AnyOf.Any(permission => user.HasClaim("permission", permission)))
        {
            context.Result = user.IsInRole("Driver")
                ? new RedirectResult("/driver")
                : new RedirectResult("/Account/AccessDenied");
            return;
        }

        await next();
    }
}
