using ProMapCargo.Api.Models;
namespace ProMapCargo.Api.Services.Restrictions;
public interface IRestrictionRepository
{
    IReadOnlyList<Restriction> GetAll();
}
