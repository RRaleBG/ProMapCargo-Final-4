using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Identity;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Models.Mail;

namespace ProMapCargo.Api.Data;

/// <summary>
/// Foreign keys between the company tables (added 2026-12-05; before that only Identity had them).
/// The app never deletes vehicles, drivers, trips or orders (they get a status), so history is
/// protected with Restrict; "current" pointers are cleared with SetNull; rows that only exist
/// under a parent (stops, routes, log entries, telematics) go with it (Cascade).
/// Left out on purpose:
/// - vehicle_position_events: the GPS stream (phones + iTrack every 15 s), no check on every insert;
/// - audit_logs: the log points at any kind of entity;
/// - *_by_user_id columns: who did something, kept as text history when a user goes;
/// - stop_id of delivery confirmations and waiting events: editing an order replaces its stops.
/// </summary>
internal static class ProMapCargoRelationships
{
    public static void Apply(ModelBuilder b)
    {
        // Every company row belongs to an existing company.
        Company<Vehicle>(b);
        Company<Driver>(b);
        Company<TransportOrder>(b);
        Company<TransportStop>(b);
        Company<Trip>(b);
        Company<TripRoute>(b);
        Company<RouteDispatch>(b);
        Company<TransportCost>(b);
        Company<ComplianceDocument>(b);
        Company<VehicleLogEntry>(b);
        Company<TrailerAssignment>(b);
        Company<OperationalAlert>(b);
        Company<ModerationRequest>(b);
        Company<StoredFile>(b);
        Company<DriverChatMessage>(b);
        Company<UserMessage>(b);
        Company<TelematicsLink>(b);
        Company<VehicleTelematics>(b);
        Company<DeliveryConfirmation>(b);
        Company<WaitingEvent>(b);
        Company<BorderCrossing>(b);
        Company<RouteCountrySegment>(b);

        // Vehicle and driver: who drives what now.
        b.Entity<Vehicle>().HasOne<Driver>().WithMany().HasForeignKey(x => x.CurrentDriverId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Vehicle>().HasOne<Trip>().WithMany().HasForeignKey(x => x.CurrentTripId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Vehicle>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.TrailerId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Driver>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.CurrentVehicleId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Driver>().HasOne<Trip>().WithMany().HasForeignKey(x => x.CurrentTripId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Driver>().HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Driver>().HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.DispatcherUserId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Driver>().HasIndex(x => x.DispatcherUserId);

        // Order -> stops, trip -> routes.
        b.Entity<TransportOrder>().HasOne<Driver>().WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TransportOrder>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TransportStop>().HasOne<TransportOrder>().WithMany().HasForeignKey(x => x.TransportOrderId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Trip>().HasOne<TransportOrder>().WithMany().HasForeignKey(x => x.TransportOrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Trip>().HasOne<Driver>().WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Trip>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Trip>().HasOne<TripRoute>().WithMany().HasForeignKey(x => x.ActiveRouteId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<TripRoute>().HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<RouteDispatch>().HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<RouteDispatch>().HasOne<TripRoute>().WithMany().HasForeignKey(x => x.TripRouteId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<RouteDispatch>().HasOne<Driver>().WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RouteDispatch>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<RouteCountrySegment>().HasOne<TripRoute>().WithMany().HasForeignKey(x => x.TripRouteId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<RouteCountrySegment>().HasOne<BorderCrossing>().WithMany().HasForeignKey(x => x.BorderCrossingId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<DeliveryConfirmation>().HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DeliveryConfirmation>().HasOne<TransportOrder>().WithMany().HasForeignKey(x => x.TransportOrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WaitingEvent>().HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WaitingEvent>().HasOne<TransportOrder>().WithMany().HasForeignKey(x => x.TransportOrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<BorderCrossing>().HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.SetNull);

        // Money.
        b.Entity<TransportCost>().HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TransportCost>().HasOne<TransportOrder>().WithMany().HasForeignKey(x => x.TransportOrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TransportCost>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TransportCost>().HasOne<Driver>().WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TransportCost>().HasOne<StoredFile>().WithMany().HasForeignKey(x => x.ReceiptFileId).OnDelete(DeleteBehavior.SetNull);

        // Vehicle records.
        b.Entity<ComplianceDocument>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ComplianceDocument>().HasOne<StoredFile>().WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<VehicleLogEntry>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<TrailerAssignment>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<TrailerAssignment>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.TrailerId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<VehicleTelematics>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<VehicleTelematics>().HasOne<TelematicsLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade);
        Company<VehicleFuelSample>(b);
        Company<Customer>(b);
        Company<Invoice>(b);
        Company<OrderTrackingLink>(b);
        Company<VehicleCheck>(b);
        b.Entity<VehicleCheck>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<VehicleCheck>().HasOne<Driver>().WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<VehicleCheck>().HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<OrderTrackingLink>().HasOne<TransportOrder>().WithMany().HasForeignKey(x => x.TransportOrderId).OnDelete(DeleteBehavior.Cascade);
        Company<InvoiceLine>(b);
        b.Entity<Invoice>().HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<InvoiceLine>().HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<InvoiceLine>().HasOne<TransportOrder>().WithMany().HasForeignKey(x => x.TransportOrderId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TransportOrder>().HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<VehicleFuelSample>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Cascade);

        // Alerts, requests, messages.
        b.Entity<OperationalAlert>().HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<OperationalAlert>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<OperationalAlert>().HasOne<Driver>().WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<ModerationRequest>().HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<ModerationRequest>().HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<DriverChatMessage>().HasOne<Driver>().WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DriverChatMessage>().HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<UserMessage>().HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.SenderUserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserMessage>().HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.RecipientUserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserMessage>().HasOne<StoredFile>().WithMany().HasForeignKey(x => x.AttachmentFileId).OnDelete(DeleteBehavior.SetNull);

        // Mail: an account goes with its user; folders and cached messages go with the account.
        Company<MailAccount>(b);
        b.Entity<MailAccount>().HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MailFolder>().HasOne<MailAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MailMessage>().HasOne<MailFolder>().WithMany().HasForeignKey(x => x.FolderId).OnDelete(DeleteBehavior.Cascade);

        // SENT: settings per company; a notification goes with its order.
        Company<SentSettings>(b);
        Company<SentDeclaration>(b);
        b.Entity<SentDeclaration>().HasOne<TransportOrder>().WithMany().HasForeignKey(x => x.TransportOrderId).OnDelete(DeleteBehavior.Cascade);

        // RMPD: the company's permits; a notification goes with its order and keeps its permit optional.
        Company<TransportPermit>(b);
        Company<RmpdDeclaration>(b);
        b.Entity<RmpdDeclaration>().HasOne<TransportOrder>().WithMany().HasForeignKey(x => x.TransportOrderId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<RmpdDeclaration>().HasOne<TransportPermit>().WithMany().HasForeignKey(x => x.PermitId).OnDelete(DeleteBehavior.SetNull);

        // The audit list is read newest first per company (it grows with every sign-in).
        b.Entity<AuditLog>().HasIndex(x => new { x.CompanyId, x.CreatedAt }).IsDescending(false, true);
    }

    private static void Company<T>(ModelBuilder b) where T : class
        => b.Entity<T>().HasOne<Company>().WithMany().HasForeignKey("CompanyId").OnDelete(DeleteBehavior.Restrict);
}
