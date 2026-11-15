using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>Serbian names of order statuses and priorities, and the groups the orders list filters by.</summary>
public static class OrderLabels
{
    public static string Status(TransportOrderStatus status) => status switch
    {
        TransportOrderStatus.Draft => "Nacrt",
        TransportOrderStatus.Planned => "Planiran",
        TransportOrderStatus.Assigned => "Dodeljen",
        TransportOrderStatus.Dispatched => "Poslat vozaču",
        TransportOrderStatus.Loading => "Utovar",
        TransportOrderStatus.Loaded => "Utovareno",
        TransportOrderStatus.InTransit => "U transportu",
        TransportOrderStatus.AtBorder => "Na granici",
        TransportOrderStatus.Unloading => "Istovar",
        TransportOrderStatus.Delivered => "Isporučen",
        TransportOrderStatus.Closed => "Zatvoren",
        TransportOrderStatus.Cancelled => "Otkazan",
        _ => status.ToString(),
    };

    /// <summary>The filter group of a status: planned, loading, in-transit, delivered or cancelled.</summary>
    public static string Group(TransportOrderStatus status) => status switch
    {
        TransportOrderStatus.Draft or TransportOrderStatus.Planned or TransportOrderStatus.Assigned => "planned",
        TransportOrderStatus.Dispatched or TransportOrderStatus.Loading or TransportOrderStatus.Loaded => "loading",
        TransportOrderStatus.InTransit or TransportOrderStatus.AtBorder or TransportOrderStatus.Unloading => "in-transit",
        TransportOrderStatus.Delivered or TransportOrderStatus.Closed => "delivered",
        TransportOrderStatus.Cancelled => "cancelled",
        _ => "planned",
    };

    /// <summary>Name and badge colour (pm-orders-badge) of a group; "delayed" is a group of its own.</summary>
    public static (string Label, string Css) GroupBadge(string group) => group switch
    {
        "loading" => ("Utovar", "blue"),
        "in-transit" => ("U transportu", "green"),
        "delivered" => ("Isporučeno", "green"),
        "delayed" => ("Kasni", "red"),
        "cancelled" => ("Otkazano", "neutral"),
        _ => ("Planirano", "neutral"),
    };

    /// <summary>Name and colour class (pm-orders-priority) of a priority.</summary>
    public static (string Label, string Css) Priority(TransportOrderPriority priority) => priority switch
    {
        TransportOrderPriority.Low => ("Nizak", "low"),
        TransportOrderPriority.High => ("Visok", "high"),
        TransportOrderPriority.Critical => ("Kritičan", "high"),
        _ => ("Normalan", "medium"),
    };
}
