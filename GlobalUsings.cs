// ApplicationUser, ApplicationRole and RolePermission are used across controllers, pages and services.
global using ProMapCargo.Api.Identity;
// Services by area (folder = namespace); controllers and pages use them through their interfaces.
global using ProMapCargo.Api.Services;
global using ProMapCargo.Api.Services.Accounts;
global using ProMapCargo.Api.Services.Administration;
global using ProMapCargo.Api.Services.Communication;
global using ProMapCargo.Api.Services.Dispatch;
global using ProMapCargo.Api.Services.DriverApp;
global using ProMapCargo.Api.Services.Ees;
global using ProMapCargo.Api.Services.Files;
global using ProMapCargo.Api.Services.Finance;
global using ProMapCargo.Api.Services.Fleet;
global using ProMapCargo.Api.Services.Geo;
global using ProMapCargo.Api.Services.Restrictions;
global using ProMapCargo.Api.Services.Transport;
global using ProMapCargo.Api.Services.TruckBans;
global using ProMapCargo.Api.Hubs;
global using ProMapCargo.Api.Infrastructure.Web;